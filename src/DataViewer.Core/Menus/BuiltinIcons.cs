using System.Text.RegularExpressions;

namespace DataViewer.Core.Menus;

/// <summary>組み込みのアイコン。絵は画面側（features/menu/icons.tsx）にある。</summary>
public static partial class BuiltinIcons
{
    public const string Prefix = "builtin:";

    /// <summary>登録した画像を指す ID の先頭。</summary>
    public const string AssetPrefix = "asset:";

    public static IReadOnlySet<string> Names { get; } = new HashSet<string>
    {
        "folder", "list", "cart", "truck", "factory", "box", "users", "user", "building", "calendar", "clock", "chart",
        "table", "document", "clipboard", "yen", "tag", "search", "settings", "mail", "globe", "link", "wrench", "star",
        "home", "database", "pie", "trend", "gauge", "warehouse", "barcode", "scale", "receipt", "wallet", "card", "calculator",
        "phone", "message", "bell", "bookmark", "flag", "pin", "map", "key", "lock", "shield", "check", "warning",
        "info", "help", "edit", "print", "download", "upload", "archive", "layers", "tree", "sync", "heart", "bulb",
        "monitor", "camera", "flask", "bolt", "drop", "leaf", "book", "badge", "store", "ship", "plane", "car",
    };

    /// <summary>組み込みのアイコンか、登録した画像を指す ID か。画像があるかまでは確かめない。</summary>
    public static bool IsIconId(string id)
        => id.StartsWith(AssetPrefix, StringComparison.Ordinal)
            || (id.StartsWith(Prefix, StringComparison.Ordinal) && Names.Contains(id[Prefix.Length..]));

    /// <summary>「#2F7D5B」の形か。</summary>
    public static bool IsColor(string color) => Color().IsMatch(color);

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}\z")]
    private static partial Regex Color();
}
