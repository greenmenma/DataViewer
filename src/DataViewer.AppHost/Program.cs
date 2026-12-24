// VS 2026 の F5 で起動する。ブラウザーは server の URL を開く。
// Windows 認証（NTLM）は中継を通すと認証できないため、Vite の開発サーバーは使わず、
// 画面をビルドしてサーバーから直接配る（本番の IIS と同じ形）。
var builder = DistributedApplication.CreateBuilder(args);

const string clientPath = "../DataViewer.Client";

// パッケージを入れてから 1 回だけビルドする。サーバーは画面のフォルダーができてから起動する
var clientBuild = builder.AddJavaScriptApp("client-build", clientPath, "build:dev");

// 画面のコードを直すと、ビルドし直す。ブラウザーを読み込み直すと反映される
// パッケージは client-build だけが入れる。同じフォルダーで 2 つ同時に入れると、Windows では失敗しやすい
builder.AddJavaScriptApp("client", clientPath, "build:watch")
    .WithNpm(install: false)
    .WaitForCompletion(clientBuild);

// Windows の既定（C:\ProgramData\DataViewer\...）ではなく、リポジトリの中に置き、本番へ写しやすくする
var dataDirectory = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../DataViewer.Server/App_Data"));
builder.AddDotnetProject("server", "../DataViewer.Server/DataViewer.Server.csproj",
        options => options.LaunchProfileName = "aspire")
    .WithEnvironment("Storage__DataDirectory", dataDirectory)
    // Aspire の中継を挟まず、ブラウザーからサーバーへ直接つなぐ（本番の IIS と同じ。Windows 認証は接続ごとに認証するため）
    .WithEndpoint("http", endpoint => endpoint.IsProxied = false)
    .WaitForCompletion(clientBuild);

builder.Build().Run();
