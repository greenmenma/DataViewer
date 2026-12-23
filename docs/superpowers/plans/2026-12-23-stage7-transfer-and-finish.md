# 段階 7「移行と仕上げ」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** 全設定を 1 つのファイルに書き出して別の環境に取り込め、認証方式を設定画面で切り替えられ、SQLite は毎日自動でバックアップされる。設定の保存先に SQL Server も選べ、App Service へ発行する準備が整う。最後に全体を 3 回レビューして、本番に置ける状態にする。

**構成:** 書き出しの形式は、`ConfigDocument` をそのまま並べた版番号付きの JSON（設定パッケージ）にする。取り込みは「ファイル → 設定パッケージ」の変換部品（JSON と、差し込み口だけの旧 XML）と、「設定パッケージ → 今の設定との差分」の計画部品に分け、確認（プレビュー）と反映を同じ計画部品で行う。反映は既存の `IConfigStore.ApplyAsync` で 1 回にまとめて保存するので、検査・履歴・版番号は今の仕組みのまま効く。SQL Server の保存先は、今の `AppDbContext` を受け継いだ SQL Server 用のクラスに、専用のマイグレーションを持たせて作る。

**技術:** 段階 6 の構成のまま。本体に加えるのは `Microsoft.EntityFrameworkCore.SqlServer`（11.0.1、ほかの EF Core と同じ版）だけ。SQLite のバックアップは `Microsoft.Data.Sqlite` の `SqliteConnection.BackupDatabase` を使う。

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md) 8、9.1、10、11、12、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md) 1（A10、A11）、2、4.2、10、12、13、[画面サンプル](../../dataviewer-overview.html)（「認証」「移行・バックアップ」）、[段階 6 のプラン](2026-12-23-stage6-output.md)

## 全体の決まり

段階 1〜6 の「全体の決まり」をすべて引き継ぐ。加えて次を守る。

- 書き出しファイルと履歴には、パスワードを含めない（`ConfigSecrets.Remove`）。取り込んだ接続のパスワードは、同じ ID で同じ接続先（`ConnectionConfig.HasSameTarget`）のときだけ今の値を残し、それ以外は空にして「パスワードを入力し直してください」と知らせる。
- 取り込みは必ず「ファイル選択 → 変換 → 結果の確認（移行できる、手直しが必要、移行できない）→ 反映」の順にする。確認の画面を経ずに反映しない。
- 取り込みの反映は 1 回の `ApplyAsync` で行い、1 件でも検査に通らなければ何も変えない。変更前の版は履歴に残る。
- 認証方式の変更は、アプリの再起動後に反映する。サーバーの設定ファイル（`Authentication:*`）の値は、画面で保存した値より優先する（今の `AuthenticationStartup.Resolve` のまま）。画面からは開発用ログイン（`Development`）を選べない。
- 秘密の値（Entra ID のクライアントシークレット、SQL Server の接続文字列）は画面からは保存せず、サーバーの設定（`appsettings.local.json`、環境変数、App Service のアプリ設定）にだけ置く。画面には「設定済みか」だけを出す。
- SQLite のバックアップは毎日 1 回、既定で 14 世代残す。暗号化の鍵（`keys`）も一緒に写す。
- App Service では SQLite を使わない（今のまま起動時に断る）。アプリは 1 台で動かす（出力・印刷の預かりと、グループの判定結果がメモリにあるため）。
- 新しい設定項目は既定値を持たせ、段階 6 までに保存した設定とデータの置き場所はそのまま使える。

## この段階の範囲

| 作らないもの | 理由 |
|---|---|
| 旧 XML の変換処理 | XML の実物がまだない（基本設計 10）。差し込み口と、選ぶと「まだ取り込めません」と出る画面までを作る |
| SQLite から SQL Server への DB の丸ごとの写し | 設定と利用者の保存した条件・表示設定は、書き出しと取り込みで移す。履歴、変更の記録、拒否の記録は移さない（手順書に書く） |
| バックアップからの復元を画面で行う | 復元はアプリを止めて行う必要がある。手順書に書く |
| 画面から Entra ID のクライアントシークレットを保存する | 上の「秘密の値」の決まり |
| 複数台での実行（スケールアウト） | 全体の決まりのとおり 1 台 |

## 設計から変える点

