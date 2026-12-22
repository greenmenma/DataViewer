namespace DataViewer.Server.Api;

/// <summary>画面側が理由を判別できるよう、code を付けたエラー応答。</summary>
public static class ApiProblems
{
    public const string AccessDenied = "system_access_denied";
    public const string AdminRequired = "admin_required";
    public const string CsrfInvalid = "csrf_invalid";
    public const string SettingsConflict = "settings_conflict";
    public const string ValidationFailed = "validation_failed";

    public static IResult Create(int status, string code, string? detail = null)
        => Results.Problem(
            detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}
