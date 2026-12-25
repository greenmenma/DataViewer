using System.Globalization;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Editing;

/// <summary>追加・変更・削除と、その確認の SQL を組み立てる。DB には接続しない。</summary>
/// <remarks>行の制限は、更新の SQL には入れず、<see cref="IsVisible(RowKey)"/> で前後に確かめる。</remarks>
public sealed class ChangeCompiler(ScreenView view, UpdatePlan plan, DateOnly today)
{
    private const string OldPrefix = "old_";

    private readonly SqlSyntax _syntax = SqlSyntax.For(view.Provider);

    private ScreenEdit Edit => view.Config.Edit;

    private IReadOnlyList<string> Keys => view.Config.Source.KeyColumns;

    public SqlStatement Insert(RowChange change)
    {
        if (Edit.Mode == UpdateMode.Sql)
        {
            return Custom(Edit.InsertSql!, SqlPart.Insert,
                name => IsOld(name, out _) ? null : UserValueOf(name) ?? Value(name, Get(change.Values, name)));
        }

        var parameters = new List<SqlValue>();
        var names = change.Values.Keys.ToList();
        var markers = names.Select((x, i) => Add(parameters, $"v{i}", x, NewValue(change.Values[x]))).ToList();
        return new(
            $"INSERT INTO {Table()} ({string.Join(", ", names.Select(TableColumn))}) VALUES ({string.Join(", ", markers)})",
            parameters);
    }

    public SqlStatement Update(RowChange change, RowKey key)
    {
        if (Edit.Mode == UpdateMode.Sql)
        {
            return Custom(Edit.UpdateSql!, SqlPart.Update, name => SqlValueOf(name, change, key, isUpdate: true));
        }

        var parameters = new List<SqlValue>();
        var sets = change.Values.Keys
            .Select((x, i) => $"{TableColumn(x)} = {Add(parameters, $"v{i}", x, NewValue(change.Values[x]))}")
            .ToList();
        return new($"UPDATE {Table()} SET {string.Join(", ", sets)}\nWHERE {Where(key, parameters, change.Original)}", parameters);
    }

    public SqlStatement Delete(RowChange change, RowKey key)
    {
        if (Edit.Mode == UpdateMode.Sql)
        {
            return Custom(Edit.DeleteSql!, SqlPart.Delete, name => SqlValueOf(name, change, key, isUpdate: false));
        }

        // 版の列がなければ、ほかの人が変えた行を気付かずに消さないよう、元の値で確かめる
        var parameters = new List<SqlValue>();
        return new($"DELETE FROM {Table()}\nWHERE {Where(key, parameters, change.Original)}", parameters);
    }

    /// <summary>版の列を競合の確認に使うなら、その列の名前。</summary>
    public string? VersionColumn => Edit.VersionColumn is { } version && plan.ColumnMap.ContainsKey(version) ? version : null;

    /// <summary>
    /// 今の値を表から読む。行の制限は付けない（削除済みと範囲の外を見分けるため）。表を更新する方式だけで使う。
    /// 版の列があれば、最後にその値も読む（新しい行の印を作るため）。
    /// </summary>
    public SqlStatement ReadCurrent(RowKey key, IReadOnlyList<string> columns)
    {
        var parameters = new List<SqlValue>();
        IEnumerable<string> names = columns.Count > 0 ? columns : Keys;
        if (VersionColumn is { } version)
        {
            names = names.Append(version);
        }

        return new(
            $"SELECT {string.Join(", ", names.Select(TableColumn))} FROM {Table()}\nWHERE {KeyCondition(key, parameters)}",
            parameters);
    }

    /// <summary>行をロックする。行の制限を確かめてから実行するまでに、ほかの人が行を範囲の外へ動かさないように。</summary>
    public SqlStatement Lock(RowKey key)
    {
        var parameters = new List<SqlValue>();
        var where = KeyCondition(key, parameters);
        return view.Provider == DatabaseProvider.SqlServer
            ? new($"SELECT 1 FROM {Table()} WITH (UPDLOCK, ROWLOCK)\nWHERE {where}", parameters)
            : new($"SELECT 1 FROM {Table()}\nWHERE {where}\nFOR UPDATE", parameters);
    }

