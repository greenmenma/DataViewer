using DataViewer.Core.Configuration;

namespace DataViewer.Server.Api;

/// <summary>画面側が理由を判別できるよう、code を付けたエラー応答。</summary>
public static class ApiProblems
{
    public const string AccessDenied = "system_access_denied";
    /// <summary>ログインの情報からユーザー ID を取り出せない（ID に使う項目がない、変換すると空になる）。</summary>
    public const string UserIdMissing = "user_id_missing";
    public const string AdminRequired = "admin_required";
    /// <summary>最初の管理者になろうとしたが、既に管理者がいる。</summary>
    public const string AdministratorExists = "administrator_exists";
    /// <summary>最初の管理者になろうとしたが、本人への拒否が残っていてなれない。</summary>
    public const string AdministratorBlocked = "administrator_blocked";
    public const string CsrfInvalid = "csrf_invalid";
    public const string CursorInvalid = "cursor_invalid";
    public const string DefinitionUnchecked = "definition_unchecked";
    public const string ExportLimit = "export_limit";
    public const string ExportBusy = "export_busy";
    public const string ExternalUnavailable = "external_unavailable";
    public const string ImportFormat = "import_format";
    public const string ImportTooLarge = "import_too_large";
    public const string InUseCode = "in_use";
    public const string NameExists = "name_exists";
    public const string PageNotFound = "page_not_found";
    public const string PermissionDenied = "permission_denied";
    public const string NotFoundCode = "not_found";
    public const string PrintLimit = "print_limit";
    public const string QueryFailed = "query_failed";
    /// <summary>確定したかが分からない。画面はそのまま送り直さず、読み直して確かめる。</summary>
    public const string CommitUnknown = "commit_unknown";
    public const string QueryTimeout = "query_timeout";
    public const string ScreenChanged = "screen_changed";
    public const string SelfLockout = "self_lockout";

    /// <summary>ユーザー ID の変換規則を変えると、本人を指定した設定と合わなくなる。</summary>
    public const string UserIdsChanged = "user_ids_changed";
    public const string SettingsChanged = "settings_changed";
    public const string SettingsConflict = "settings_conflict";
    public const string ValidationFailed = "validation_failed";

    public static IResult Create(int status, string code, string? detail = null)
        => Results.Problem(
            detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>理由のほかに、画面で使う情報を添える。</summary>
    public static IResult Create(int status, string code, string? detail, string name, object? value)
        => Results.Problem(
            detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code, [name] = value });

    public static IResult NotFound()
        => Create(StatusCodes.Status404NotFound, NotFoundCode, "見つかりません。ほかの管理者が削除した可能性があります。");

    /// <param name="users">使っている設定の名前。</param>
    public static IResult InUse(IEnumerable<string> users)
        => Create(StatusCodes.Status409Conflict, InUseCode, $"使われているため削除できません：{string.Join("、", users)}");

    /// <summary>入力の誤りを、欄ごとに返す。</summary>
    public static IResult Validation(IReadOnlyList<ConfigError> errors)
        => Results.Problem(
            string.Join(" ", errors.Select(x => x.Message)),
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = ValidationFailed, ["errors"] = errors });
}