1. **書き出しに「認証」の設定を含めない。** 認証方式とテナントは環境ごとに違い、取り込んだ先で再起動したときに全員が入れなくなるおそれがある。最初の管理者（サーバーの設定ファイル）と同じく、環境ごとに設定する。
2. **書き出しに、利用者が保存した条件と表示設定（`UserView`）を選んで含められるようにする（既定は含める）。** App Service へ移ったときに、利用者の保存した条件が消えないようにするため。含めたファイルを取り込むと、利用者の保存した条件と表示設定は、ファイルの内容に置き換わる。含めないファイルなら、今のものを変えない。
3. **取り込みは「置き換え」だけにする。** 取り込み後の設定はファイルの内容と同じになり、ファイルにない設定は削除する（確認の画面で削除の件数を示す）。一部だけを足す「追加」は、ID が重なったときの扱いが分かりにくいため作らない。アイコンは ID ごとに足すか置き換え、ファイルにないアイコンは消さない（メニューから使われていなければ害がない）。
4. **確認と反映の間に設定が変わったら、反映を断る。** 確認の応答に今の設定の番号（`ConfigSnapshot.Revision`）を入れ、反映の要求で同じ番号を送らせる。違えば 409 `settings_changed`。確認の結果を保存しておかず、反映でもファイルをもう一度送らせる（設定ファイルは小さい）。
5. **Entra ID の「設定を確認」は、テナントの公開情報（`https://login.microsoftonline.com/{tenantId}/v2.0/.well-known/openid-configuration`）が取れるかで確かめる。** クライアント ID とシークレットの正しさは、実際にサインインするまで分からない。そのことを画面に書く。
6. **ID の変換の確認は、サーバーの `UserIdNormalizer` で行う。** 画面に同じ処理を書くと、食い違うおそれがあるため。
7. **SQL Server の保存先の接続文字列は `ConnectionStrings:AppDatabase` に置く。** App Service の「接続文字列」や、マネージド ID（`Authentication=Active Directory Default`）をそのまま使える。
8. **App Service では、データの置き場所の既定を `%HOME%\data\DataViewer` にし、鍵を DPAPI で守らない。** DPAPI の鍵は App Service の台ごとに違い、台が変わると読めなくなる。`%HOME%` は App Service が守る永続の領域。基本設計 11.3 の「鍵を Azure の保管場所（Blob Storage と Key Vault）で守る」は作らず、鍵は暗号化しないまま置く（発行の資格情報を持つ人は読める）。その危険と、FTP・基本認証の発行を止める対策を app-service.md に書く。
9. **App Service へは、実行環境を同梱して発行する（自己完結、`win-x64`）。** 詳細設計 13 の未決定のこと（App Service の .NET 11 の対応）を、どちらでも動く側に決める。代わりに発行のファイルは大きくなる（約 100MB）。対応が確かめられたら、発行設定の `SelfContained` を `false` にするだけで切り替えられる。
10. **SQL Server の保存先では、DB のバックアップをアプリで取らない。** SQL Server のバックアップ（DB の管理者の仕事）に任せ、アプリは鍵だけを毎日写す。

## 重点的に確認すること

1. **パスワードの扱い**：書き出しファイルにパスワードが入らない。別の接続先を指す同じ ID の接続を取り込んでも、今のパスワードが付いたままにならない（タスク 4、5）。
2. **取り込みの壊れたファイル**：JSON でない、形式の名前が違う、新しい版、型が分からない設定、同じ ID が 2 回、大きすぎる（20MB 超）。どれも 400 で理由を出し、何も変えない（タスク 4、5）。
3. **取り込み後に入れなくなる**：利用許可や権限の設定を置き換えても、最初の管理者は設定画面に入れる。認証の設定は変わらない（タスク 5、8）。
4. **SQL Server での同時の保存**：2 つの保存が同時に来ても、版番号の確認が効いて片方だけ成功する。利用者の条件の名前の重複が 409 になる（タスク 1）。
5. **バックアップの世代**：同じ日に何度起動しても 1 つ、15 日目に一番古いものが消える、書き込み中でも壊れない写しになる（タスク 3）。

## ファイル構成

```
src/DataViewer.Infrastructure/Storage/
  AppDbContext.cs（変更）                   受け継げるよう、DbContextOptions を受けるコンストラクターを加える
  SqlServerAppDbContext.cs（新規）          SQL Server 用。マイグレーションの置き場所を分ける
  Migrations/SqlServer/（新規）             SQL Server 用のマイグレーション（今の構造を 1 つで作る）
  AppDatabase.cs（変更）                    保存先の種類ごとの Open と Migrate
  EfConfigStore.cs（変更）                  SQL Server でも保存の間はほかの保存を待たせる
  UserViewStore.cs（変更）                  名前の重複を、DB の種類によらず判定する
  DataDirectoryResolver.cs（変更）          SqlServer と App Service の置き場所
  StorageOptions.cs（変更）                 Backup の設定
  SqliteBackup.cs（新規）                   バックアップの作成と世代の整理
src/DataViewer.Core/Transfer/（新規）
  SettingsPackage.cs                         書き出しの形式（版番号 1）
  SettingsPackageJson.cs                     読み書きと、形式の検査
  ISettingsImporter.cs                       変換部品の差し込み口と、結果の注記
  JsonSettingsImporter.cs、LegacyXmlSettingsImporter.cs
  ImportPlanner.cs                           今の設定との差分、パスワードの引き継ぎ、検査
src/DataViewer.Server/
  Hosting/StorageStartup.cs（変更）         保存先の種類、App Service、バックアップの登録
  Hosting/BackupScheduler.cs（新規）        毎日のバックアップ
  Api/Admin/TransferApi.cs（新規）          /transfer/export、/transfer/import/preview、/transfer/import/apply、/transfer/backups
  Api/Admin/AuthenticationSettingsApi.cs（新規）
  Properties/PublishProfiles/AppService-WebDeploy.pubxml（新規）
src/DataViewer.Client/src/features/admin/
  authentication/AuthenticationPage.tsx（新規）
  transfer/TransferPage.tsx、transfer/ImportResult.tsx（新規）
  AdminLayout.tsx（変更）                   「認証」「移行・バックアップ」を加える
docs/deployment/
  app-service.md（新規）、iis.md（変更）、acceptance.md（新規、受け入れ確認の表）
```

---

### Task 1: 設定の保存先に SQL Server を選べるようにする

**Files:**
- Modify: `Directory.Packages.props`、`src/DataViewer.Infrastructure/DataViewer.Infrastructure.csproj`（`Microsoft.EntityFrameworkCore.SqlServer` 11.0.1）
- Modify: `src/DataViewer.Infrastructure/Storage/AppDbContext.cs`、`AppDatabase.cs`、`EfConfigStore.cs`、`UserViewStore.cs`、`StorageOptions.cs`
- Create: `src/DataViewer.Infrastructure/Storage/SqlServerAppDbContext.cs`、`Migrations/SqlServer/*`
- Test: `tests/DataViewer.Database.Tests/SqlServerAppStorageTests.cs`、`tests/DataViewer.Integration.Tests/ConfigStoreTests.cs`（SQLite で今のテストが通り続けること）

