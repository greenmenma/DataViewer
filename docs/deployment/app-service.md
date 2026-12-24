# Azure App Service への発行手順

App Service（Windows）に発行するときの手順です。IIS への発行は [iis.md](iis.md) を見てください。

> この手順は、まだ実際の App Service では確認していません。初回の発行で確認し、違いがあれば直してください。

## 1. IIS との違い

| 項目 | IIS | App Service |
|---|---|---|
| 設定の保存先 | SQLite（データの置き場所の `dataviewer.db`） | **SQL Server（Azure SQL Database）**。App Service の保存領域はネットワーク共有のため、SQLite は起動時に断ります |
| データの置き場所（鍵、ログ、一時ファイル） | `C:\ProgramData\DataViewer\{フォルダー名}` | `%HOME%\data\DataViewer`（App Service が守る永続の領域） |
| 認証 | Windows 認証 | Entra ID |
| サーバー固有の設定 | `appsettings.local.json` | App Service の「環境変数」（アプリ設定と接続文字列）。データの置き場所に `appsettings.local.json` を置いても読みます |
| 自動バックアップ | DB と鍵を毎日写す | 鍵だけを毎日写す。DB は Azure SQL のバックアップ（既定で有効）で守る |
| 台数 | 1 台 | **1 台**。出力・印刷の預かりとグループの判定結果がメモリにあるため、スケールアウトしない |
| 1 回の処理の長さ | 出力は最長 10 分 | **約 230 秒まで**。App Service の前段の負荷分散装置が、応答のない要求を約 230 秒で切り、この時間は変えられません。出力の制限時間を 200 秒にし（手順 3 の `Export__LimitSeconds`）、検索画面の制限時間も 200 秒以下にします |

## 暗号化の鍵の扱い（IIS との違い）

接続のパスワードは、データの置き場所の `keys` にある鍵で暗号化して、設定の DB に保存します。

- IIS では、鍵を Windows の DPAPI でさらに守ります。
- App Service では、台が変わると DPAPI の鍵が変わって読めなくなるため、**鍵を暗号化せずに** `%HOME%\data\DataViewer\keys` に置きます（毎日 `backups` にも写します）。発行の資格情報（FTP・Kudu）を持つ人は、この鍵を読めます。鍵と Azure SQL の中身がそろうと、接続のパスワードを取り出せます。
- そのため、次のようにしてください。
  - App Service の「構成」で、**FTP と基本認証による発行を無効**にし、発行はマネージド ID か、発行プロファイルを限られた人だけが持つ形にします。
  - App Service と Azure SQL の「アクセス制御（IAM）」で、共同作成者以上の役割を持つ人を最小にします。
- 設計では鍵を Azure の保管場所（Blob Storage と Key Vault）で守る予定でしたが、段階 7 では作っていません。より強く守る必要があるときは、開発者に相談してください。

## 2. Azure 側の準備（最初の 1 回）

1. **Azure SQL Database** を作ります（設定の保存先）。大きさは最小の **Basic（DTU）** で足ります。General Purpose のサーバーレスを選ぶときは、**自動一時停止を無効**にしてください。止まった DB を起こす間（1 分ほど）は、最初の画面の表示や起動に失敗することがあります（アプリは一時的な接続の失敗を数回やり直しますが、それより長くかかることがあります）。
2. **App Service**（Windows、プランは B1 以上）を作ります。
   - 「構成」の「全般設定」：プラットフォームは 64 ビット、Always On を有効、ARR アフィニティを有効、HTTPS のみ。
   - 「スケールアウト」：インスタンス数 1。
   - 「正常性チェック」：パス `/api/health`。
3. App Service から Azure SQL と、外部 DB（社内の SQL Server・Oracle・PostgreSQL）に届くようにします。社内の DB には VNet 統合と、社内網への経路（VPN、ExpressRoute）が必要です。
4. App Service の**マネージド ID**（システム割り当て）を有効にし、Azure SQL に次の SQL で権限を付けます（`{アプリ名}` は App Service の名前）。DB の構造は起動時にアプリが作るため、`db_ddladmin` も要ります。

   ```sql
   CREATE USER [{アプリ名}] FROM EXTERNAL PROVIDER;
   ALTER ROLE db_datareader ADD MEMBER [{アプリ名}];
   ALTER ROLE db_datawriter ADD MEMBER [{アプリ名}];
   ALTER ROLE db_ddladmin ADD MEMBER [{アプリ名}];
   ```