    /// <summary>その行が、検索の定義と行の制限の中にあるか。1 行目 1 列目に件数を返す。</summary>
    public SqlStatement IsVisible(RowKey key) => Count(KeyValues(key));

    /// <summary>追加した行が、検索の定義と行の制限の中にあるか。キーは入力した値で探す。</summary>
    public SqlStatement IsVisible(RowChange insert)
        => Count(Keys.Select((x, i) => (x, new SqlValue($"k{i}", ColumnOf(x).Type, NewValue(Get(insert.Values, x)), ColumnOf(x).DbType))));

    /// <summary>保存した後の、見える列の値。行の制限の外に出ていれば行がない。</summary>
    public SqlStatement ReadAfter(RowKey key)
        => new ScreenQuery(view, new FilterGroup(FilterOp.And, []), today)
            .RowWhere([.. view.Columns.Select(x => x.Name)], [.. KeyValues(key)]);

    private IEnumerable<(string Column, SqlValue Value)> KeyValues(RowKey key)
        => Keys.Select((x, i) => (x, new SqlValue($"k{i}", ColumnOf(x).Type, key.Keys[i].Value, key.Keys[i].DbType)));

    private SqlStatement Count(IEnumerable<(string Column, SqlValue Value)> keys)
        => new ScreenQuery(view, new FilterGroup(FilterOp.And, []), today).CountWhere([.. keys]);

    private string Where(RowKey key, List<SqlValue> parameters, IReadOnlyDictionary<string, string?> original)
    {
        var conditions = new List<string> { KeyCondition(key, parameters) };
        if (VersionColumn is { } version)
        {
            if (key.Version is { } value)
            {
                conditions.Add(Equals(version, "c0", value.Value, value.DbType, parameters));
            }
        }
        else
        {
            conditions.AddRange(original.Select((x, i) => Equals(x.Key, $"c{i}", OriginalValue(x.Value), ColumnOf(x.Key).DbType, parameters)));
        }

        return string.Join(" AND ", conditions);
    }

    private string KeyCondition(RowKey key, List<SqlValue> parameters)
        => string.Join(" AND ", Keys.Select((x, i) =>
            key.Keys[i].Value is null
                ? $"{TableColumn(x)} IS NULL"
                : $"{TableColumn(x)} = {Add(parameters, $"k{i}", x, key.Keys[i].Value, key.Keys[i].DbType)}"));

    /// <summary>NULL も含めて等しいか。固定長の文字は末尾の空白を除き、DB の型が文字でない文字の列は文字に直して比べる。</summary>
    private string Equals(string column, string name, string? value, string? dbType, List<SqlValue> parameters)
    {
        var expression = TableColumn(column);
        if (value is null)
        {
            return $"{expression} IS NULL";
        }

        var definition = ColumnOf(column);
        if (definition.Type == ColumnType.Text && DbTypeName.IsFixedText(dbType))
        {
            // 固定長の型のパラメーターは、末尾が空白で埋まって比べられなくなる。
            // 空文字のない Oracle では、空白だけの値の RTRIM が NULL になるため、空白 1 つとして比べる
            var parameter = Add(parameters, name, column, value, dbType: null);
            return _syntax.HasEmptyString
                ? $"RTRIM({expression}) = RTRIM({parameter})"
                : $"NVL(RTRIM({expression}), ' ') = NVL(RTRIM({parameter}), ' ')";
        }

        if (definition.Type == ColumnType.Text && !DbTypeName.IsText(dbType))
        {
            return $"{_syntax.CastToText(expression)} = {Add(parameters, name, column, value, dbType: null)}";
        }

        return $"{expression} = {Add(parameters, name, column, value, dbType)}";
    }

    private string Add(List<SqlValue> parameters, string name, string column, string? value)
        => Add(parameters, name, column, value, ColumnOf(column).DbType);

    private string Add(List<SqlValue> parameters, string name, string column, string? value, string? dbType)
    {
        parameters.Add(new(name, ColumnOf(column).Type, value, dbType));
        return _syntax.Parameter(name);
    }