**Interfaces:**
- Produces:
  - `StorageOptions.ConnectionString`（`ConnectionStrings:AppDatabase` から `StorageStartup` が入れる。SQLite では使わない）
  - `AppDatabase.Open(StorageTarget target) -> AppDbContext`、`AppDatabase.Migrate(StorageTarget target, TimeSpan? lockTimeout = null)`
  - `public sealed record StorageTarget(StorageProvider Provider, string DataDirectory, string? ConnectionString)`。今の `Open(string dataDirectory)` と `Migrate(string dataDirectory, ...)` は `StorageTarget(Sqlite, dir, null)` の短縮として残す（既存のテストと呼び出しを変えないため）
  - `SqlServerAppDbContext : AppDbContext`

- [ ] **Step 1: 失敗するテストを書く**（`SqlServerAppStorageTests`。`DatabaseFixture` と同じ SQL Server のコンテナーに、テストごとに新しい DB `dv_app_{guid}` を作る。SQL Server が使えないときは、ほかの DB のテストと同じくスキップ）
  - `新しいDBに最新の構造を作れる`：`Migrate` の後、`GetPendingMigrations()` が空。もう一度 `Migrate` しても例外にならない。
  - `設定を保存して読める`：`EfConfigStore` で `SaveConfig(Menu, "m1", …, 0)` → 写しの `Find<MenuConfig>` の版が 1、`ConfigHistory` に 1 行。
  - `同時の保存は片方だけ成功する`：同じ `ExpectedVersion = 0` の保存を 2 つ同時に `Task.WhenAll` → 1 つが成功し、もう 1 つが `SettingsConflictException`。
  - `利用者の条件の名前が重なると作らない`：`UserViewStore.CreateAsync` を同じ名前で 2 回 → 2 回目は `null`。
  - `削除した後に同じIDで作り直すと版番号が続く`（`ConfigStoreTests` の同名のテストと同じ確かめ方）。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet build tests/DataViewer.Database.Tests && dotnet tests/DataViewer.Database.Tests/bin/Debug/net11.0/DataViewer.Database.Tests.dll -class "*SqlServerAppStorageTests" </dev/null`
  Expected: `SqlServerAppDbContext` がないため組み立てに失敗する

- [ ] **Step 3: 実装する**
  - `AppDbContext` に `protected AppDbContext(DbContextOptions options)` を加え、`SqlServerAppDbContext(DbContextOptions<SqlServerAppDbContext>)` から呼ぶ。`OnModelCreating` は共通。
  - マイグレーションは `dotnet ef migrations add SqlServerInitial --context SqlServerAppDbContext --output-dir Storage/Migrations/SqlServer` で 1 つ作る（設計時用のファクトリーも SQL Server 用に 1 つ加える。接続文字列はダミーでよい）。SQLite の既存のマイグレーションは動かさない。
  - `AppDatabase.Migrate`：SQLite のときだけ `PRAGMA journal_mode=WAL` を実行する。
  - `EfConfigStore.ApplyAsync`：トランザクションの始めに `ConfigRevision` の行を更新して（`ExecuteUpdateAsync(x => x.SetProperty(r => r.Value, r => r.Value))`）書き込みのロックを取る。SQLite では今と同じ動き、SQL Server では同時の保存がここで待つ。
  - `UserViewStore.IsDuplicate`：`DbUpdateException` の内側が `SqliteException { SqliteExtendedErrorCode: UniqueViolation }` か `SqlException { Number: 2601 or 2627 }` なら重複とする。

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンドと `dotnet tests/DataViewer.Integration.Tests/bin/Debug/net11.0/DataViewer.Integration.Tests.dll </dev/null`
  Expected: 新しい 5 件と、Integration の全件（267 件）が成功

- [ ] **Step 5: コミット**
  `git commit -m "feat: 設定の保存先に SQL Server を選べるようにする"`

### Task 2: 起動処理と App Service への発行

**Files:**
- Modify: `src/DataViewer.Infrastructure/Storage/DataDirectoryResolver.cs`、`src/DataViewer.Server/Hosting/StorageStartup.cs`、`src/DataViewer.Server/Program.cs`（`ReadStored` に `StorageTarget` を渡す）
- Create: `src/DataViewer.Server/Properties/PublishProfiles/AppService-WebDeploy.pubxml`、`docs/deployment/app-service.md`
- Test: `tests/DataViewer.Core.Tests/DataDirectoryResolverTests.cs`（既存に追加）、`tests/DataViewer.Database.Tests/SqlServerAppStorageTests.cs`（起動の確認を追加）、`tests/DataViewer.Integration.Tests/StorageStartupTests.cs`

**Interfaces:**
- Consumes: Task 1 の `StorageTarget`、`AppDatabase.Migrate(StorageTarget, …)`
- Produces: `StorageStartup.Prepare(builder) -> StorageTarget`（今は `string` を返している。呼び出し側は `.DataDirectory` を使う）

- [ ] **Step 1: 失敗するテストを書く**
  - `DataDirectoryResolverTests`：
    - `SqlServerなら未対応と言わない`：`Provider = SqlServer` で例外にならず、今と同じ置き場所を返す。
    - `AppServiceでSqliteなら断る`：今のテストのまま残す。
    - `AppServiceでSqlServerならHOMEの下に置く`：`isAppService: true`、`home: @"C:\home"` → `@"C:\home\data\DataViewer"`。`Resolve` に引数 `string? home` を加える。
    - `AppServiceでも置き場所を指定すればそれを使う`。
  - `StorageStartupTests`：`SqlServerで接続文字列がなければ起動しない`：`Storage:Provider=SqlServer` だけで起動 → 例外の文に「ConnectionStrings:AppDatabase」が入る。
  - `SqlServerAppStorageTests`：`SqlServerを保存先にしてアプリが起動する`：`WebApplicationFactory<Program>`（`TestApp` と同じ作り）に `Storage:Provider=SqlServer` と接続文字列を渡し、`/api/health` が 200、`GET /api/session` が 200。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet tests/DataViewer.Core.Tests/bin/Debug/net11.0/DataViewer.Core.Tests.dll -class "*DataDirectoryResolverTests" </dev/null`
  Expected: `home` の引数がないため組み立てに失敗する

