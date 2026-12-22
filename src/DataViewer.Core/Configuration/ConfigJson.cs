using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataViewer.Core.Configuration;

/// <summary>設定を保存するときの JSON の形式。</summary>
public static class ConfigJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        // 履歴を人が読めるよう、日本語をそのまま保存する。HTML には埋め込まない
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