5. Entra ID にアプリを登録します。手順は [iis.md の「Entra ID でログインする場合」](iis.md#entra-id-でログインする場合) と同じで、リダイレクト URI は `https://{アプリ名}.azurewebsites.net/signin-oidc` です。

## 3. アプリの設定

App Service の「環境変数」に次を入れます。名前の `__` は、設定ファイルの階層（`:`）の代わりです。

| 種類 | 名前 | 値 |
|---|---|---|
| アプリ設定 | `Storage__Provider` | `SqlServer` |
| 接続文字列（種類 SQLAzure） | `AppDatabase` | `Server=tcp:{サーバー}.database.windows.net,1433;Database={DB 名};Authentication=Active Directory Default;Encrypt=True` |
| アプリ設定 | `Authentication__Mode` | `EntraId` |
| アプリ設定 | `Authentication__EntraId__TenantId` | テナント ID |
| アプリ設定 | `Authentication__EntraId__ClientId` | クライアント ID |
| アプリ設定 | `Authentication__UserIdRule__StripUpnSuffix` | `true`（`u1001@example.co.jp` を `U1001` にする場合） |
| アプリ設定 | `Access__BootstrapAdministrators__0` | 最初の管理者のユーザー ID（書かない場合は、最初にサインインした人が「管理者になる」で管理者になれます。発行したらすぐに自分で開いてください） |
| アプリ設定 | `Export__LimitSeconds` | `200`（出力の制限時間。約 230 秒で切られる前に、理由を画面に出して止める） |

接続文字列にパスワードを書かずに済むよう、マネージド ID（`Authentication=Active Directory Default`）を使います。

## 4. 発行する

発行する PC に、.NET 11 SDK、Node.js 22.12 以降、Web Deploy が必要です。パスワードは、App Service の「発行プロファイルのダウンロード」で取れるファイルの `userPWD` です。

App Service の .NET 11 への対応を待たずに動かせるよう、発行設定 `AppService-WebDeploy` は実行環境を同梱します（自己完結。発行するファイルは約 140MB）。対応を確かめたら、発行設定の `SelfContained` を `false` にすると小さくなります。

### Visual Studio から

1. `DataViewer.Server` を右クリックし、「発行」を選びます。
2. `AppService-WebDeploy` を選び、「編集」でサイト名にアプリ名、ユーザー名に `$アプリ名`、パスワードを入力します。
3. 「発行」を押します。

### コマンドから

パスワードがコマンドの履歴に残ります。共用の PC では使わないでください。

```powershell
dotnet publish src/DataViewer.Server -c Release /p:PublishProfile=AppService-WebDeploy /p:AppServiceName=<アプリ名> /p:Password=<パスワード>
```

## 5. 確認する

1. `https://{アプリ名}.azurewebsites.net/api/health` が `{"status":"ok"}` を返します。
2. `https://{アプリ名}.azurewebsites.net/` を開くと、Entra ID のサインインの後に表示されます。
3. 「設定」の「認証」で、動いている方式が「Entra ID」です。

## 6. IIS の環境から移す

1. IIS の環境の「設定」の「移行・バックアップ」で、「利用者が保存した条件と表示設定も含める」をオンにして書き出します。
2. App Service に発行し、最初の管理者でサインインします。
3. 「移行・バックアップ」で書き出したファイルを取り込み、確認の結果を見てから反映します。
4. 「接続」で、各接続のパスワードを入力し直します（書き出しファイルにはパスワードを入れないため）。
5. 「認証」の設定は移りません。手順 3 のアプリ設定で決めます。

移らないもの：設定の履歴、外部 DB への変更の記録、拒否したアクセスの記録。必要なら、IIS の環境のデータの置き場所をフォルダーごと残しておきます。

## うまくいかないとき

| 症状 | 原因と対処 |
|---|---|
| 「App Service では SQLite を使えません」 | `Storage__Provider` が `SqlServer` になっていない |
| 「ConnectionStrings:AppDatabase に接続文字列を指定してください」 | 接続文字列の名前が `AppDatabase` でない |
| 起動時に `Login failed for user '<token-identified principal>'` | マネージド ID に Azure SQL の権限がない。手順 2 の 4 の SQL を実行する |
| 外部 DB に接続できない | VNet 統合と社内網への経路、外部 DB 側のファイアウォールを確かめる |
| 大きな出力や重い検索が、4 分ほどで理由の分からない誤り（500・502）になる | App Service の約 230 秒の上限に当たっている。`Export__LimitSeconds` を `200` にし、検索画面の制限時間を 200 秒以下にする。条件を絞って使ってもらう |
| 再起動のたびに接続のパスワードが読めなくなる | データの置き場所を `%HOME%` の外（`D:\local` など）に指定している。`Storage__DataDirectory` を消す |
