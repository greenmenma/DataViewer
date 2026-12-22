using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataViewer.Core.Configuration;

/// <summary>設定を保存するときの JSON の形式。</summary>
public static class ConfigJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    /// <summary>API と保存の両方に共通する形式。</summary>
    public static void Configure(JsonSerializerOptions options)
    {
        // kind などの種類の印が先頭になくても読めるようにする
        options.AllowOutOfOrderMetadataProperties = true;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            // 履歴を人が読めるよう、日本語をそのまま保存する。HTML には埋め込まない
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        Configure(options);
        return options;
    }
}

public static class ListExtensions
{
    /// <summary>JSON では一覧やその中に null を渡せるため、取り除く。</summary>
    public static IReadOnlyList<T> WithoutNulls<T>(this IEnumerable<T>? items) where T : class
        => items is null ? [] : [.. items.Where(x => x is not null)];
}