    /// <summary>管理者が書いた更新用の SQL。パラメーターは p0、p1… に置き換える（列名が DB のパラメーター名に使えないことがあるため）。</summary>
    private SqlStatement Custom(string sql, SqlPart part, Func<string, SqlValue?> valueOf)
    {
        var parameters = new List<SqlValue>();
        var markers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var text = SqlTemplate.Parse(sql, view.Provider, part).Render(name =>
        {
            if (!markers.TryGetValue(name, out var marker))
            {
                var id = $"p{markers.Count}";
                var value = valueOf(name) ?? new SqlValue(id, ColumnType.Text, null, null);
                parameters.Add(value with { Name = id });
                markers[name] = marker = _syntax.Parameter(id);
            }

            return marker;
        });
        // 末尾の「--」で、後ろに続く改行がない SQL にならないようにする
        return new(text + "\n", parameters);
    }

    /// <summary>本人の情報（:userId など）。同じ名前の列があれば列を使う（キーの列なら、本人の値で別の行を変えてしまうため）。</summary>
    private SqlValue? UserValueOf(string name)
    {
        if (FindColumn(name) is not null)
        {
            return null;
        }

        if (!view.UserParameters.TryGetValue(name, out var user))
        {
            // 分からないまま NULL を書き込まない
            return view.IsUnavailable(name) ? throw new UserAttributeUnavailableException(name) : null;
        }

        return user switch
        {
            DateTime x => new(name, ColumnType.DateTime, x.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), null),
            var x => new(name, ColumnType.Text, x?.ToString(), null),
        };
    }

    private SqlValue? SqlValueOf(string name, RowChange change, RowKey key, bool isUpdate)
    {
        if (UserValueOf(name) is { } user)
        {
            return user;
        }

        var isOld = IsOld(name, out var column);
        if (KeyIndex(column) is { } index)
        {
            return new(name, ColumnOf(column).Type, key.Keys[index].Value, key.Keys[index].DbType);
        }

        if (isOld && Edit.VersionColumn is { } version && version.Equals(column, StringComparison.OrdinalIgnoreCase) && key.Version is { } value)
        {
            return new(name, ColumnOf(column).Type, value.Value, value.DbType);
        }

        if (!isOld && isUpdate && TryGet(change.Values, column, out var changed))
        {
            return Value(column, changed);
        }

        // 元の値は、空文字のある DB では空文字のまま渡す（NULL にすると、変えていない列を書き換え、確認の条件にも合わない）
        return FindColumn(column) is { } definition
            ? new(column, definition.Type, OriginalValue(Get(change.Original, column)), definition.DbType)
            : null;
    }

    private SqlValue? Value(string column, string? text)
        => FindColumn(column) is { } definition ? new(column, definition.Type, NewValue(text), definition.DbType) : null;

    private int? KeyIndex(string column)
    {
        var index = Keys.ToList().FindIndex(x => x.Equals(column, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? null : index;
    }

    private static bool IsOld(string name, out string column)
    {
        var isOld = name.StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase);
        column = isOld ? name[OldPrefix.Length..] : name;
        return isOld;
    }

    private static bool TryGet(IReadOnlyDictionary<string, string?> values, string column, out string? value)
    {
        foreach (var (name, text) in values)
        {
            if (name.Equals(column, StringComparison.OrdinalIgnoreCase))
            {
                value = text;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string? Get(IReadOnlyDictionary<string, string?> values, string column)
        => TryGet(values, column, out var value) ? value : null;

    /// <summary>画面から受け取る新しい値。空文字は NULL にする。</summary>
    private static string? NewValue(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>読み込んだときの値。空文字のない Oracle では NULL と同じ。</summary>
    private string? OriginalValue(string? value) => value == "" && !_syntax.HasEmptyString ? null : value;

    private ScreenColumn? FindColumn(string name)
        => view.Config.Columns.FirstOrDefault(x => x.Name == name)
            ?? view.Config.Columns.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private ScreenColumn ColumnOf(string name) => FindColumn(name) ?? throw new ArgumentException($"定義にない列です：{name}", nameof(name));

    private string TableColumn(string column) => _syntax.Quote(plan.ColumnMap[column]);

    private string Table()
    {
        var table = plan.Table ?? throw new InvalidOperationException("更新先の表がありません。");
        return (string.IsNullOrEmpty(table.Schema) ? "" : _syntax.Quote(table.Schema) + ".") + _syntax.Quote(table.Name);
    }
}
