using System.Globalization;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>1 回の検索で使う SQL を組み立てる。DB には接続しない。</summary>
/// <param name="filter">見られる列だけを使い、検査に通った条件。</param>
public sealed class ScreenQuery(ScreenView view, FilterNode filter, DateOnly today)
{
    private const string Alias = "q";

    private readonly SqlSyntax _syntax = SqlSyntax.For(view.Provider);

    /// <summary>指定された並びの後に、行を一意にする列を加える。</summary>
    public IReadOnlyList<SortKey> FullSort(IReadOnlyList<SortKey> sort)
        => [.. sort, .. view.Config.Source.KeyColumns.Where(x => sort.All(s => s.Column != x)).Select(x => new SortKey(x, SortDirection.Asc))];

    /// <summary>実際に取り出す列。頼まれた列の後に、並べ替えだけに使う列が続く。</summary>
    public IReadOnlyList<string> SelectedColumns(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort)
        => [.. columns.Concat(FullSort(sort).Select(x => x.Column)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// 読み終えた行の値を、続きの条件に使えるか。画面での型と DB の型が食い違う列では、
    /// 並び順の規則が文字にした値と合わないことがあるため使わない。
    /// </summary>
    /// <param name="dbTypes">SelectedColumns と同じ順の、DB から返った型の名前。</param>
    public bool CanContinue(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, IReadOnlyList<string> dbTypes)
    {
        var selected = SelectedColumns(columns, sort).ToList();
        return view.Config.Source.KeyColumns.Count > 0 && FullSort(sort).All(x =>
        {
            var column = AnyColumn(x.Column);
            var dbType = dbTypes[selected.IndexOf(x.Column)];
            return DbTypeName.IsText(dbType) == (column.Type == ColumnType.Text)
                && (column.Type != ColumnType.Text || DbTypeName.IsText(column.DbType))
                && !DbTypeName.HasOffset(dbType);
        });
    }

    /// <param name="after">この位置の次から取る。指定したら offset は 0 にする。</param>
    public SqlStatement Rows(
        IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, int offset, int limit, CursorPosition? after)
    {
        var fullSort = FullSort(sort);
        var selected = SelectedColumns(columns, sort);
        var parameters = new List<SqlValue>();
        var condition = after is null ? null : After(fullSort, after, parameters);
        var orderBy = fullSort.Count == 0
            ? _syntax.NoOrder
            : "\nORDER BY " + string.Join(", ", fullSort.Select(x => _syntax.OrderBy(SortExpression(x.Column), x.Direction)));
        if (offset > 0 || view.Provider == DatabaseProvider.SqlServer)
        {
            parameters.Add(Integer(SqlSyntax.OffsetName, offset));
        }

        parameters.Add(Integer(SqlSyntax.LimitName, limit));
        return Build(
            string.Join(", ", selected.Select(Column)), condition, parameters,
            body => _syntax.Page(string.Join(", ", selected.Select(_syntax.Quote)), body + orderBy, offset > 0));
    }

    /// <summary>出力のため、Rows と同じ条件と並び順（キーを足したもの）で、件数の上限を付けずに全件を取る。</summary>
    /// <param name="columns">取り出す列。並べ替えに使う列は加えない。</param>
    public SqlStatement All(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort)
    {
        var fullSort = FullSort(sort);
        var orderBy = fullSort.Count == 0
            ? ""
            : "\nORDER BY " + string.Join(", ", fullSort.Select(x => _syntax.OrderBy(SortExpression(x.Column), x.Direction)));
        return Build(string.Join(", ", columns.Select(Column)), null, [], body => body + orderBy);
    }

    /// <summary>定義の SQL が返す列をすべて、先頭から取り出す。</summary>
    public SqlStatement Preview(int limit)
    {
        var parameters = new List<SqlValue>();
        if (view.Provider == DatabaseProvider.SqlServer)
        {
            parameters.Add(Integer(SqlSyntax.OffsetName, 0));
        }

        parameters.Add(Integer(SqlSyntax.LimitName, limit));
        return Build($"{Alias}.*", null, parameters, body => _syntax.Page("*", body + _syntax.NoOrder, hasOffset: false));
    }

    /// <summary>
    /// 列の元の表を調べるための SQL。Oracle のドライバーは、包んだ SQL では元の表を返さないため、
    /// 管理者の SQL をそのまま使う。条件と行の制限は付けない（実行はせず、列の情報だけを読む）。
    /// </summary>
    public SqlStatement Describe()
    {
        var source = view.Config.Source;
        if (source.Mode == SourceMode.Table)
        {
            var schema = string.IsNullOrEmpty(source.Schema) ? "" : _syntax.Quote(source.Schema) + ".";
            return new($"SELECT * FROM {schema}{_syntax.Quote(source.Table!)}", []);
        }

        var userNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var with = string.IsNullOrWhiteSpace(source.WithClause)
            ? ""
            : $"WITH {Render(SqlTemplate.Parse(source.WithClause, view.Provider, SqlPart.With))}\n";
        // 末尾の「--」で後ろが消えないよう改行で終える
        var text = $"{with}{Render(SqlTemplate.Parse(source.Sql, view.Provider))}\n";
        return new(text, [.. userNames.Select(UserValue)]);

        string Render(SqlTemplate template)
        {
            template.EnsureParameters(view.UserParameters);
            return template.Render(
                name =>
                {
                    var key = view.UserParameters.Keys.First(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
                    userNames.Add(key);
                    return _syntax.Parameter(key);
                },
                "1 = 1");
        }
    }

    public SqlStatement Count() => Build("COUNT(*)", null, [], x => x);

    /// <summary>定義と行の制限の中で、列が指定した値の行を数える。編集した行が見られる範囲にあるかを確かめる。</summary>
    public SqlStatement CountWhere(IReadOnlyList<(string Column, SqlValue Value)> equals) => Where("COUNT(*)", equals);

    /// <summary>定義と行の制限の中で、列が指定した値の行の、指定した列を読む。保存した後の値を読み直す。</summary>
    public SqlStatement RowWhere(IReadOnlyList<string> columns, IReadOnlyList<(string Column, SqlValue Value)> equals)
        => Where(string.Join(", ", columns.Select(Column)), equals);

    private SqlStatement Where(string select, IReadOnlyList<(string Column, SqlValue Value)> equals)
    {
        var parameters = new List<SqlValue>();
        var conditions = equals.Select(x =>
        {
            if (x.Value.Value is null)
            {
                return $"{Column(x.Column)} IS NULL";
            }

            parameters.Add(x.Value);
            return $"{Column(x.Column)} = {_syntax.Parameter(x.Value.Name)}";
        });
        return Build(select, string.Join(" AND ", conditions), parameters, x => x);
    }

    /// <summary>列の値の一覧（重複なし）。行の条件と、この問い合わせの条件で絞る。選択肢を見られる行の値に限るために使う。</summary>
    public SqlStatement Values(string column) => Build($"DISTINCT {Column(column)}", null, [], x => x);

    /// <param name="columns">集計が決まっている列。</param>
    public SqlStatement Totals(IReadOnlyList<string> columns) => Totals(columns, [], []);

    /// <summary>集計と、ガントの表示期間を 1 回の問い合わせで取る。</summary>
    /// <param name="rangeStarts">最小を取る列（線の開始とマイルストーン）。別名は __min0、__min1…</param>
    /// <param name="rangeEnds">最大を取る列（線の終了とマイルストーン）。別名は __max0、__max1…</param>
    public SqlStatement Totals(IReadOnlyList<string> columns, IReadOnlyList<string> rangeStarts, IReadOnlyList<string> rangeEnds)
        => Build(
            string.Join(", ", columns.Select(Total)
                .Concat(rangeStarts.Select((x, i) => $"MIN({Column(x)}) AS {_syntax.Quote($"__min{i}")}"))
                .Concat(rangeEnds.Select((x, i) => $"MAX({Column(x)}) AS {_syntax.Quote($"__max{i}")}"))),
            null, [], x => x);

    private string Total(string name)
    {
        var column = view.FindColumn(name)!;
        var function = column.Aggregate switch
        {
            Aggregate.Sum => $"SUM({_syntax.Summable(Column(name), column.DbType)})",
            Aggregate.Avg => $"AVG({_syntax.Summable(Column(name), column.DbType)})",
            Aggregate.Min => $"MIN({Column(name)})",
            Aggregate.Max => $"MAX({Column(name)})",
            Aggregate.Count => $"COUNT({Column(name)})",
            _ => throw new ArgumentException($"集計のない列です：{name}", nameof(name)),
        };
        return $"{function} AS {_syntax.Quote(name)}";
    }

    private SqlStatement Build(string select, string? extraCondition, List<SqlValue> extraParameters, Func<string, string> page)
    {
        var source = view.Config.Source;
        var userNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var compiler = new FilterCompiler(_syntax, today);
        var sql = source.Mode == SourceMode.Sql ? SqlTemplate.Parse(source.Sql, view.Provider) : null;
        var isInside = sql?.HasFilterMarker == true;
        var condition = compiler.Compile(filter, name =>
        {
            var column = view.FindColumn(name)!;
            // 管理者が書いた列名の末尾に「--」があっても、後ろの条件が消えないよう改行を入れる
            return (column, isInside ? $"({column.FilterExpression}\n)" : Column(name));
        });

        // 管理者の SQL の後には必ず改行を入れ、末尾の「--」で閉じ括弧が消えないようにする
        var from = sql is null
            ? (string.IsNullOrEmpty(source.Schema) ? "" : _syntax.Quote(source.Schema) + ".") + _syntax.Quote(source.Table!)
            : $"(\n{Render(sql, condition is null ? "1 = 1" : $"({condition})")}\n)";
        var conditions = view.RowFilters
            .Select(x => $"({Render(SqlTemplate.Parse(x, view.Provider, SqlPart.Condition))}\n)")
            .Append(isInside ? null : condition)
            .Append(extraCondition)
            .OfType<string>()
            .ToList();
        var with = sql is null || string.IsNullOrWhiteSpace(source.WithClause)
            ? ""
            : $"WITH {Render(SqlTemplate.Parse(source.WithClause, view.Provider, SqlPart.With))}\n";
        var body = $"SELECT {select}\nFROM {from} {Alias}"
            + (conditions.Count == 0 ? "" : $"\nWHERE {string.Join("\nAND ", conditions)}");
        return new SqlStatement(
            with + page(body),
            [.. userNames.Select(UserValue), .. compiler.Parameters, .. extraParameters]);

        string Render(SqlTemplate template, string filterSql = "1 = 1")
        {
            template.EnsureParameters(view.UserParameters);
            return template.Render(
                name =>
                {
                    var key = view.UserParameters.Keys.First(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
                    userNames.Add(key);
                    return _syntax.Parameter(key);
                },
                filterSql);
        }
    }

    /// <summary>「先頭から k−1 列が等しく、k 列目が後ろ」を、すべての k についてつなぐ。</summary>
    private string After(IReadOnlyList<SortKey> sort, CursorPosition position, List<SqlValue> parameters)
    {
        var choices = new List<string>();
        var equals = new List<string>();
        for (var i = 0; i < sort.Count; i++)
        {
            var x = SortExpression(sort[i].Column);
            var (value, dbType) = position.Values[i];
            if (value is null)
            {
                // 空の値は最後なので、この列でこれより後ろはない
                equals.Add($"{x} IS NULL");
                continue;
            }

            var column = AnyColumn(sort[i].Column);
            var name = $"k{i}";
            var marker = _syntax.Parameter(name);
            // 文字に直して比べる列では、元の型を使わない
            var isCast = column.Type == ColumnType.Text && !DbTypeName.IsText(column.DbType);
            parameters.Add(new(name, column.Type, value, isCast ? null : dbType));
            var isAfter = $"({x} {(sort[i].Direction == SortDirection.Asc ? '>' : '<')} {marker} OR {x} IS NULL)";
            choices.Add(equals.Count == 0 ? isAfter : $"({string.Join(" AND ", equals)} AND {isAfter})");
            equals.Add($"{x} = {marker}");
        }

        return choices.Count == 0 ? "1 = 0" : $"({string.Join(" OR ", choices)})";
    }

    private SqlValue UserValue(string name) => view.UserParameters[name] switch
    {
        DateTime x => new(name, ColumnType.DateTime, x.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), null),
        var x => new(name, ColumnType.Text, x?.ToString(), null),
    };

    private string Column(string name) => $"{Alias}.{_syntax.Quote(name)}";

    private string SortExpression(string name) => TextOperand.Of(_syntax, AnyColumn(name), Column(name)).Expression;

    /// <summary>見せない列でも、行を一意にする列なら並べ替えの内部で使う。</summary>
    private ScreenColumn AnyColumn(string name) => view.FindColumn(name)
        ?? view.Config.Columns.FirstOrDefault(x => x.Name == name)
        ?? new ScreenColumn(name, name, ColumnType.Text);

    private static SqlValue Integer(string name, int value)
        => new(name, ColumnType.Number, value.ToString(CultureInfo.InvariantCulture), null);
}
