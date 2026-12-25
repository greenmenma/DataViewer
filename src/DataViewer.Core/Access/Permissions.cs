using DataViewer.Core.Configuration;

namespace DataViewer.Core.Access;

public enum Right
{
    View,
    Edit,
    Insert,
    Delete,
    Export,
    Print,
}

public enum Effect
{
    Allow,
    Deny,
}

public enum SubjectType
{
    User,
    Group,
}

/// <summary>権限を設定する相手。</summary>
public sealed record Subject(SubjectType Type, string Id);

public enum ResourceType
{
    Menu,
    Screen,

    /// <summary>設定画面の利用。</summary>
    Admin,
}

/// <summary>権限を設定する対象。</summary>
public sealed record Resource(ResourceType Type, string Id)
{
    /// <summary>その種類のすべて。</summary>
    public const string All = "*";

    /// <summary>
    /// メニューと検索画面の全体。どのフォルダーと画面も、最後にここの設定を引き継ぐ。
    /// 保存する ID は、引き継ぎのなかった版の「すべての検索画面」と同じにしている。
    /// </summary>
    public static Resource Overall { get; } = new(ResourceType.Screen, All);

    /// <summary>設定を保存するときの ID。</summary>
    public string Key => $"{Type}:{Id}";

    public static Resource? Parse(string key)
        => key.Split(':', 2) is [var type, { Length: > 0 } id] && Enum.TryParse<ResourceType>(type, out var parsed)
            && Enum.IsDefined(parsed) && type == parsed.ToString()
            ? new(parsed, id)
            : null;
}

/// <summary>システムの利用許可。</summary>
public sealed record AccessRulesConfig(IReadOnlyList<AccessRule> Rules)
{
    /// <summary>1 件だけ持つ設定なので、ID は固定。</summary>
    public const string Id = "default";

    public static AccessRulesConfig Empty { get; } = new([]);

    public IReadOnlyList<AccessRule> Rules { get; } = Rules.WithoutNulls();
}

public sealed record AccessRule(Subject Subject, Effect Effect);

/// <summary>1 つの対象に設定した権限。</summary>
/// <param name="Inherits">
/// ここで決まらないとき、上のフォルダーと全体の設定を引き継ぐか。
/// null は、引き継ぎのなかった版で保存した設定（<see cref="PermissionMigration"/> で移す）。
/// </param>
public sealed record PermissionsConfig(IReadOnlyList<PermissionEntry> Entries, bool? Inherits = null)
{
    public static PermissionsConfig Empty { get; } = new([]);

    public IReadOnlyList<PermissionEntry> Entries { get; } = Entries.WithoutNulls();
}

public sealed record PermissionEntry(Subject Subject, Right Right, Effect Effect);

/// <param name="Reason">管理者だけに見せる、判定の理由。</param>
public sealed record Decision(bool IsAllowed, string Reason);