- [ ] **Step 3: 実装する**
  - `StorageStartup.Prepare`：`ConnectionStrings:AppDatabase` を読み、SqlServer で空なら「Storage:Provider が SqlServer のときは、ConnectionStrings:AppDatabase に接続文字列を指定してください。」で止める。`home` には環境変数 `HOME` を渡す。App Service（`WEBSITE_SITE_NAME` がある）では `ProtectKeysWithDpapi` を呼ばない。
  - 発行設定 `AppService-WebDeploy.pubxml`：`WebPublishMethod=MSDeploy`、`SelfContained=true`、`RuntimeIdentifier=win-x64`、サイト名と URL は空（`/p:` で渡す）、パスワードは書かない。IIS 用と同じく `EnableMSDeployAppOffline=true`。
  - `docs/deployment/app-service.md`：Azure SQL の DB を作る、アプリ設定（`Storage__Provider=SqlServer`、`ConnectionStrings__AppDatabase`、`Authentication__Mode=EntraId`、`Authentication__EntraId__*`、`Access__BootstrapAdministrators__0` など、今の iis.md と同じ名前）、インスタンス数 1、ARR アフィニティ、正常性チェック `/api/health`、外部 DB への経路（VNet 統合）、Entra ID のリダイレクト URI（`https://{名前}.azurewebsites.net/signin-oidc`）、IIS の環境から移す手順（書き出し → 発行 → 取り込み → 接続のパスワードの入力し直し）。

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンド、`-class "*StorageStartupTests"`（Integration）、`-class "*SqlServerAppStorageTests"`（Database）
  Expected: すべて成功

- [ ] **Step 5: 発行できることを確かめる**
  Run: `dotnet publish src/DataViewer.Server -c Release -r win-x64 --self-contained -o /tmp/dv-appservice`
  Expected: 成功し、`/tmp/dv-appservice/DataViewer.Server.exe` と `wwwroot/index.html` がある（確かめたら `/tmp/dv-appservice` を消す）

- [ ] **Step 6: コミット**
  `git commit -m "feat: App Service と SQL Server の保存先で起動でき、App Service への発行設定を加える"`

### Task 3: SQLite の自動バックアップ

**Files:**
- Create: `src/DataViewer.Infrastructure/Storage/SqliteBackup.cs`、`src/DataViewer.Server/Hosting/BackupScheduler.cs`
- Modify: `src/DataViewer.Infrastructure/Storage/StorageOptions.cs`、`src/DataViewer.Server/Hosting/StorageStartup.cs`、`src/DataViewer.Server/appsettings.json`
- Test: `tests/DataViewer.Integration.Tests/SqliteBackupTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class BackupOptions { bool Enabled = true; int Generations = 14; }`（設定の場所は `Backup`。`Generations` は 1〜365、範囲外は起動時に止める）
  - `SqliteBackup.CreateAsync(StorageTarget target, DateOnly day, CancellationToken ct) -> Task<bool>`（その日の分がすでにあれば作らず `false`）
  - `SqliteBackup.Prune(string dataDirectory, int generations)`
  - `SqliteBackup.List(string dataDirectory) -> IReadOnlyList<BackupEntry>`、`public sealed record BackupEntry(string Name, DateTimeOffset CreatedAt, long SizeBytes)`（新しい順。Task 5 が使う）
  - 置き場所：`{データの場所}/backups/{yyyyMMdd}/`。中身は `dataviewer.db`（SQLite のとき）と `keys/` の写し。作り終えてから `{yyyyMMdd}.tmp` を `{yyyyMMdd}` に名前を変える（途中で止まった写しを世代に数えない）。

