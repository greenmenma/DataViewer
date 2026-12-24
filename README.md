# データビュアー

いろいろな DB を検索・編集・出力できる社内向けの Web アプリです。ASP.NET Core と React で作っています。

段階 7「移行と仕上げ」までできています。本番に置く前に、受け入れ確認（実機での Windows 認証のシングルサインオンなど）を行ってください。管理者が、接続、検索画面（SQL と列）、メニュー、グループ、利用できる人、権限、列と行の制限を画面だけで設定でき、利用者は条件を組み立てて 10 万行を超える表も止まらずに見られます。編集を許可した検索画面では、一覧のセルを書き換え、行を追加・削除して、まとめて保存できます（ほかの人と同じ行を変えたときは、どちらの値を使うかを選べます）。ガントを設定した検索画面では、一覧の右側に、一覧と同じ行をずれずに並べたガントが出て、編集中は線とマイルストーンをマウスかキーボードで動かして日付を変えられます。出力を許可した検索画面では、検索結果の全件を Excel か CSV（UTF-8 か Shift_JIS）で受け取れ、印刷を許可した検索画面では、用紙（A4・A3 の縦横）を選んで印刷専用画面を開き、ブラウザーの印刷画面から印刷や PDF への保存ができます。管理者は、全設定を 1 つのファイルに書き出して別の環境に取り込め（取り込む前に、変わる内容を確かめられます）、認証方式（Windows 認証と Entra ID）を設定画面で切り替えられます。設定の DB（SQLite）と暗号化の鍵は毎日自動でバックアップされます。設定の保存先には SQL Server も選べ、Azure App Service にも発行できます。

発行の手順は、IIS なら [docs/deployment/iis.md](docs/deployment/iis.md)、App Service なら [docs/deployment/app-service.md](docs/deployment/app-service.md) を見てください。本番に置く前に確かめることは [docs/deployment/acceptance.md](docs/deployment/acceptance.md) にまとめています。

## 設計書

- [機能と画面の設計書](docs/dataviewer-overview.html)
- [基本設計](docs/superpowers/specs/2026-12-22-dataviewer-design.md)
- [詳細設計](docs/superpowers/specs/2026-12-22-dataviewer-detailed-design.md)

## 必要なもの

- .NET SDK 11.0.101 以降
- Node.js 22.12 以降
- Google Chrome（通しのテストで使用）

SDK を `~/.dotnet-11` に入れた場合は、先に次を実行します。

```bash
export DOTNET_ROOT="$HOME/.dotnet-11" PATH="$HOME/.dotnet-11:$PATH"
```

## VS 2026 でデバッグする（既存のシステムの設定を登録して確かめる）

Windows PC の Visual Studio 2026 で、F5 を押すだけでサーバーと画面を起動できます。ログインは本番の IIS と同じ Windows 認証で、ご自身の Windows のアカウントを使います。Docker は要りません。

### 準備（最初の 1 回）

- Visual Studio 2026 の「ASP.NET と Web 開発」
- Node.js 22.12 以降（`npm` が使えること）
- Aspire CLI 17（Aspire が使う部品の DCP とダッシュボードが入っています）。PowerShell で次を実行します。

  ```powershell
  irm https://aspire.dev/install.ps1 | iex
  ```

  実行した後は、Visual Studio を開き直してください（入れた場所を Visual Studio に読み込ませるため）。ネットワークの都合でこの方法が使えないときは、`dotnet tool install -g Aspire.Cli --version 17.0.2` でも入ります。
- `DataViewer.slnx` を開き、ソリューション エクスプローラーで `DataViewer.AppHost` を右クリックして「スタートアップ プロジェクトに設定」を選びます。

### 起動する

1. F5 を押します。Aspire のダッシュボードがブラウザーで開きます。初回は画面のパッケージの取得とビルドに 1〜2 分かかります。
2. ダッシュボードの `server` の行にある URL（http://localhost:5080 ）を開きます。サーバーのブレークポイントも効きます。
3. 初めは設定が何もないため、「まだ管理者がいません」と出ます。「管理者になる」を押すと、そのまま設定画面に入れます。

