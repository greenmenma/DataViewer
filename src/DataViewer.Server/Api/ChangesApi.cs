using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using DataViewer.Core.Access;
using DataViewer.Core.Configuration;
using DataViewer.Core.Editing;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;
using DataViewer.Infrastructure.Storage;
using DataViewer.Server.Access;

namespace DataViewer.Server.Api;

public sealed record ConflictColumn(string Name, string? Original, string? Current, string? Yours);

/// <param name="Values">保存した後の、見える列の値（変更した行だけ）。</param>
/// <param name="RowKey">競合した行の、今の版を入れた新しい行の印。版の列がなければ null。</param>
public sealed record ChangeRowResult(
    string ClientId, ChangeOutcome Outcome, string? Message, IReadOnlyList<ConflictColumn> Conflicts,
    IReadOnlyDictionary<string, string?>? Values, string? RowKey = null);

/// <summary>検索画面で編集した内容を、まとめて外部 DB に保存する。</summary>
public static partial class ChangesApi
{
    // 管理者が記録を読めるよう、日本語を「\u…」にしない（画面に出すときは文字として扱う）
    private static readonly JsonSerializerOptions LogJson = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static void Map(RouteGroupBuilder group)
        => group.MapPost("/changes", async Task<IResult> (
            string id, ChangeSet body, HttpContext context, IScreenWriter writer, RowKeyProtector protector, DataChangeLogStore log,
            AccessLogger denied, CancellationToken ct) =>
        {
            var screen = await OpenedScreen.OpenAsync(id, context, ct);
            var (view, access) = (screen.View, context.GetUserAccess());
            var userId = access.Profile.UserId;
            var edit = EditAccess.For(view, access);
            // 画面のボタンの有無に頼らず、保存のたびに確かめる
            if (edit is null
                || body.Inserts.Count > 0 && !edit.Info.CanInsert
                || body.Updates.Count > 0 && !edit.Info.CanEdit
                || body.Deletes.Count > 0 && !edit.Info.CanDelete)
            {
                await denied.DeniedAsync(userId, view.Config.Path, ApiProblems.PermissionDenied);
                return ApiProblems.Create(StatusCodes.Status403Forbidden, ApiProblems.PermissionDenied);
            }

            var errors = ChangeValidator.Validate(body, view, edit.Plan, view.ReadOnlyColumns);
            if (errors.Count > 0)
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity, ApiProblems.ValidationFailed, "入力の内容を確かめてください。", "errors", errors);
            }

            var keys = new Dictionary<string, RowKey>(StringComparer.Ordinal);
            foreach (var row in body.Updates.Concat(body.Deletes))
            {
                // 画面の版が変わった後の印も使えない
                keys[row.ClientId] = protector.Unprotect(userId, id, screen.Version, row.RowKey!) ?? throw ScreenRequestException.Changed();
            }

            // 行の印は呼ぶたびに違う文字になるため、同じ行かはキーの値で確かめる
            var duplicates = body.Updates.Concat(body.Deletes)
                .GroupBy(x => JsonSerializer.Serialize(keys[x.ClientId].Keys.Select(k => k.Value)), StringComparer.Ordinal)
                .SelectMany(x => x.Skip(1))
                .Select(x => new ChangeError(x.ClientId, null, "同じ行が重複しています。"))
                .ToList();
            if (duplicates.Count > 0)
            {
                return ApiProblems.Create(
                    StatusCodes.Status422UnprocessableEntity, ApiProblems.ValidationFailed, "入力の内容を確かめてください。", "errors", duplicates);
            }

            if (body.Count == 0)
            {
                return Results.Ok(new { rows = Array.Empty<ChangeRowResult>(), reload = false });
            }

            var compiler = new ChangeCompiler(view, edit.Plan, screen.Today);
            var steps = ChangeSteps.Build(compiler, view, body, keys);
            var operation = await log.BeginAsync(userId, id, Logs(body, keys, view), ct);
            WriteResult result;
            try
            {
                result = await writer.SaveAsync(view.Config.ConnectionId, steps, view.Config.Source.TimeoutSeconds, ct);
            }
            catch (CommitUnknownException ex)
            {
                // 確定したかが分からないので、記録は「結果不明」のまま残す
                var number = Number(context);
                LogSaveFailed(Logger(context), number, ex.Message);
                return ApiProblems.Create(StatusCodes.Status500InternalServerError, ApiProblems.QueryFailed,
                    $"保存できたかどうか分かりません。一覧を読み込み直して確かめてください。（問い合わせ番号 {number}）");
            }
            catch (QueryTimeoutException)
            {
                await log.FinishAsync(operation, false, CancellationToken.None);
                return ApiProblems.Create(StatusCodes.Status504GatewayTimeout, ApiProblems.QueryTimeout,
                    $"「{screen.ConnectionName}」への保存が {view.Config.Source.TimeoutSeconds} 秒以内に終わらなかったため、取り消しました。");
            }
            catch (ExternalDatabaseException)
            {
                await log.FinishAsync(operation, false, CancellationToken.None);
                return ApiProblems.Create(StatusCodes.Status502BadGateway, ApiProblems.ExternalUnavailable,
                    $"「{screen.ConnectionName}」に接続できないため、保存できませんでした。しばらくしてから、もう一度お試しください。");
            }
            catch (Exception ex) when (ex is QueryFailedException or OperationCanceledException)
            {
                // 確定する前に終わったので、取り消されている
                await log.FinishAsync(operation, false, CancellationToken.None);
                throw;
            }

