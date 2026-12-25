namespace DataViewer.Server.Hosting;

/// <summary>React の画面を、どのサブフォルダーに置いても動くように配信する。</summary>
public static class SpaEndpoints
{
    private const string IndexFile = "index.html";

    /// <summary>すべての応答に、ブラウザーの保護機能を有効にするヘッダを付ける。</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
        => app.Use((context, next) =>
        {
            // エラー処理でヘッダが消されても付くように、送信の直前に付ける
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                // 登録画像のように、個別にもっと厳しい指定をした応答はそのままにする
                headers.ContentSecurityPolicy = headers.ContentSecurityPolicy.Count > 0 ? headers.ContentSecurityPolicy :
                    "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'self'";
                headers.XContentTypeOptions = "nosniff";
                return Task.CompletedTask;
            });
            return next(context);
        });

    /// <summary>画面の部品（スクリプト、スタイル、画像）を配信する。</summary>
    public static IApplicationBuilder UseSpaFiles(this IApplicationBuilder app)
        // 書き換え前の index.html は、直接開けないようにする
        => app.UseWhen(
            context => !context.Request.Path.StartsWithSegments($"/{IndexFile}"),
            branch => branch.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = context =>
                {
                    // assets のファイル名は、内容が変わると名前も変わる
                    if (context.Context.Request.Path.StartsWithSegments("/assets"))
                    {
                        context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                    }
                },
            }));

    /// <summary>ファイル以外の URL には画面を返し、どの画面を出すかは React が決める。</summary>
    public static void MapSpa(this IEndpointRouteBuilder app)
        => app.MapFallback(async (HttpContext context, IWebHostEnvironment environment, CancellationToken ct) =>
        {
            var file = environment.WebRootFileProvider.GetFileInfo(IndexFile);
            if (!file.Exists)
            {
                return Results.Problem(environment.IsDevelopment()
                    ? "画面のファイルがありません。Visual Studio では DataViewer.AppHost をスタートアップ プロジェクトにして起動してください。"
                    : "画面のファイルがありません。画面をビルドしてください。", statusCode: 404);
            }

            using var reader = new StreamReader(file.CreateReadStream());
            var html = SpaIndexRenderer.Render(await reader.ReadToEndAsync(ct), context.Request.PathBase);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Content(html, "text/html; charset=utf-8");
        });
}
