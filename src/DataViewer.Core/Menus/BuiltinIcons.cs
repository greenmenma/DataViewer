namespace DataViewer.Core.Menus;

/// <summary>組み込みのアイコン。絵は画面側（features/menu/icons.tsx）にある。</summary>
public static class BuiltinIcons
{
    public const string Prefix = "builtin:";

    /// <summary>登録した画像を指す ID の先頭。</summary>
    public const string AssetPrefix = "asset:";

    public static IReadOnlySet<string> Names { get; } = new HashSet<string>
    {
        "folder", "list", "cart", "truck", "factory", "box", "users", "user", "building", "calendar", "clock", "chart",
        "table", "document", "clipboard", "yen", "tag", "search", "settings", "mail", "globe", "link", "wrench", "star",
    };
}
