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

発行を受け付けるため、IIS マネージャーでサーバー名を選び、「管理サービス」を開いて次を設定します。

1. サービスを停止し、「リモート接続を有効にする」を選びます。
2. 「SSL 証明書」で、社内の PC が信頼している証明書を選びます。最初に入っている証明書は信頼されないため、発行時に証明書エラーになります。
3. 「適用」を押してサービスを開始します。Windows の「サービス」で、`Web Management Service` のスタートアップの種類も「自動」にします。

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

ここで指定した人は、画面の「利用許可」や権限の設定にかかわらず、いつでも設定画面に入れます。設定を誤って誰も入れなくなったときや、ユーザー情報の DB が止まったときの入り口になるので、1 人以上を残してください。ほかの人の利用は、画面の「設定」の「利用許可」で許可します。

## 3. 発行する

発行する PC に、.NET 11 SDK、Node.js 22.12 以降、[Web Deploy](https://www.iis.net/downloads/microsoft/web-deploy) が必要です。画面のビルドも自動で行われます。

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

**元に戻すときは**、アプリケーションプールを止め、**今の 2 つのフォルダーの中身を別の場所へ移して空にして**から、コピーした 2 つを**両方とも**戻して起動します。上書きだけだと、新しい DB の書きかけのファイル（`dataviewer.db-wal`）が残り、DB が壊れるおそれがあります。プログラムだけを戻すと、新しい構造の DB を読めないことがあります。

### 段階 1 から段階 2 に更新する場合

手順は同じです。段階 1 の設定と履歴は、最初の起動で新しい形に自動で移ります。更新した後は、設定ファイルで指定した管理者だけが利用できる状態なので、「設定」から接続、グループ、利用許可、メニュー、権限の順に登録します。

### 段階 2 から段階 3 に更新する場合

手順は同じです。DB には、保存した検索条件と表示設定の表が自動で加わります。段階 2 の設定はそのまま使えます。

- 段階 2 で保存した、グループやユーザー情報の SQL が、段階 3 で厳しくした検査に通らないことがあります（例：`;` で区切った 2 つ目の文がある）。設定はそのまま読めますが、使うときに失敗し、理由が「権限の確認」に出ます。その SQL を直して保存し直してください。
- 「設定」の「システム」に「地域」が加わりました。既定は `Asia/Tokyo` です。`:today` と、検索条件の「今日」「今週」などは、この地域の日付で計算します。
- 検索画面を作ったら、「メニュー」でリンク先に「検索画面」を選び、「権限の割り当て」で検索画面ごとに閲覧を許可します。

### 段階 3 から段階 4 に更新する場合

手順は同じです。DB には、外部 DB への変更の記録の表が自動で加わります。段階 3 の設定はそのまま使え、どの検索画面も、編集を許可するまでは今までどおり参照だけです。

- 編集に使う**更新用のアカウント**を、接続先の DB に作ります（下の「更新用のアカウントを作る」）。「設定」の「接続」で「更新には別のアカウントを使う」を選び、そのアカウントを入力します。選ばなければ参照用のアカウントで更新するため、参照用に読む権限しかなければ保存に失敗します。
- 編集させたい検索画面の「編集」タブで「一覧での編集を許可する」を選び、「判定する」で更新できることを確かめてから保存します。保存のたびに、実物の DB を調べて更新方法を決め直します。
- 「権限の割り当て」で、その検索画面の「編集」「行の追加」「行の削除」を許可します。
- 段階 3 で「列と行の制限」に設定した「編集させない列」が、この段階から効きます。
- 「設定」の「履歴と記録」の「データの変更」で、だれが、いつ、どの行を変えたかを確かめられます。

### 段階 4 から段階 5 に更新する場合

手順は同じです。DB の表は変わりません。段階 4 の設定はそのまま使え、どの検索画面も、ガントを設定するまでは今までどおり一覧だけです。

- ガントは、検索画面の「一覧とガント」タブ（段階 4 までの「一覧」タブ）で設定します。「ガントを右側に表示する」を選び、線（開始と終了の列）かマイルストーン（日付の列）を 1 つ以上加えて保存します。使えるのは日付か日時の列だけです。
- 線やマイルストーンの日付を利用者が動かせるのは、編集を許可した検索画面で、その日付の列を編集できる人だけです。新しい権限はありません。
- 利用者がその列を見られないとき（「列と行の制限」の「見せない列」）、その列を使う線とマイルストーンは、その人には出ません。
- 今日の線は、「設定」の地域で計算した日付で引きます。

## 接続先の DB に、参照専用のアカウントを作る

検索画面は、管理者が書いた SQL を、接続の「参照用」のアカウントで実行します。アプリでも更新の文を受け付けないよう検査していますが、DB の関数の中で行う更新までは防げません。**参照用には、必要な表を読む権限だけを持つアカウントを使ってください。** 更新には、別に作る「更新用」のアカウントを使います（下の「更新用のアカウントを作る」）。

SQL Server：

```sql
CREATE LOGIN dataviewer_read WITH PASSWORD = '（強いパスワード）';
USE 販売管理;
CREATE USER dataviewer_read FOR LOGIN dataviewer_read;
ALTER ROLE db_datareader ADD MEMBER dataviewer_read;  -- 一部の表だけにするなら GRANT SELECT ON dbo.表名 TO dataviewer_read;
```

Oracle（11g R2 以降）：

```sql
CREATE USER dataviewer_read IDENTIFIED BY "（強いパスワード）";
GRANT CREATE SESSION TO dataviewer_read;
GRANT SELECT ON 所有者.表名 TO dataviewer_read;  -- 表ごとに付ける
```

Oracle では、SQL の表名に所有者を付けて `所有者.表名` と書くか、検索画面の「表かビューを選ぶ」で所有者を指定します。

PostgreSQL：

```sql
CREATE ROLE dataviewer_read LOGIN PASSWORD '（強いパスワード）';
GRANT CONNECT ON DATABASE sales TO dataviewer_read;
GRANT USAGE ON SCHEMA public TO dataviewer_read;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO dataviewer_read;
```

アプリのサーバーから接続先の DB のポート（SQL Server 1433、Oracle 1521、PostgreSQL 5432 など）に接続できるようにしておきます。

## 更新用のアカウントを作る

一覧での編集の保存は、接続の「更新用」のアカウントで行います。**編集を許可する表に、読む・追加・変更・削除の権限を付けてください。** 追加や削除を許可しない画面なら、その権限は付けなくてかまいません。

保存の後に、変えた行を**検索の定義の SQL で**読み直します（行の制限がある人は、保存の前にも確かめます）。そのため更新用のアカウントには、検索の定義が読む**すべての表・ビュー・関数**を読む権限も必要です（結合しているほかの表も含みます）。足りないと、保存がいつも失敗します。

SQL Server：

```sql
CREATE LOGIN dataviewer_write WITH PASSWORD = '（強いパスワード）';
USE 販売管理;
CREATE USER dataviewer_write FOR LOGIN dataviewer_write;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.表名 TO dataviewer_write;  -- 表ごとに付ける
```

Oracle（11g R2 以降）：

```sql
CREATE USER dataviewer_write IDENTIFIED BY "（強いパスワード）";
GRANT CREATE SESSION TO dataviewer_write;
GRANT SELECT, INSERT, UPDATE, DELETE ON 所有者.表名 TO dataviewer_write;  -- 表ごとに付ける
```

Oracle では、更新先の表に所有者を付けずに書くと、更新用のアカウントの既定の場所を探します。検索画面の SQL か「編集」タブの更新先の表に、`所有者.表名` の形で所有者を付けてください。検索の定義が参照用のアカウントのシノニムに頼っている場合は、更新用のアカウントにも同じシノニムを作ります。

PostgreSQL：

```sql
CREATE ROLE dataviewer_write LOGIN PASSWORD '（強いパスワード）';
GRANT CONNECT ON DATABASE sales TO dataviewer_write;
GRANT USAGE ON SCHEMA public TO dataviewer_write;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.表名 TO dataviewer_write;  -- 表ごとに付ける
```

PostgreSQL で、`serial` の列がある表に行を追加させる場合は、その列の順序にも `GRANT USAGE ON SEQUENCE 順序名 TO dataviewer_write;` が必要です（`GENERATED … AS IDENTITY` の列なら不要です）。

競合の確認に「版の列」（SQL Server の `rowversion`、トリガーで更新する更新日時など）を使う場合は、その列を DB が自動で変えるようにしておきます。アプリはこの列に値を書きません。版の列がない画面では、変更と削除のときに、読み込んだときの値と比べて、ほかの人の変更に気付けるようにしています。

### 暗号化の鍵

外部 DB のパスワードは、データの置き場所の `keys` フォルダーにある鍵で暗号化しています。鍵はそのサーバーでだけ使えます。鍵を失うか、データを別のサーバーに移すと（フォルダーごとでも）、パスワードを読めなくなります。その場合は、「設定」の「接続」で各接続のパスワードを入力し直してください。同じサーバーに戻すためのバックアップは、必ずデータの置き場所のフォルダーごと取ります。

## Entra ID でログインする場合

1. Entra ID にアプリを登録します。
   - プラットフォームは「Web」を選びます。
   - リダイレクト URI に `https://{サーバー名}/{フォルダー名}/signin-oidc` を指定します。HTTPS が必要です。
   - フォルダー名の大文字と小文字は、IIS のアプリケーションの名前と同じにします。利用者が違う表記で開いても、アプリがこの表記に直します。
   - 「認証」の「暗黙的な許可およびハイブリッド フロー」で、「ID トークン」を有効にします。有効にしないと、ログイン時に `AADSTS700054` のエラーになります。クライアント シークレットは不要です。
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
| 急に見えなくなったメニューがある | 「設定」の「権限の確認」で、その人のユーザー ID を入れて理由を見る。「拒否」に使うグループを DB の障害で判定できないときも、見えなくなる |
| 異動した人の権限が変わらない | 所属の判定結果は数分間使い回す。「権限の確認」の「すぐに反映」を押す |
| 500.19 エラー | Hosting Bundle がないか、IIS より先に入れた。入れ直して `iisreset` を実行する |
| 500.30 エラー | 起動に失敗している。イベントビューアーの「Windows ログ > Application」に理由が出る |
| 「データの置き場所に書き込めません」 | 権限が足りない。`Setup-DataViewerSite.ps1` をもう一度実行する |
| 「このシステムを利用できません」 | 管理者の指定がないか、ユーザー ID が違う。`logs` フォルダーのログに、判定したユーザー ID が出る |
| 何度もパスワードを聞かれる | サーバーの URL が、ブラウザーの「ローカル イントラネット」に入っていない |
| 設定の重複エラー | 親サイト（`Default Web Site`）の `web.config` が引き継がれている。親の設定を `<location path="." inheritInChildApplications="false">` で囲む |
| 発行で証明書エラーになる | 管理サービスの証明書が信頼されていない。手順 1 の証明書の設定を見直す。証明書の確認を切って発行しない |
| 発行でサーバーに接続できない | 管理サービスが止まっているか、リモート接続が無効か、ポート 8172 が閉じている |
| 「DB の更新が終わりません」 | 前回の更新が途中で止まった。アプリケーションプールを止めて DB をバックアップし、SQLite のツールで `DELETE FROM "__EFMigrationsLock";` を実行する |
| 保存だけが 405 エラーになる | IIS の WebDAV が保存の要求を横取りしている。サーバーで使っていなければ、役割サービス「WebDAV 発行」を外す |
| 500.35 エラー | 1 つのプールで 2 つのアプリケーションが動いている。フォルダー名ごとに別のプールにする |
| 発行でファイルが使用中と出る | アプリケーションプールを止めてから発行し直す |
