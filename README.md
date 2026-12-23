# データビュアー

いろいろな DB を検索・編集・出力できる社内向けの Web アプリです。ASP.NET Core と React で作っています。

今は段階 5「ガント」までできています。管理者が、接続、検索画面（SQL と列）、メニュー、グループ、利用できる人、権限、列と行の制限を画面だけで設定でき、利用者は条件を組み立てて 10 万行を超える表も止まらずに見られます。編集を許可した検索画面では、一覧のセルを書き換え、行を追加・削除して、まとめて保存できます（ほかの人と同じ行を変えたときは、どちらの値を使うかを選べます）。ガントを設定した検索画面では、一覧の右側に、一覧と同じ行をずれずに並べたガントが出て、編集中は線とマイルストーンをマウスかキーボードで動かして日付を変えられます。印刷と出力は段階 6 で作ります。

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

## 開発中の起動

サーバーと画面を、別々のターミナルで起動します。

```bash
dotnet run --project src/DataViewer.Server
```

```bash
npm install --prefix src/DataViewer.Client && npm run dev --prefix src/DataViewer.Client
```

http://localhost:5173 を開きます。開発中は、仮のユーザー `DEV001` でログインした状態になります。DB などのデータは `src/DataViewer.Server/App_Data` に作られます。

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

検索画面と編集の通しのテストは、`DOCKER_HOST` を指定したときだけ動き、PostgreSQL のコンテナーに架空の受注 10 万行と、編集用の表と工程の表（更新用のアカウント付き）を作って使います。指定しなければスキップします。

```bash
DOCKER_HOST=unix:///var/run/docker.sock npm test --prefix tests/DataViewer.E2E
```

一覧グリッドの性能測定は、ほかのテストと分けて実行します。結果の基準は[段階 3 のプラン](docs/superpowers/plans/2026-12-22-stage3-search-and-grid.md)の「計測の記録」にあります。段階 4 から、30 万行で編集中（1,000 行を変更済み）の測定も、段階 5 から、それにガントを出した測定も行います。

```bash
npm run performance --prefix tests/DataViewer.E2E
```

## 発行

[IIS への発行手順](docs/deployment/iis.md)を見てください。発行は Windows の PC から行います。
