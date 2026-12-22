# IIS への発行手順

`Default Web Site` の下の好きな名前のフォルダーに、Web Deploy で発行します。

> **発行は Windows の PC からだけ行えます。** Web Deploy の道具が Windows 専用のためです。開発とテストは Mac でもできます。

この手順は、まだ実際の Windows Server では確認していません。初回の発行で確認し、違いがあれば直してください。

## 1. サーバーの準備（最初の 1 回）

サーバーに次のものを入れます。

| 必要なもの | 備考 |
|---|---|
| IIS | 役割サービス「Windows 認証」「管理サービス」「IIS 管理スクリプトおよびツール」を含める |
| [.NET 11 Hosting Bundle](https://dotnet.microsoft.com/download/dotnet/11.0) | **IIS より後に**入れる。入れた後に `iisreset` を実行する |
| [Web Deploy](https://www.iis.net/downloads/microsoft/web-deploy) | 「完全」を選んで入れる。発行元の PC からポート 8172 に接続できるようにする |

次に、`scripts/iis/Setup-DataViewerSite.ps1` をサーバーにコピーし、管理者の PowerShell で実行します。`-WhatIf` を付けると、変更せずに内容だけを確認できます。

```powershell
.\Setup-DataViewerSite.ps1 -SubPath DataViewer -WhatIf
```

```powershell
.\Setup-DataViewerSite.ps1 -SubPath DataViewer
```

スクリプトは、専用のアプリケーションプール、アプリケーション、データの置き場所、Windows 認証を設定します。何度実行しても問題ありません。

## 2. 最初の管理者を指定する

指定しないと、誰も利用できません。サーバーの `C:\ProgramData\DataViewer\{フォルダー名}\appsettings.local.json` を作ります。文字コードは UTF-8 です。

```json
{
  "Access": {
    "BootstrapAdministrators": [ "U1001" ]
  }
}
```

ユーザー ID は、`DOMAIN\U1001` でログインする人なら `U1001` です。変更した後は、アプリケーションプールをリサイクルします。

このファイルは発行先の外にあるため、発行し直しても消えません。

## 3. 発行する

発行する PC に、.NET 11 SDK と Node.js 22.12 以降が必要です。画面のビルドも自動で行われます。

### Visual Studio から（おすすめ）

1. `DataViewer.Server` を右クリックし、「発行」を選びます。
2. `IIS-WebDeploy` を選び、「編集」でサーバー名、サイト名（`Default Web Site/{フォルダー名}`）、ユーザー名、パスワードを入力します。
3. 「接続の検証」が成功したら、「発行」を押します。

サーバー名とユーザー名を `IIS-WebDeploy.pubxml` に保存した場合は、コミットしないでください。

### コマンドから

パスワードがコマンドの履歴に残ります。共用の PC では使わないでください。

```powershell
dotnet publish src/DataViewer.Server -c Release /p:PublishProfile=IIS-WebDeploy /p:IisSubPath=DataViewer /p:MSDeployServiceURL=<サーバー名> /p:UserName=<ユーザー名> /p:Password=<パスワード>
```

## 4. 確認する

1. `http://{サーバー名}/{フォルダー名}/api/health` を開きます。IIS の Windows 認証を通った後、`{"status":"ok"}` が表示されます。
2. `http://{サーバー名}/{フォルダー名}/` を開きます。社内の PC なら、ログイン画面なしで表示されます。
3. フッタのユーザ ID が自分のものかを確認します。

## 別の名前で 2 つ目を発行する

手順 1〜3 を、別の `-SubPath` と `IisSubPath` で繰り返します。DB、設定、ログイン用の Cookie は、フォルダー名ごとに分かれます。

## 更新と、元に戻す方法

**更新する前に**、アプリケーションプールを止めて次の 2 つをコピーします。

- 発行先のフォルダー（`C:\inetpub\wwwroot\{フォルダー名}`）
- データの置き場所（`C:\ProgramData\DataViewer\{フォルダー名}`）

更新は、手順 3 をもう一度行うだけです。DB の構造は、起動時に自動で更新されます。

**元に戻すときは**、アプリケーションプールを止め、コピーした 2 つを**両方とも**戻してから起動します。プログラムだけを戻すと、新しい構造の DB を読めないことがあります。

## Entra ID でログインする場合

1. Entra ID にアプリを登録し、リダイレクト URI に `https://{サーバー名}/{フォルダー名}/signin-oidc` を指定します。HTTPS が必要です。大文字と小文字も、利用者が開く URL と合わせてください。
2. `Setup-DataViewerSite.ps1` を `-Authentication EntraId` で実行します。
3. `appsettings.local.json` に次を加えます。

```json
{
  "Authentication": {
    "Mode": "EntraId",
    "UserIdRule": { "StripUpnSuffix": true },
    "EntraId": { "TenantId": "<テナント ID>", "ClientId": "<クライアント ID>" }
  }
}
```

## うまくいかないとき

| 症状 | 原因と対処 |
|---|---|
| 500.19 エラー | Hosting Bundle がないか、IIS より先に入れた。入れ直して `iisreset` を実行する |
| 500.30 エラー | 起動に失敗している。イベントビューアーの「Windows ログ > Application」に理由が出る |
| 「データの置き場所に書き込めません」 | 権限が足りない。`Setup-DataViewerSite.ps1` をもう一度実行する |
| 「このシステムを利用できません」 | 管理者の指定がないか、ユーザー ID が違う。`logs` フォルダーのログに、判定したユーザー ID が出る |
| 何度もパスワードを聞かれる | サーバーの URL が、ブラウザーの「ローカル イントラネット」に入っていない |
| 設定の重複エラー | 親サイト（`Default Web Site`）の `web.config` が引き継がれている。親の設定を `<location path="." inheritInChildApplications="false">` で囲む |
| 発行でファイルが使用中と出る | アプリケーションプールを止めてから発行し直す |
