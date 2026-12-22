namespace DataViewer.Core.Menus;

public enum MenuLinkType
{
    /// <summary>下位のメニューを並べるページ。</summary>
    Page,

    /// <summary>外部のサイト。</summary>
    Url,

    /// <summary>検索画面。</summary>
    Screen,
}

/// <param name="ParentId">最上位なら null。</param>
/// <param name="Target">Page なら「/sales」の形の URL、Url なら外部の URL、Screen なら検索画面の ID。</param>
public sealed record MenuConfig(
    string? ParentId,
    int SortOrder,
    string Name,
    string Description,
    string BackColor,
    string ForeColor,
    string IconId,
    MenuLinkType LinkType,
    string Target);
