using System.Text.Json.Nodes;

namespace DataViewer.Core.Configuration;

/// <summary>履歴や書き出しに、秘密の値を含めないようにする。</summary>
public static class ConfigSecrets
{
    public static string Remove(ConfigType type, string json)
    {
        if (type != ConfigType.Connection)
        {
            return json;
        }

        var node = JsonNode.Parse(json)!.AsObject();
        foreach (var account in new[] { "read", "write" })
        {
            (node[account] as JsonObject)?.Remove("protectedPassword");
        }

        return node.ToJsonString(ConfigJson.Options);
    }
}
