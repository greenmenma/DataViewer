using System.Text.Encodings.Web;

namespace DataViewer.Server.Hosting;

public static class SpaIndexRenderer
{
    private const string Placeholder = "<base href=\"/\">";

    /// <summary>画面の HTML に、アクセスされたアプリの場所を書き込む。</summary>
    public static string Render(string html, PathString pathBase)
    {
        if (!html.Contains(Placeholder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"index.html に {Placeholder} がありません。");
        }

        var href = HtmlEncoder.Default.Encode(pathBase.ToUriComponent().TrimEnd('/') + "/");
        return html.Replace(Placeholder, $"<base href=\"{href}\">", StringComparison.Ordinal);
    }
}
