using DataViewer.Core.Queries;

namespace DataViewer.Core.Tests;

public sealed class SqlTemplateTests
{
    [Theory]
    [InlineData("SELECT 1 FROM T WHERE ID = :userId", "SELECT 1 FROM T WHERE ID = @userId")]
    [InlineData("SELECT ':userId' FROM T -- :userId", "SELECT ':userId' FROM T -- :userId")]
    [InlineData("SELECT /* :userId */ \"a:userId\", [b:userId]", "SELECT /* :userId */ \"a:userId\", [b:userId]")]
    [InlineData("SELECT x::text FROM t WHERE id = :userId", "SELECT x::text FROM t WHERE id = @userId")]
    [InlineData("SELECT 'it''s :userId', :userId", "SELECT 'it''s :userId', @userId")]
    [InlineData("SELECT $$ :userId $$, q'[ :userId ' ]', :userId", "SELECT $$ :userId $$, q'[ :userId ' ]', @userId")]
    [InlineData("SELECT $a$ $$ :userId $a$, :userId", "SELECT $a$ $$ :userId $a$, @userId")]
    [InlineData(@"SELECT E'it\'s :userId', :userId", @"SELECT E'it\'s :userId', @userId")]
    [InlineData("SELECT USERNAME FROM V$SESSION, B$X WHERE ID = :userId", "SELECT USERNAME FROM V$SESSION, B$X WHERE ID = @userId")]
    [InlineData("SELECT 1 -- 最後の行\nFROM T WHERE ID = :userId", "SELECT 1 -- 最後の行\nFROM T WHERE ID = @userId")]
    [InlineData("WITH a AS (SELECT 1) SELECT * FROM a;", "WITH a AS (SELECT 1) SELECT * FROM a")]
    [InlineData("  (SELECT 1) UNION (SELECT 2) ; -- おわり", "(SELECT 1) UNION (SELECT 2)")]
    [InlineData("-- 説明\nSELECT ';', LAST_UPDATE, t.DELETE FROM t", "-- 説明\nSELECT ';', LAST_UPDATE, t.DELETE FROM t")]
    public void パラメーターだけを変換する(string sql, string expected)
        => Assert.Equal(expected, SqlTemplate.Parse(sql).Render(x => "@" + x));

    [Fact]
    public void 使っているパラメーターの名前が分かる()
        => Assert.Equal(["department", "userId"],
            SqlTemplate.Parse("SELECT :userId, :department, :userId").ParameterNames.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("")]
    [InlineData("   -- 何もない")]
    [InlineData("SELECT 1; DELETE FROM T")]
    [InlineData("SELECT 1 DELETE FROM T")]
    [InlineData("UPDATE T SET A = 1")]
    [InlineData("SELECT * INTO B FROM A")]
    [InlineData("WITH a AS (DELETE FROM t RETURNING *) SELECT * FROM a")]
    [InlineData("EXEC sp_who")]
    [InlineData("SELECT 'とじていない")]
    [InlineData("SELECT /* とじていない")]
    public void SELECT一文でなければ受け付けない(string sql)
        => Assert.Throws<SqlTemplateException>(() => SqlTemplate.Parse(sql));
}