画面（`src/DataViewer.Client`）のコードを直すと、自動でビルドし直されます。ブラウザーを読み込み直すと反映されます。

起動したときに `Property CliPath: The path to the DCP executable used for Aspire orchestration is required.` と出るときは、Aspire CLI が見つからないままビルドされています。Aspire CLI を入れて Visual Studio を開き直し、`DataViewer.AppHost` を右クリックして「リビルド」を選んでから、もう一度 F5 を押してください。

画面のフッタの「表示名」には、「ユーザー情報」の設定で取った氏名を出します。設定がないか、氏名を取れなかったときは、Windows（Active Directory）の表示名を出します（ドメインに参加していない PC では、その PC のアカウントの表示名）。本番の IIS でも同じです。Windows の表示名は表示にだけ使い、グループの条件の `:displayName` には使いません。

デバッグ中にブラウザーが要求を途中で打ち切っても（画面の移動、一覧のスクロールなど）、サーバーは例外を出さずに終えます。それでも VS が `TaskCanceledException` で止まるときは、例外の設定で「Common Language Runtime Exceptions」の `System.Threading.Tasks.TaskCanceledException` と `System.OperationCanceledException` のチェックを外してください。VS が止まっている間は、Aspire のリソース画面も応答しなくなります。

起動に失敗し、ダッシュボードが開かないときは、Aspire CLI を入れてからもう一度 F5 を押します（PowerShell で `irm https://aspire.dev/install.ps1 | iex`）。

### まっさらな状態に戻す

設定画面の「移行・バックアップ」の下にある「すべての設定を消す（開発環境だけ）」を押します。設定、アイコン、利用者が保存した条件、履歴と記録が消え、管理者もいなくなります。暗号化の鍵は残ります。本番ではこのボタンは出ません。

### 確かめた設定を本番へ写す

次のどちらかで写します。どちらの方法でも、接続のパスワードは写りません。写した後に、本番の「設定」の「接続」で、各接続のパスワードを入力し直してください（Windows では、パスワードを暗号化する鍵がその PC でだけ使えるため）。

- **設定の DB を写す**：VS のデバッグを止めてから、`src/DataViewer.Server/App_Data` の `dataviewer.db`（`dataviewer.db-wal` と `dataviewer.db-shm` が残っていれば、それも）を、本番のアプリケーションプールを止めて本番のデータの置き場所（IIS なら `C:\ProgramData\DataViewer\{フォルダー名}`）へ写します。履歴や利用者が保存した条件も移ります。**`keys` フォルダーは写さないでください**（本番の鍵を上書きすると、本番の鍵で暗号化したものも読めなくなります）。
- **書き出したファイルを取り込む**：デバッグの「移行・バックアップ」で書き出し、本番で取り込みます。

管理者や「本人を指定した設定」は、ユーザー ID で一致させます。

- ユーザー ID の変換規則（ドメインを除く、大文字にするなど）は、本番と同じにしてください。デバッグでは「設定」の「認証」で変換規則を保存し、VS のデバッグを止めて起動し直すと効きます。設定の DB を写すと、この規則も本番へ移ります（本番の `appsettings.local.json` に `Authentication:UserIdRule` を書いている場合は、そちらが優先されます）。
- デバッグで管理者になったときのユーザー ID（画面のフッタに出ます）が、本番でログインしたときと同じになることを確かめてください。ドメインに参加していない PC では、ドメインのユーザー ID にならないため、本番で管理者として扱われません。

## 開発中の起動

画面を直しながら確かめるときは、サーバーと画面を別々のターミナルで起動します（仮のユーザー `DEV001` でログインした状態になります）。

```bash
dotnet run --project src/DataViewer.Server
```

```bash
npm install --prefix src/DataViewer.Client && npm run dev --prefix src/DataViewer.Client
```

http://localhost:5173 を開きます。開発中は、仮のユーザー `DEV001` でログインした状態になります。DB などのデータは、Windows では `C:\ProgramData\DataViewer\DataViewer.Server`、それ以外では `src/DataViewer.Server/App_Data` に作られます（上の VS 2026 でのデバッグは、Windows でも `src/DataViewer.Server/App_Data` を使います）。

