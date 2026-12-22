using System.Globalization;
using DataViewer.Core.Filtering;
using DataViewer.Core.Queries;

namespace DataViewer.Core.Screens;

/// <summary>検査に通った検索条件を、SQL の条件に変換する。値はすべてパラメーターにする。</summary>
internal sealed class FilterCompiler(SqlSyntax syntax, DateOnly today)
{
    private readonly List<SqlValue> _parameters = [];

    public IReadOnlyList<SqlValue> Parameters => _parameters;

    /// <param name="find">列の名前から、列と SQL での書き方を求める。</param>
    /// <returns>条件が 1 つもなければ null。</returns>
    public string? Compile(FilterNode node, Func<string, (ScreenColumn Column, string Expression)> find)
    {
        if (node is FilterCondition condition)
        {
            var (column, expression) = find(condition.Column);
            return Compile(condition, column, expression);
        }

        var group = (FilterGroup)node;
        var items = group.Items.Select(x => Compile(x, find)).OfType<string>().ToList();
        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => $"({string.Join(group.Op == FilterOp.And ? " AND " : " OR ", items)})",
        };
    }

    private string Compile(FilterCondition condition, ScreenColumn column, string x) => column.Type switch
    {
        ColumnType.Text => CompileText(condition, column, x),
        ColumnType.Number => CompileNumber(condition, column, x),
        ColumnType.Boolean => CompileBoolean(condition, column, x),
        _ => CompileDate(condition, column, x),
    };

    private string CompileText(FilterCondition condition, ScreenColumn column, string x)
    {
        var (raw, dbType) = TextOperand.Of(syntax, column, x);
        // 固定長の型は、「等しい」なら末尾の空白が無視される。部分一致では自分で除く
        var trimmed = DbTypeName.IsFixedText(dbType) ? $"RTRIM({raw})" : raw;
        switch (condition.Operator)
        {
            case FilterOperator.IsNull:
                return syntax.HasEmptyString ? $"({raw} IS NULL OR {trimmed} = '')" : $"{trimmed} IS NULL";
            case FilterOperator.IsNotNull:
                return syntax.HasEmptyString ? $"({raw} IS NOT NULL AND {trimmed} <> '')" : $"{trimmed} IS NOT NULL";
            case FilterOperator.Eq:
                return $"{raw} = {Exact(condition.Values[0])}";
            case FilterOperator.Ne:
                return $"({raw} IS NULL OR {raw} <> {Exact(condition.Values[0])})";
            case FilterOperator.In:
                return $"{raw} IN ({string.Join(", ", condition.Values.Select(Exact))})";
        }

        var value = syntax.EscapeLike(condition.Values[0]);
        var (pattern, isNegative) = condition.Operator switch
        {
            FilterOperator.Contains => ($"%{value}%", false),
            FilterOperator.NotContains => ($"%{value}%", true),
            FilterOperator.StartsWith => ($"{value}%", false),
            FilterOperator.NotStartsWith => ($"{value}%", true),
            FilterOperator.EndsWith => ($"%{value}", false),
            FilterOperator.NotEndsWith => ($"%{value}", true),
            _ => throw Unsupported(condition),
        };
        // 固定長の型で渡すと、末尾に空白が足されて一致しなくなる
        var marker = Add(ColumnType.Text, pattern, DbTypeName.IsFixedText(dbType) ? null : dbType);
        return isNegative
            ? $"({raw} IS NULL OR {trimmed} NOT LIKE {marker} ESCAPE '\\')"
            : $"{trimmed} LIKE {marker} ESCAPE '\\'";

        string Exact(string text) => Add(ColumnType.Text, text, dbType);
    }

    private string CompileNumber(FilterCondition condition, ScreenColumn column, string x)
    {
        return condition.Operator switch
        {
            FilterOperator.IsNull => $"{x} IS NULL",
            FilterOperator.IsNotNull => $"{x} IS NOT NULL",
            FilterOperator.Eq => $"{x} = {Value(0)}",
            FilterOperator.Ne => $"({x} IS NULL OR {x} <> {Value(0)})",
            FilterOperator.In => $"{x} IN ({string.Join(", ", condition.Values.Select((_, i) => Value(i)))})",
            FilterOperator.Gte => $"{x} >= {Value(0)}",
            FilterOperator.Gt => $"{x} > {Value(0)}",
            FilterOperator.Lte => $"{x} <= {Value(0)}",
            FilterOperator.Lt => $"{x} < {Value(0)}",
            FilterOperator.Between => $"({x} >= {Value(0)} AND {x} <= {Value(1)})",
            _ => throw Unsupported(condition),
        };

        string Value(int index) => Add(ColumnType.Number, condition.Values[index], column.DbType);
    }

    private string CompileBoolean(FilterCondition condition, ScreenColumn column, string x) => condition.Operator switch
    {
        FilterOperator.IsNull => $"{x} IS NULL",
        FilterOperator.IsNotNull => $"{x} IS NOT NULL",
        FilterOperator.Eq when condition.Values[0] == "true" => syntax.IsTrue(x, column.DbType),
        FilterOperator.Eq => $"NOT ({syntax.IsTrue(x, column.DbType)})",
        _ => throw Unsupported(condition),
    };

    private string CompileDate(FilterCondition condition, ScreenColumn column, string x)
    {
        switch (condition.Operator)
        {
            case FilterOperator.IsNull:
                return $"{x} IS NULL";
            case FilterOperator.IsNotNull:
                return $"{x} IS NOT NULL";
            case FilterOperator.Ne:
                var excluded = FilterRange.Of(FilterOperator.Ne, condition.Values, today);
                return $"({x} IS NULL OR {x} < {Value(excluded.From!.Value)} OR {x} >= {Value(excluded.Before!.Value)})";
            case FilterOperator.In:
                return $"({string.Join(" OR ", condition.Values.Select(v => Within(FilterRange.Of(FilterOperator.Eq, [v], today))))})";
            default:
                return Within(FilterRange.Of(condition.Operator, condition.Values, today));
        }

        string Within(DateRange range) => (range.From, range.Before) switch
        {
            ({ } from, { } before) => $"({x} >= {Value(from)} AND {x} < {Value(before)})",
            ({ } from, null) => $"{x} >= {Value(from)}",
            (null, { } before) => $"{x} < {Value(before)}",
            _ => throw Unsupported(condition),
        };

        string Value(DateTime value)
            => Add(ColumnType.DateTime, value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), column.DbType);
    }

    private string Add(ColumnType type, string value, string? dbType)
    {
        var name = $"p{_parameters.Count}";
        _parameters.Add(new(name, type, value, dbType));
        return syntax.Parameter(name);
    }

    private static NotSupportedException Unsupported(FilterCondition condition)
        => new($"この型では使えない比較です：{condition.Operator}");
}

/// <summary>文字として比べるための書き方。</summary>
internal static class TextOperand
{
    /// <summary>文字の列なのに DB の型が文字でなければ（uuid など）、文字に直す。</summary>
    public static (string Expression, string? DbType) Of(SqlSyntax syntax, ScreenColumn column, string expression)
        => column.Type == ColumnType.Text && !DbTypeName.IsText(column.DbType)
            ? (syntax.CastToText(expression), null)
            : (expression, column.DbType);
}
