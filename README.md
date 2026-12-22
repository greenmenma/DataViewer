# データビュアー

いろいろな DB を検索・編集・出力できる社内向けの Web アプリです。ASP.NET Core と React で作っています。

今は段階 2「設定とメニュー、権限」までできています。管理者が、接続、メニュー、グループ、利用できる人、権限を画面だけで設定できます。データの検索は段階 3 で作ります。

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

```bash
npm test --prefix src/DataViewer.Client -- --run
```

```bash
npm install --prefix tests/DataViewer.E2E && npm test --prefix tests/DataViewer.E2E
```

## 発行

[IIS への発行手順](docs/deployment/iis.md)を見てください。発行は Windows の PC から行います。
