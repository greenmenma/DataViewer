using DataViewer.Core.Screens;

namespace DataViewer.Core.Tests;

public sealed class LinkTemplateTests
{
    private static readonly HashSet<string> Columns = ["ID", "顧客コード"];

    [Theory]
    [InlineData("https://example.co.jp/items/{ID}?c={顧客コード}")]
    [InlineData("https://example.co.jp")]
    [InlineData("/sales/orders")]
    [InlineData("{ID}")]
    public void 使えるURL(string url) => Assert.Null(LinkTemplate.Validate(url, Columns));

    [Theory]
    [InlineData("")]
    [InlineData("javascript:alert({ID})")]
    [InlineData("//evil.example/{ID}")]
    [InlineData("/\\evil.example")]
    [InlineData("/{ID}")]
    [InlineData("https://{ID}/x")]
    [InlineData("https://example.co.jp{ID}/x")]
    [InlineData("https://user:{ID}@example.co.jp/")]
    [InlineData("{ID}{顧客コード}")]
    [InlineData("https://example.co.jp/{NONE}")]
    public void 使えないURL(string url) => Assert.NotNull(LinkTemplate.Validate(url, Columns));
}