別の人の見え方を確かめるときは、ブラウザーの開発者ツールで次を実行し、画面を読み込み直します。開発環境だけの機能です。

```js
document.cookie = 'DataViewer.DevelopmentUser=U2001; path=/'
```

## テスト

```bash
dotnet test
```

SQL Server、Oracle、PostgreSQL の実物を使うテストは、`DOCKER_HOST` を指定したときだけ動きます。指定しなければスキップします。初回はコンテナーのイメージを数 GB 取得し、SQL Server と Oracle の利用条件に同意したことになります。

```bash
DOCKER_HOST=unix:///var/run/docker.sock TESTCONTAINERS_RYUK_DISABLED=true dotnet test
```

数が多いため、DB の種類ごとに分けて実行することもできます（`Oracle` は 23ai、`Oracle11` は 11g、ほかに `SqlServer`、`PostgreSql`）。

```bash
dotnet test tests/DataViewer.Database.Tests -- --filter-class "*.PostgreSql*"
```

### Oracle 11g でのテスト

接続先で最も多い 11g R2 は、自動では起動しません。Apple シリコンの Mac では、x86 を再現する環境（colima の `--arch x86_64` など）で `gvenzl/oracle-xe:11-slim-faststart` を起動し、`ORACLE11G` に「ホスト:ポート/サービス名」を指定します。ユーザー `app` とパスワード `Test-Passw0rd-7` を使います。

```bash
docker run -d --name ora11 -p 15211:1521 -e ORACLE_PASSWORD=Test-Passw0rd-7 -e APP_USER=app -e APP_USER_PASSWORD=Test-Passw0rd-7 gvenzl/oracle-xe:11-slim-faststart
ORACLE11G=localhost:15211/XE dotnet test tests/DataViewer.Database.Tests
```

取り消しと時間切れで DB 側の問い合わせも止まったかを確かめるため、`app` にセッションの一覧を読む権限を付けます（付けなければ、その確認だけを省きます）。23ai のコンテナーには、テストが自動で付けます。

```bash
printf 'GRANT SELECT ON V_$SESSION TO app;\nGRANT SELECT ON V_$SQL TO app;\n' | docker exec -i ora11 bash -lc 'sqlplus -s / as sysdba'
```

Oracle のドライバー（Oracle.ManagedDataAccess.Core 23 系）は、Oracle 社の公式な対応が 19c 以降です。11g R2 の実物で全テストが通ることは確かめていますが、運用で問題が出たら、11g R2 に公式対応する 2.19 系に替えてください。

### 画面のテスト

```bash
npm test --prefix src/DataViewer.Client -- --run
```

### 通しのテスト

```bash
npm install --prefix tests/DataViewer.E2E && npm test --prefix tests/DataViewer.E2E
```

検索画面、編集、ガント、出力と印刷の通しのテストは、`DOCKER_HOST` を指定したときだけ動き、PostgreSQL のコンテナーに架空の受注 10 万行と、編集用の表と工程の表（更新用のアカウント付き）を作って使います。指定しなければスキップします。出力のテストでは、10 万行 × 6 列の Excel と CSV の出力時間と、出力中のサーバーのメモリ（RSS）の増え方も測り、増加が 200MB 未満であることを確かめます（記録は[段階 6 のプラン](docs/superpowers/plans/2026-12-23-stage6-output.md)の「計測の記録」）。

```bash
DOCKER_HOST=unix:///var/run/docker.sock npm test --prefix tests/DataViewer.E2E
```

一覧グリッドの性能測定は、ほかのテストと分けて実行します。結果の基準は[段階 3 のプラン](docs/superpowers/plans/2026-12-22-stage3-search-and-grid.md)の「計測の記録」にあります。段階 4 から、30 万行で編集中（1,000 行を変更済み）の測定も、段階 5 から、それにガントを出した測定も行います。

```bash
npm run performance --prefix tests/DataViewer.E2E
```

## 発行

[IIS への発行手順](docs/deployment/iis.md)を見てください。発行は Windows の PC から行います。
