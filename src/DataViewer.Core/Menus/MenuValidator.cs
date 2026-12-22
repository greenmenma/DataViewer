using System.Text.RegularExpressions;
using DataViewer.Core.Configuration;
using DataViewer.Core.Screens;

namespace DataViewer.Core.Menus;

/// <summary>メニューの入力内容と、メニューどうしの関係を確かめる。</summary>
public sealed partial class MenuValidator : IConfigValidator
{
    private const int MaxUrlLength = 2_000;

    public static IEnumerable<ConfigError> ValidateInput(MenuConfig menu)
    {
        if (menu.Name.Length is 0 or > 100)
        {
            yield return new("name", "名前は 1〜100 文字で入力してください。");
        }

        if (menu.Description.Length > 200)
        {
            yield return new("description", "説明は 200 文字以内で入力してください。");
        }

        if (!Color().IsMatch(menu.BackColor))
        {
            yield return new("backColor", "背景色は「#2F7D5B」の形で入力してください。");
        }

        if (!Color().IsMatch(menu.ForeColor))
        {
            yield return new("foreColor", "文字色は「#FFFFFF」の形で入力してください。");
        }

        if (!menu.IconId.StartsWith(BuiltinIcons.AssetPrefix, StringComparison.Ordinal)
            && !(menu.IconId.StartsWith(BuiltinIcons.Prefix, StringComparison.Ordinal)
                && BuiltinIcons.Names.Contains(menu.IconId[BuiltinIcons.Prefix.Length..])))
        {
            yield return new("iconId", "アイコンを選んでください。");
        }

        if (menu.LinkType == MenuLinkType.Page && MenuPath.Validate(menu.Target) is { } message)
        {
            yield return new("target", message);
        }

        if (menu.LinkType == MenuLinkType.Url && !IsWebUrl(menu.Target))
        {
            yield return new("target", "外部の URL は「https://」か「http://」で始めてください。");
        }
    }

    public IEnumerable<ConfigError> Validate(ConfigSnapshot after)
    {
        var tree = new MenuTree(after);
        var same = tree.All.Where(x => x.Value.LinkType == MenuLinkType.Page)
            .GroupBy(x => x.Value.Target, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(x => x.Count() > 1);
        if (same is not null)
        {
            yield return new("target", $"「{same.Key}」は、すでに使われている URL です。");
        }

        var screens = after.All<ScreenConfig>(ConfigType.Screen);
        if (screens.Values.Select(x => x.Value.Path).FirstOrDefault(x => tree.FindPage(x) is not null) is { } used)
        {
            yield return new("target", $"「{used}」は、検索画面が使っている URL です。");
        }

        if (tree.All.FirstOrDefault(x => x.Value.LinkType == MenuLinkType.Screen && !screens.ContainsKey(x.Value.Target)) is { } broken)
        {
            yield return new("target", $"「{broken.Value.Name}」のリンク先の検索画面を選んでください。");
        }

        foreach (var node in tree.All.Where(x => x.Value.ParentId is not null))
        {
            var parent = tree.Find(node.Value.ParentId!);
            if (parent is null || parent.Value.LinkType != MenuLinkType.Page)
            {
                yield return new("parentId", $"「{node.Value.Name}」の親には、下位メニューのページを選んでください。");
            }
            else if (tree.IsInCycle(node))
            {
                yield return new("parentId", "自分自身や、自分の下にあるメニューの中へは移動できません。");
                yield break;
            }
        }
    }

    private static bool IsWebUrl(string url)
        => url.Length <= MaxUrlLength
            && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}\z")]
    private static partial Regex Color();
}