            await log.FinishAsync(operation, result.Committed, CancellationToken.None);

            // 版の列で競合した行は、今の版で印を作り直す（そのままでは、上書きを選んでも同じ競合になる）
            string? RenewKey(string clientId, IReadOnlyList<string?> current)
            {
                if (compiler.VersionColumn is not { } version || !keys.TryGetValue(clientId, out var key))
                {
                    return null;
                }

                var dbType = key.Version?.DbType ?? view.Config.Columns.First(x => x.Name == version).DbType;
                return protector.Protect(userId, id, screen.Version, key with { Version = new(current[^1], dbType) });
            }
            var rows = RowResults(body, view, result, context, RenewKey);
            return result.Committed
                // 追加した行は位置が分からず、版の列は保存で変わって行の印が古くなるため、画面に読み直してもらう
                ? Results.Ok(new { rows, reload = body.Inserts.Count > 0 || view.Config.Edit.VersionColumn is not null })
                : ApiProblems.Create(StatusCodes.Status409Conflict, "conflict", "保存できなかった行があるため、すべて取り消しました。", "rows",
                    rows.Where(x => x.Outcome != ChangeOutcome.Saved).ToList());
        });

    private static List<ChangeRowResult> RowResults(
        ChangeSet body, ScreenView view, WriteResult result, HttpContext context, Func<string, IReadOnlyList<string?>, string?> renewKey)
    {
        var changed = body.Updates.Concat(body.Deletes).ToDictionary(x => x.ClientId, StringComparer.Ordinal);
        string? number = null;
        return [.. result.Steps.Select(step =>
        {
            var message = step.Message;
            if (step.Outcome == ChangeOutcome.Failed)
            {
                // DB の文言には表や制約の名前が含まれるため、ログだけに残す
                number ??= Number(context);
                LogSaveFailed(Logger(context), number, step.Detail ?? step.Message ?? "");
                message = $"{step.Message} 管理者に問い合わせ番号 {number} を伝えてください。";
            }

            changed.TryGetValue(step.ClientId, out var row);
            var current = step.Outcome == ChangeOutcome.Conflict && row is not null ? step.Current : null;
            // 削除した行の「自分の値」はない
            var conflicts = current is not null
                ? ChangeSteps.ConflictColumns(row!).Select((x, i) => new ConflictColumn(x, row!.Original.GetValueOrDefault(x), current[i], row!.Values.GetValueOrDefault(x))).ToList()
                : [];
            var values = step.Saved is { } saved
                ? view.Columns.Select((x, i) => (x.Name, Value: saved[i])).ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal)
                : null;
            return new ChangeRowResult(step.ClientId, step.Outcome, message, conflicts, values, current is null ? null : renewKey(step.ClientId, current));
        })];
    }

    /// <summary>キーの値は、見せない列でも管理者向けの記録には残す。値は画面の設定で残すときだけ。</summary>
    private static List<DataChange> Logs(ChangeSet body, Dictionary<string, RowKey> keys, ScreenView view)
    {
        var keyColumns = view.Config.Source.KeyColumns;
        var logValues = view.Config.Edit.LogValues;
        string KeyJson(RowKey key) => JsonSerializer.Serialize(keyColumns.Index().ToDictionary(x => x.Item, x => key.Keys[x.Index].Value), LogJson);
        string ChangesJson(RowChange row) => logValues
            ? JsonSerializer.Serialize(row.Values.ToDictionary(x => x.Key, x => new { old = row.Original.GetValueOrDefault(x.Key), @new = x.Value }), LogJson)
            : JsonSerializer.Serialize(row.Values.Keys, LogJson);
        return
        [
            .. body.Deletes.Select(x => new DataChange("Delete", KeyJson(keys[x.ClientId]), "[]")),
            .. body.Updates.Select(x => new DataChange("Update", KeyJson(keys[x.ClientId]), ChangesJson(x))),
            .. body.Inserts.Select(x => new DataChange("Insert",
                JsonSerializer.Serialize(keyColumns.ToDictionary(k => k, k => x.Values.GetValueOrDefault(k)), LogJson), ChangesJson(x))),
        ];
    }

    private static string Number(HttpContext context) => Activity.Current?.TraceId.ToHexString()[..8] ?? context.TraceIdentifier;

    private static ILogger Logger(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ChangesApi));

    [LoggerMessage(LogLevel.Error, "保存の失敗 問い合わせ番号 {Number}：{Reason}")]
    private static partial void LogSaveFailed(ILogger logger, string number, string reason);
}
