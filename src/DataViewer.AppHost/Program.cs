// VS 2026 の F5 で起動する。ブラウザーは server の URL を開く。
// Windows 認証（NTLM）は中継を通すと認証できないため、Vite の開発サーバーは使わず、
// 画面をビルドしてサーバーから直接配る（本番の IIS と同じ形）。
var builder = DistributedApplication.CreateBuilder(args);

const string clientPath = "../DataViewer.Client";

// パッケージを入れてから 1 回だけビルドする。サーバーは画面のフォルダーができてから起動する
var clientBuild = builder.AddJavaScriptApp("client-build", clientPath, "build:dev");

// 画面のコードを直すと、ビルドし直す。ブラウザーを読み込み直すと反映される
builder.AddJavaScriptApp("client", clientPath, "build:watch")
    .WaitForCompletion(clientBuild);

// Windows の既定（C:\ProgramData\DataViewer\...）ではなく、リポジトリの中に置き、本番へ写しやすくする
var dataDirectory = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../DataViewer.Server/App_Data"));
builder.AddDotnetProject("server", "../DataViewer.Server/DataViewer.Server.csproj",
        options => options.LaunchProfileName = "aspire")
    .WithEnvironment("Storage__DataDirectory", dataDirectory)
    .WaitForCompletion(clientBuild);

builder.Build().Run();
