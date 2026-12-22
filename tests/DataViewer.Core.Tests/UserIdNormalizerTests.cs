using System.Globalization;
using DataViewer.Core.Identity;

namespace DataViewer.Core.Tests;

public class UserIdNormalizerTests
{
    private static readonly UserIdRule Default = new();

    public static TheoryData<string, UserIdRule, string> Cases => new()
    {
        { @"EXAMPLE\u1001", Default, "U1001" },
        { "u1001@example.com", new UserIdRule(StripUpnSuffix: true), "U1001" },
        { "u1001@example.com", Default, "U1001@EXAMPLE.COM" },
        { @"EXAMPLE\u1001", new UserIdRule(StripDomain: false, Casing: UserIdCasing.Keep), @"EXAMPLE\u1001" },
        { "U1001", new UserIdRule(Casing: UserIdCasing.Lower), "u1001" },
        { " u1001 ", Default, "U1001" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void 規則に従って変換する(string raw, UserIdRule rule, string expected)
        => Assert.Equal(expected, UserIdNormalizer.Normalize(raw, rule));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(@"EXAMPLE\")]
    public void 空になる名前は受け付けない(string raw)
        => Assert.Throws<ArgumentException>(() => UserIdNormalizer.Normalize(raw, Default));

    [Fact]
    public void 大文字への変換はサーバーの言語設定に左右されない()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            // トルコ語では i の大文字が I にならない
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal("MIKI", UserIdNormalizer.Normalize("miki", Default));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