- [ ] **Step 1: 失敗するテストを書く**
  - `その日のバックアップを作る`：DB に設定を 1 件保存 → `CreateAsync(day)` が `true`、写しの DB を `AppDatabase.Open` で開くとその設定が読める、`keys` の中のファイルも写っている。
  - `同じ日には2回作らない`：2 回目は `false`。
  - `古い世代を消す`：15 日分のフォルダーを作って `Prune(dir, 14)` → 一番古い日だけが消える。`.tmp` のフォルダーと、日付の形でないフォルダーは数えず、消さない（`.tmp` は 1 日より古ければ消す）。
  - `書き込み中でも壊れない写しになる`：別の処理で設定を保存し続けながら `CreateAsync` → 写しを開いて `PRAGMA integrity_check` が `ok`。
  - `SqlServerでは鍵だけを写す`：`StorageTarget(SqlServer, dir, "…")` → `keys/` はあり、`dataviewer.db` はない。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet tests/DataViewer.Integration.Tests/bin/Debug/net11.0/DataViewer.Integration.Tests.dll -class "*SqliteBackupTests" </dev/null`
  Expected: `SqliteBackup` がないため組み立てに失敗する

- [ ] **Step 3: 実装する**
  - `SqliteBackup.CreateAsync`：写し元と写し先の `SqliteConnection` を開き、`source.BackupDatabase(destination)`。写し先の接続は `Pooling=False` にして、名前の変更の前に閉じる。
  - `BackupScheduler : BackgroundService`：起動の 1 分後と、その後 1 時間ごとに、サーバーの今日の日付で `CreateAsync` と `Prune` を呼ぶ。失敗はログに残して次の回に任せる（アプリは止めない）。`Enabled=false` なら何もしない。

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンド
  Expected: 5 件成功

- [ ] **Step 5: コミット**
  `git commit -m "feat: SQLite と暗号化の鍵を毎日バックアップし、14 世代残す"`

### Task 4: 設定パッケージの形式と取り込みの計画

**Files:**
- Create: `src/DataViewer.Core/Transfer/SettingsPackage.cs`、`SettingsPackageJson.cs`、`ISettingsImporter.cs`、`JsonSettingsImporter.cs`、`LegacyXmlSettingsImporter.cs`、`ImportPlanner.cs`
- Test: `tests/DataViewer.Core.Tests/Transfer/SettingsPackageJsonTests.cs`、`ImportPlannerTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record SettingsPackage(
      string Format, int FormatVersion, DateTimeOffset ExportedAt, string ExportedBy,
      IReadOnlyList<PackagedSetting> Settings, IReadOnlyList<PackagedIcon> Icons,
      IReadOnlyList<PackagedUserView>? UserViews)
  { public const string FormatName = "dataviewer-settings"; public const int CurrentVersion = 1; }
  public sealed record PackagedSetting(ConfigType Type, string Id, JsonElement Value);
  public sealed record PackagedIcon(Guid Id, string Name, string ContentType, byte[] Data);   // JSON では base64
  public sealed record PackagedUserView(string UserId, string ScreenId, string Kind, string Name, string Json);   // Kind は UserViewKind の名前

  public interface ISettingsImporter { string Format { get; }  // "json" / "xml"
      Task<ImportSource> ReadAsync(Stream file, CancellationToken ct); }
  public sealed record ImportSource(SettingsPackage Package, IReadOnlyList<ImportNote> Notes);
  public enum ImportNoteLevel { Review, Unsupported }   // 手直しが必要、移行できない
  public sealed record ImportNote(ImportNoteLevel Level, string Target, string Message);
  public sealed class ImportFormatException(string message) : Exception(message);

  public static class ImportPlanner {
      public static ImportPlan Plan(ImportSource source, ConfigSnapshot current, IEnumerable<IConfigValidator> validators); }
  public sealed record ImportPlan(
      long BaseRevision, IReadOnlyList<ConfigChange> Changes, IReadOnlyList<ImportSummary> Summary,
      IReadOnlyList<ImportNote> Notes, IReadOnlyList<ConfigError> Errors)
  { public bool CanApply => Errors.Count == 0; }
  public sealed record ImportSummary(ConfigType Type, int Added, int Changed, int Deleted, int Unchanged);
  ```
  - `UserViewKind` は Infrastructure にあり、Core からは参照できないため、パッケージでは名前の文字（`Filter` など）で持つ。分からない名前は `ImportFormatException`「分からない表示設定の種類があります：{名前}」。

- [ ] **Step 1: 失敗するテストを書く**
  - `SettingsPackageJsonTests`：
    - `書き出した形を読み直せる`（設定 2 件、アイコン 1 件、`UserViews = null` の往復）。
    - 次の入力は `ImportFormatException` で、文は括弧の中のとおり：JSON でない（「設定ファイルとして読めませんでした。このシステムで書き出した JSON ファイルを選んでください。」）、`format` が違う（「このシステムの設定ファイルではありません。」）、`formatVersion` が 2（「新しい版のアプリで書き出したファイルです。アプリを更新してから取り込んでください。」）、`type` が分からない（「分からない設定の種類があります：Foo」）、同じ `type` と `id` が 2 回（「同じ設定が 2 回含まれています：Menu:m1」）、`type` が `AppSetting` で `id` が `authentication`（「認証の設定は取り込めません。認証は環境ごとに設定してください。」）。
    - `接続のパスワードは書き出さない`：`SettingsPackageJson.Create(snapshot, icons, userViews, by, at)` の結果に `protectedPassword` の文字が含まれない。認証の設定（`AppSetting:authentication`）も含まれない。
  - `ImportPlannerTests`（検査は `ConfigStoreTests` の `NoBadName` のような小さな検査で代用）：
    - `ファイルと同じ内容なら変更はない`：全種類の `Unchanged` だけが数えられ、`Changes` が空。
    - `ファイルにない設定は削除する`：今あるメニュー m2 がファイルにない → `DeleteConfig(Menu, "m2", 今の版)`、`Deleted = 1`。
    - `同じ接続先の接続はパスワードを引き継ぐ`：ID とホスト・DB が同じ → 保存する値の `Read.ProtectedPassword` が今の値。注記なし。
    - `別の接続先の接続はパスワードを空にする`：ホストが違う → `ProtectedPassword` が `null`、注記 `Review`「接続「{名前}」：パスワードを入力し直してください。」。新しい接続も同じ。
    - `認証の設定は変えない`：今の `AppSetting:authentication` は削除も変更もされない。
    - `検査に通らなければ反映できない`：`Errors` に検査の結果が入り、`CanApply` が偽。
    - `取り込む前の番号を持つ`：`BaseRevision == current.Revision`。
  - `LegacyXmlSettingsImporter` の `ReadAsync` は `ImportFormatException`「旧システムの設定（XML）の変換は、XML の実物を確かめてから作ります。今は取り込めません。」（テスト 1 件）。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet tests/DataViewer.Core.Tests/bin/Debug/net11.0/DataViewer.Core.Tests.dll -namespace "*Transfer*" </dev/null`
  Expected: 型がないため組み立てに失敗する

- [ ] **Step 3: 実装する**（`ConfigJson.Options` で読み書きする。変更・変わらないの判定は、`ConfigSecrets.Remove` を通した今の JSON と、パスワードを引き継いだ後のファイルの JSON を、`JsonNode.DeepEquals` で比べる）

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンド
  Expected: すべて成功

