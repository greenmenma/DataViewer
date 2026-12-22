using DataViewer.Core.Queries;
using static DataViewer.Core.Queries.DatabaseProvider;

namespace DataViewer.Core.Tests;

public sealed class SqlTemplateTests
{
    [Theory]
    [InlineData(SqlServer, "SELECT 1 FROM T WHERE ID = :userId", "SELECT 1 FROM T WHERE ID = @userId")]
    [InlineData(SqlServer, "SELECT ':userId' FROM T -- :userId", "SELECT ':userId' FROM T -- :userId")]
    [InlineData(SqlServer, "SELECT /* :userId */ \"a:userId\", [b:userId]", "SELECT /* :userId */ \"a:userId\", [b:userId]")]
    [InlineData(PostgreSql, "SELECT x::text FROM t WHERE id = :userId", "SELECT x::text FROM t WHERE id = @userId")]
    [InlineData(SqlServer, "SELECT 'it''s :userId', :userId", "SELECT 'it''s :userId', @userId")]
    [InlineData(PostgreSql, "SELECT $$ :userId $$, :userId", "SELECT $$ :userId $$, @userId")]
    [InlineData(DatabaseProvider.Oracle, "SELECT q'[ :userId ' ]', :userId", "SELECT q'[ :userId ' ]', @userId")]
    [InlineData(PostgreSql, "SELECT $a$ $$ :userId $a$, :userId", "SELECT $a$ $$ :userId $a$, @userId")]
    [InlineData(PostgreSql, @"SELECT E'it\'s :userId', :userId", @"SELECT E'it\'s :userId', @userId")]
    [InlineData(DatabaseProvider.Oracle, "SELECT USERNAME FROM V$SESSION, B$X WHERE ID = :userId", "SELECT USERNAME FROM V$SESSION, B$X WHERE ID = @userId")]
    [InlineData(SqlServer, "SELECT 1 -- 最後の行\nFROM T WHERE ID = :userId", "SELECT 1 -- 最後の行\nFROM T WHERE ID = @userId")]
    [InlineData(SqlServer, "WITH a AS (SELECT 1) SELECT * FROM a;", "WITH a AS (SELECT 1) SELECT * FROM a")]
    [InlineData(SqlServer, "  (SELECT 1) UNION (SELECT 2) ; -- おわり", "(SELECT 1) UNION (SELECT 2)")]
    [InlineData(SqlServer, "-- 説明\nSELECT ';', LAST_UPDATE, t.DELETE FROM t", "-- 説明\nSELECT ';', LAST_UPDATE, t.DELETE FROM t")]
    public void パラメーターだけを変換する(DatabaseProvider provider, string sql, string expected)
        => Assert.Equal(expected, SqlTemplate.Parse(sql, provider).Render(x => "@" + x));

    [Fact]
    public void 使っているパラメーターの名前が分かる()
        => Assert.Equal(["department", "userId"],
            SqlTemplate.Parse("SELECT :userId, :department, :userId", SqlServer).ParameterNames.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(SqlServer, "")]
    [InlineData(SqlServer, "   -- 何もない")]
    [InlineData(SqlServer, "SELECT 1; DELETE FROM T")]
    [InlineData(SqlServer, "SELECT 1 DELETE FROM T")]
    [InlineData(SqlServer, "UPDATE T SET A = 1")]
    [InlineData(SqlServer, "SELECT * INTO B FROM A")]
    [InlineData(PostgreSql, "WITH a AS (DELETE FROM t RETURNING *) SELECT * FROM a")]
    [InlineData(SqlServer, "EXEC sp_who")]
    [InlineData(SqlServer, "SELECT 'とじていない")]
    [InlineData(SqlServer, "SELECT /* とじていない")]
    public void SELECT一文でなければ受け付けない(DatabaseProvider provider, string sql)
        => Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse(sql, provider));

    [Theory]
    [InlineData(SqlServer, "SELECT /* /* */ ' */ 1; DELETE FROM T --'")]
    [InlineData(PostgreSql, "SELECT /* /* */ ' */ 1; DELETE FROM T --'")]
    [InlineData(DatabaseProvider.Oracle, "SELECT /* /* */ 1 FROM T; DELETE FROM T")]
    [InlineData(PostgreSql, "SELECT x['a]'] ; DELETE FROM T --']")]
    [InlineData(DatabaseProvider.Oracle, "SELECT $$ ; DELETE FROM T --$$")]
    [InlineData(SqlServer, "SELECT q'[' ; DELETE FROM T --]'")]
    [InlineData(SqlServer, @"SELECT e'\' ; DELETE FROM T --'")]
    [InlineData(SqlServer, "SELECT 1.DELETE FROM T")]
    [InlineData(SqlServer, "SELECT 1e5DELETE FROM T")]
    [InlineData(SqlServer, "SELECT 1 SHUTDOWN")]
    [InlineData(SqlServer, "SELECT 1 SET NOCOUNT ON")]
    public void 書き込みや複数の文を見つける(DatabaseProvider provider, string sql)
        => Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse(sql, provider));

    [Theory]
    [InlineData(SqlServer, "SELECT [DELETE], t.[a;b], [t].DELETE, \"t\".DELETE FROM T t")]
    [InlineData(SqlServer, "SELECT t1.DELETE FROM T t1")]
    [InlineData(SqlServer, "SELECT 1 /* 外 /* 内 */ ; */ FROM T")]
    [InlineData(PostgreSql, "SELECT tags[1], 1.5e3 FROM T")]
    [InlineData(PostgreSql, "SELECT x AS set FROM T")]
    [InlineData(DatabaseProvider.Oracle, "SELECT q'[it's; ok]' FROM DUAL")]
    [InlineData(DatabaseProvider.Oracle, "SELECT nq'{it's; ok}' FROM DUAL")]
    public void 正しいSQLは受け付ける(DatabaseProvider provider, string sql)
        => Assert.Equal(sql, SqlTemplate.Parse(sql, provider).Render(x => x));
}