- [ ] **Step 5: コミット**
  `git commit -m "feat: 設定パッケージの形式と、取り込みの差分の計画を作る"`

### Task 5: 移行の API

**Files:**
- Create: `src/DataViewer.Server/Api/Admin/TransferApi.cs`
- Modify: `src/DataViewer.Server/Api/ApiEndpoints.cs`、`ApiProblems.cs`、`Program.cs`（`ISettingsImporter` を 2 つ登録）、`src/DataViewer.Infrastructure/Storage/UserViewStore.cs`（全件の読み出しと置き換え）
- Test: `tests/DataViewer.Integration.Tests/TransferApiTests.cs`

**Interfaces:**
- Consumes: Task 4 のすべて、Task 3 の `SqliteBackup.List`、`BackupOptions`
- Produces（すべて `/api/admin/transfer` の下、管理者だけ）:
  - `POST /export`、本文 `{ "includeUserViews": true }` → `200`、`application/json`、`Content-Disposition: attachment; filename="dataviewer-settings_{yyyyMMdd_HHmm}.json"`（時刻は「設定」の地域）
  - `POST /import/preview`、multipart（`format`：`json` / `xml`、`file`）→ `{ baseRevision, summary: [{ type, added, changed, deleted, unchanged }], icons: number, userViews: number | null, notes: [{ level: "review" | "unsupported", target, message }], errors: [{ field, message }], canApply }`
  - `POST /import/apply`、multipart（`format`、`file`、`baseRevision`）→ `{ revision }`。番号が違えば 409 `settings_changed`「確認の後にほかの管理者が設定を変えました。もう一度ファイルを選んで確認してください。」。`CanApply` が偽なら 400（検査の誤り）
  - `GET /backups` → `{ enabled, generations, provider: "sqlite" | "sqlServer", items: [{ name, createdAt, sizeBytes }] }`
  - 形式の誤り（`ImportFormatException`）は 400 `import_format`、本文の上限は 20MB（超えたら 413）
  - `UserViewStore.ListAllAsync(ct) -> IReadOnlyList<PackagedUserView>`、`UserViewStore.ReplaceAllAsync(IReadOnlyList<PackagedUserView>, ct)`（1 つのトランザクション）

- [ ] **Step 1: 失敗するテストを書く**（`TestApp.SignedInAs` の管理者で）
  - `書き出しにパスワードと認証の設定が入らない`：接続をパスワード付きで作り、認証の設定を保存 → 書き出した本文に `protectedPassword` も `"authentication"` もない。ファイル名が `dataviewer-settings_` で始まる。
  - `利用者の条件を含めるかを選べる`：`includeUserViews: false` なら `userViews` が `null`。
  - `書き出したファイルを別の環境に取り込める`：環境 A（メニュー、検索画面、グループ、権限、アイコン、利用者の条件）で書き出し → 新しい環境 B で preview（`canApply` が真、接続に `review` の注記）→ apply → B の `/api/admin/menus` などが A と同じ、アイコンが `/api/icons/{id}` で取れる、利用者の条件が `GET /api/screens/{id}/filters` で取れる。
  - `確認の後に設定が変わったら反映しない`：preview → 別の保存 → apply が 409 `settings_changed`、設定は変わっていない。
  - `壊れたファイルは400で何も変えない`：JSON でないファイル → 400 `import_format`、設定の番号が変わらない。
  - `旧XMLを選ぶとまだ取り込めないと出る`。
  - `取り込んだ後も最初の管理者は入れる`：利用許可を空にした設定を取り込む → 最初の管理者で `/api/admin/settings/system` が 200。
  - `管理者でなければ使えない`：一般の利用者で 4 つの API が 403。
  - `バックアップの一覧を返す`：`backups/20261222` を作っておく → `items[0].name == "20261222"`。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet tests/DataViewer.Integration.Tests/bin/Debug/net11.0/DataViewer.Integration.Tests.dll -class "*TransferApiTests" </dev/null`
  Expected: 404（API がない）で失敗する

- [ ] **Step 3: 実装する**（反映は、`ImportPlan.Changes` を `IConfigStore.ApplyAsync` で保存した後、アイコン、利用者の条件の順に書く。設定の保存が失敗したら、アイコンと利用者の条件は書かない。書き出しと反映はサーバーのログに、だれが、何件を残す）

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンド
  Expected: 9 件成功

- [ ] **Step 5: コミット**
  `git commit -m "feat: 設定の書き出しと取り込み（確認と反映）、バックアップの一覧の API を加える"`

### Task 6: 移行・バックアップの画面

**Files:**
- Create: `src/DataViewer.Client/src/features/admin/transfer/TransferPage.tsx`、`ImportResult.tsx`、`transferTypes.ts`、`TransferPage.test.tsx`
- Modify: `src/DataViewer.Client/src/features/admin/AdminLayout.tsx`（「履歴と記録」の前に `{ path: 'transfer', name: '移行・バックアップ' }`）

**Interfaces:**
- Consumes: Task 5 の 4 つの API

画面の構成は画面サンプルの「移行・バックアップ」どおり：

1. **設定の書き出し**：説明「全設定を 1 つのファイルに書き出します。パスワードと認証の設定は含みません。」、チェック「利用者が保存した条件と表示設定も含める」（既定でオン）、ボタン「書き出す」。
2. **取り込み**：形式（「このシステムの設定（JSON）」「旧システムの設定（XML）」）、ファイル、ボタン「確認する」。確認の結果は表（項目・追加・変更・削除・変わらない）と、注記を「手直しが必要」「移行できない」に分けた一覧。誤りがあれば「反映」を押せず、誤りの一覧を出す。「反映する」を押すと確認のダイアログ「今の設定を、このファイルの内容に置き換えます。削除 N 件を含みます。変更前の設定は履歴から戻せます。」を出す。反映の後は「取り込みました。接続のパスワードを入力し直してください。」（パスワードの注記があるとき）。
3. **自動バックアップ**：「毎日 1 回、DB と暗号化の鍵を {データの場所}/backups に写し、{N} 世代残します。」と一覧（日付、大きさ）。無効なら「自動バックアップは無効です（Backup:Enabled）。」。SQL Server なら「SQL Server の DB は、SQL Server のバックアップで守ってください。暗号化の鍵だけを毎日写します。」。

- [ ] **Step 1: 失敗するテストを書く**（`TransferPage.test.tsx`、既存の管理画面のテストと同じく fetch を差し替える）
  - `確認の結果を表と注記で出す`：preview の応答 → 表に「接続」「1」…、「手直しが必要」の下に注記の文。
  - `誤りがあると反映できない`：`canApply: false` → 「反映する」が `disabled`、誤りの文が出る。
  - `反映の前に削除の件数を示して確かめる`：削除 2 件 → ダイアログに「削除 2 件」。
  - `設定が変わっていたら確認からやり直すよう知らせる`：apply が 409 → 「確認の後にほかの管理者が…」が出て、確認の結果が消える。
  - `書き出しで含めるかを送る`：チェックを外して「書き出す」→ 本文が `{"includeUserViews":false}`。

- [ ] **Step 2: 失敗を確かめる**
  Run: `cd src/DataViewer.Client && npx vitest run src/features/admin/transfer`
  Expected: `TransferPage` がないため失敗する

- [ ] **Step 3: 実装する**（書き出しは fetch で受け取った Blob を `<a download>` で保存する。ファイル名は `Content-Disposition` から取る）

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 のコマンドと `npx tsc --noEmit -p .`
  Expected: 成功、エラー 0

- [ ] **Step 5: コミット**
  `git commit -m "feat: 移行・バックアップの画面を作る"`

### Task 7: 認証の設定画面

**Files:**
- Create: `src/DataViewer.Server/Api/Admin/AuthenticationSettingsApi.cs`、`src/DataViewer.Client/src/features/admin/authentication/AuthenticationPage.tsx`、`AuthenticationPage.test.tsx`
- Modify: `src/DataViewer.Server/Api/ApiEndpoints.cs`、`Program.cs`（`AddHttpClient("entra-metadata")`、10 秒で打ち切り）、`AdminLayout.tsx`（「権限の確認」の後に `{ path: 'authentication', name: '認証' }`）
- Test: `tests/DataViewer.Integration.Tests/AuthenticationSettingsApiTests.cs`

**Interfaces:**
- Consumes: `AuthenticationSettings`、`UserIdRule`、`UserIdNormalizer.Normalize(string raw, UserIdRule rule)`、起動時に決まった `AuthenticationSettings`（DI に登録済み）
- Produces（`/api/admin/settings/authentication` の下）:
  - `GET` → `{ value: AuthenticationSettings, version, running: { mode }, overridden: string[], clientSecretConfigured: bool }`。`overridden` はサーバーの設定ファイルで決まっている項目の名前（`mode`、`userIdRule.stripDomain`、`entraId.tenantId` など、JSON の名前の並び）
  - `PUT`（`VersionedValue<AuthenticationSettings>`）→ `{ version }`。検査：`Development` は「開発用ログインは画面からは選べません。」、Entra ID ではテナント ID（GUID か、`.` を含むドメイン名）とクライアント ID（GUID）が要る、`UserIdClaim` は `preferred_username` か `oid`
  - `POST /convert`、`{ rule, sample }` → `{ userId }`
  - `POST /check`、`{ tenantId }` → `{ ok: true }` か `{ ok: false, message }`（テナントが見つからない：「テナントが見つかりません。テナント ID を確かめてください。」、つながらない：「Microsoft のサインインの場所に接続できません。サーバーからインターネットに出られるかを確かめてください。」）

- [ ] **Step 1: 失敗するテストを書く**
  - API：`保存した値を返し再起動までは動いている方式も返す`（保存後も `running.mode` は起動時のまま）、`開発用ログインは保存できない`（400）、`EntraIdではテナントIDとクライアントIDが要る`（400、項目の名前付き）、`設定ファイルで決まっている項目を示す`（`Authentication:Mode=Windows` を渡した `TestApp` → `overridden` に `mode`）、`ID の変換を試せる`（`EXAMPLE\u1001`、ドメインを除く＋大文字 → `U1001`）、`テナントの確認`（`HttpMessageHandler` を差し替え、200 → `ok: true`、400 → テナントが見つからない文）、`管理者でなければ使えない`（403）。
  - 画面：`再起動後に有効になることを示す`（保存した方式と動いている方式が違えば「保存した方式（Entra ID）は、アプリの再起動後に有効になります。」）、`設定ファイルで決まっている項目は変えられない`（その入力が `disabled` で「サーバーの設定ファイルで決まっています」）、`変換の確認を出す`（入力するたびに `/convert` を呼び「EXAMPLE\u1001 は U1001 になります」）、`シークレットの有無を示す`（`clientSecretConfigured: false` →「クライアントシークレットが、サーバーの設定にありません（Authentication:EntraId:ClientSecret）。」）。

- [ ] **Step 2: 失敗を確かめる**
  Run: `dotnet tests/DataViewer.Integration.Tests/bin/Debug/net11.0/DataViewer.Integration.Tests.dll -class "*AuthenticationSettingsApiTests" </dev/null` と `cd src/DataViewer.Client && npx vitest run src/features/admin/authentication`
  Expected: どちらも失敗する

- [ ] **Step 3: 実装する**（画面の項目は画面サンプルの「認証」どおり：方式、ユーザー ID の変換（ドメインを除く、`@` より前を使う、大文字・小文字・そのまま）、変換の確認、Entra ID の設定（テナント ID、クライアント ID、ID に使う項目、「設定を確認」）、注記「変更はアプリの再起動後に有効になります。誤って入れなくなったときは、サーバーの appsettings.local.json の Authentication:Mode で戻せます。」）

- [ ] **Step 4: 通ることを確かめる**
  Run: Step 2 の 2 つのコマンドと `npx tsc --noEmit -p .`
  Expected: すべて成功

- [ ] **Step 5: コミット**
  `git commit -m "feat: 認証の設定画面を作る（方式、ID の変換、Entra ID の確認）"`

### Task 8: 通しのテストと文書

**Files:**
- Create: `tests/DataViewer.E2E/tests/transfer.spec.ts`、`docs/deployment/acceptance.md`
- Modify: `README.md`、`docs/deployment/iis.md`（「段階 6 から段階 7 に更新する場合」、バックアップと復元、認証の画面）、詳細設計（4.2 の `/transfer/*` の形、10.1 の保存先、13 の App Service の決定）

- [ ] **Step 1: E2E を書く**（`transfer.spec.ts`）
  - `設定を書き出して取り込むと同じ設定に戻る`：メニューを 1 件足す → 書き出す（ダウンロードを受け取る）→ そのメニューを削除 → 取り込みで確認 → 表に「メニュー」の追加 1 → 反映 → メニューの画面にそのメニューがある。
  - `認証の画面で変換を試せる`：「ドメインを除く」をオン、「大文字」→ 「EXAMPLE\u1001 は U1001 になります」。
  - `設定画面の左に認証と移行・バックアップがある`。

- [ ] **Step 2: 実行する**
  Run: `cd src/DataViewer.Client && npm run build && cd ../../tests/DataViewer.E2E && DOCKER_HOST=unix://$HOME/.colima/dataviewer/docker.sock npx playwright test`
  Expected: 既存の 44 件と新しい 3 件がすべて成功

- [ ] **Step 3: 受け入れ確認の表を書く**（`acceptance.md`。Windows Server で、利用者（または担当者）が手で確かめる項目。各行に「手順」「期待する結果」「結果（空欄）」）
  - Windows 認証のシングルサインオン（ドメインに参加した PC の Edge と Chrome で、ログインの画面が出ずに入れる。ユーザー ID が変換規則どおり）
  - 利用許可のない人には専用の画面だけが出る
  - サブフォルダーで動く（`/DataViewer/` と、2 つ目の名前）
  - 自動バックアップのフォルダーが翌日にできる、復元の手順で戻せる
  - 設定を書き出し、別の発行先に取り込んで同じ画面が出る（接続のパスワードを入力し直す）
  - A3・ブラウザーの拡大率 125% の印刷、LibreOffice と Excel で出力ファイルを開く（段階 6 で確かめていないこと）
  - Entra ID に切り替える場合の手順（app-service.md と iis.md の「Entra ID でログインする場合」）

- [ ] **Step 4: 文書を更新する**（README の冒頭を「段階 7『移行と仕上げ』まででき、本番に置けます」にし、設定の書き出しと取り込み、認証の画面、自動バックアップ、App Service を加える。iis.md の復元手順：アプリのプールを止める → `backups/{日付}/dataviewer.db` を `dataviewer.db` に写す（`-wal`・`-shm` は消す）→ 鍵を失ったときだけ `keys` も写す → 起動）

- [ ] **Step 5: コミット**
  `git commit -m "test: 移行と認証の画面を通しで確かめ、受け入れ確認の表と手順書を書く"`

### Task 9: 全体の 3 回のレビューと修正

基本設計 12「段階 7 の最後に、全体を対象に 3 回行う。順に、要件の抜け、コードと安全性、見た目と操作性とする。」に従う。各回とも、新しいレビュー担当（最も能力の高いモデル）に頼み、重大・重要な指摘は、失敗するテストを先に書いて直し、全テストを通してから次の回に進む。軽微な指摘は進捗のファイルに残し、最後の報告に並べる。

- [ ] **Step 1: 1 回目（要件の抜け）**：基本設計と詳細設計の各節（とくに 7、8、9、11 章と詳細設計 11 章のエラーの表）を、実装とテストに 1 つずつ対応付ける。対応するものがない要件を一覧にし、作るか、作らない理由を書く。
- [ ] **Step 2: 2 回目（コードと安全性）**：`main` の初めのコミットから今までの全体。CSRF、権限の判定がサーバー側にあること、SQL の組み立て（パラメーター）、秘密の値がログ・書き出し・履歴・応答に出ないこと、Cookie、エラー画面に内部の情報が出ないこと、依存パッケージの既知の脆弱性（`dotnet list package --vulnerable`、`npm audit --omit=dev`）。
- [ ] **Step 3: 3 回目（見た目と操作性）**：アプリを起動して、全画面（利用者の画面と 12 の設定画面、印刷専用画面、ダイアログ）を撮影し、画面サンプルの配色と文字、frontend-design の指針と比べる。キーボードだけで主な操作ができること、拡大率 200% で崩れないことも見る。
- [ ] **Step 4: 最終の確認**
  Run: Core、Integration、Database（4 種類の DB、11g を含む）、vitest、tsc、E2E、性能（`npm run performance`）、`dotnet publish`（IIS 用と App Service 用）
  Expected: すべて成功し、11g の残りのセッションが 0（`/tmp/o11-sessions.sh`）
- [ ] **Step 5: コミット**（直したものは、指摘ごとにコミットする）
