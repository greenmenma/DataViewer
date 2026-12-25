# VS 2026 でのデバッグ起動と最初の管理者 実装計画

> **後日の変更**：Aspire 17 は Aspire CLI を別に入れる必要があったため、いったん Aspire を外しましたが、必要な部品がすべて NuGet から入る Aspire 13.6.5 で `DataViewer.AppHost` を戻しました（2026-12-25）。下の本文とは、次の点が違います。版は 13.6.5（`Aspire.AppHost.Sdk`）、データの置き場所はサーバーの既定（Windows では `C:\ProgramData\DataViewer\DataViewer.Server`）、画面の自動ビルドは `dist` を空にしない（空にすると、その間に開いた画面が「画面のファイルがありません」になるため）。手順は README の「VS 2026 でデバッグする」を見てください。

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**目的：** VS 2026 の F5 で、Windows 認証のままサーバーと画面を起動でき、まっさらな状態から設定を登録して確かめられるようにする。管理者がいないときは、最初に開いた人が管理者になれる。

**作り：** Aspire の AppHost が、画面のビルド（`vite build` と `vite build --watch`）とサーバーを起動する。ブラウザーはサーバー（Kestrel）を直接開き、サーバーが画面のビルド結果を配る。最初の管理者と「すべての設定を消す」は、サーバーの API と画面の部品として作る。

**技術：** .NET 11、Aspire 17.0.2（`Aspire.AppHost.Sdk`、`Aspire.Hosting.JavaScript`）、React、vitest、xUnit v3。

**設計書：** `docs/superpowers/specs/2026-12-24-aspire-debug-design.md`

## 設計書から変えたこと（利用者に伝える）

設計書の「1. Aspire の AppHost」は、Vite の開発サーバーの中継（`/api` を中継する形）で起動するとしていた。Windows 認証（NTLM）は、1 本の接続の上で 3 往復して認証するため、Vite の中継を通すと接続が分かれて認証できない。そこで、デバッグ起動では Vite の開発サーバーを使わず、**画面をビルドしてサーバーから配る**（本番の IIS と同じ形）。画面を直したときは、ビルドし直しが自動で走るので、ブラウザーを読み込み直す。Task 5 で設計書もこのとおりに直す。

## 全体の決まり

- 画面と文書の文言、コードのコメントは日本語。識別子は英語。
- Aspire の版は 17.0.2。版は `Directory.Packages.props` で一元管理する（`ManagePackageVersionsCentrally`）。
- 本番のサーバー（`DataViewer.Server`）は AppHost を参照しない。AppHost が Server を参照する一方向。本番の発行（Server の発行で画面を埋め込み、IIS は WebDeploy）は今までどおり動くこと。
- ServiceDefaults は入れない。
- 「すべての設定を消す」は `ASPNETCORE_ENVIRONMENT=Development` のときだけ。本番では API が 404、画面にボタンが出ない。
- 最初の管理者は、本番でも同じに動く。
- 今までの `dotnet run`（開発用ログイン `DEV001`）と `npm run dev`（Vite の開発サーバー）の流れは、そのまま使えること。

## 確かめる観点（テストで押さえる）

1. 2 人がほぼ同時に「管理者になる」を押す → 1 人だけがなれ、もう 1 人には「ほかの人が先に管理者になりました」と出る（Task 1、Task 3）。
2. サーバーの設定ファイルに管理者が書いてある、または設定画面の利用をグループだけに許可してある → 「管理者になる」は出ず、API も 409（Task 1）。
3. 本番の環境 → 「すべての設定を消す」の API は 404、移行の画面にボタンが出ない（Task 2、Task 3）。
4. 消した直後 → サーバーを再起動しなくても、消した人を含め全員が「利用できません」になり、「管理者になる」が出る（キャッシュが残らない）（Task 2）。
5. 管理者になった直後 → 画面を開き直さなくても、そのまま設定画面に入れる（Task 3）。

---

### Task 1: 最初の管理者（サーバー）

**Files:**
- Create: `src/DataViewer.Core/Access/FirstAdministrator.cs`
- Create: `src/DataViewer.Server/Api/SetupApi.cs`
- Modify: `src/DataViewer.Server/Access/BootstrapAdministrators.cs`（`IsEmpty` を加える）
- Modify: `src/DataViewer.Server/Access/AccessGate.cs`（`/api/setup` は「システムの利用」の判定をしない。ユーザー ID を取り出せないときの 403 はそのまま）
- Modify: `src/DataViewer.Server/Api/ApiEndpoints.cs`（`SetupApi.Map` を呼ぶ）
- Modify: `src/DataViewer.Server/Api/ApiProblems.cs`（`AdministratorExists = "administrator_exists"`）
- Test: `tests/DataViewer.Core.Tests/Access/FirstAdministratorTests.cs`、`tests/DataViewer.Integration.Tests/SetupApiTests.cs`

**Interfaces:**
- Produces:
  - `FirstAdministrator.IsOpen(ConfigSnapshot snapshot, bool hasBootstrapAdministrators) -> bool`：設定ファイルの管理者がいない、かつ `Permissions` の `Admin:*` に `Effect.Allow` の項目が 1 つもないとき true。
  - `FirstAdministrator.Claim(ConfigSnapshot snapshot, string userId) -> IReadOnlyList<ConfigChange>`：`AccessRules`（ID `AccessRulesConfig.Id`）に本人の Allow を足す保存と、`Permissions`（ID `Admin:*`）に本人の `Right.View` の Allow を足す保存の 2 件。既にある項目は残す。期待する版は snapshot の版（なければ 0）。
  - `GET /api/setup` → `{ canClaimAdministrator: bool, userId: string, csrfToken: string }`。ログインしていれば、システムの利用を許可されていない人も呼べる。
  - `POST /api/setup/administrator` → 成功は 204。条件を満たさない、または保存が競合した（`SettingsConflictException`）ときは 409 と `administrator_exists`。

- [ ] **Step 1: Core のテストを書く**（`FirstAdministratorTests`）
  - `設定が空なら管理者になれる`：`IsOpen(空, false)` が true。
  - `設定ファイルに管理者がいればなれない`：`IsOpen(空, true)` が false。
  - `設定画面の利用をグループに許可していればなれない`：`Admin:*` に `new PermissionEntry(new Subject(SubjectType.Group, "G1"), Right.View, Effect.Allow)` → false。
  - `拒否だけならなれる`：`Admin:*` に Deny だけ → true。
  - `なると本人がシステムと設定画面を許可される`：`Claim(空, "U1")` を適用した snapshot で、`new UserAccess(...)`（本人 `U1`、isBootstrap false）の `System.IsAllowed` と `Administrator.IsAllowed` が true。
  - `既にある利用許可を残す`：`AccessRules` に `U2` の Allow がある snapshot で Claim → 適用後も `U2` の項目が残り、版の期待値が元の版。
- [ ] **Step 2: 失敗を確かめる**：`dotnet build tests/DataViewer.Core.Tests` がコンパイルエラー（`FirstAdministrator` がない）。
- [ ] **Step 3: `FirstAdministrator` を実装する。**
- [ ] **Step 4: Core のテストが通ることを確かめる。**
- [ ] **Step 5: 結合のテストを書く**（`SetupApiTests`、`TestApp` を使う。設定ファイルの管理者なしは `("Access:BootstrapAdministrators:0", "")`）
  - `管理者がいなければ管理者になれると返す`：`U1` でログイン、`GET /api/setup` → `canClaimAdministrator` true、`userId` が `U1`、`csrfToken` が空でない。
  - `なった人はすぐに設定のAPIを使える`：CSRF のトークンを付けて `POST /api/setup/administrator` → 204。続けて `GET /api/admin/settings/system` → 200、`GET /api/session` の `isAdministrator` が true。
  - `2人目は409になる`：`U1` がなった後、`U2` の client で `GET /api/setup` → false、POST → 409 と `administrator_exists`。
  - `同時に押しても1人だけがなれる`：`U1` と `U2`（別の `TestApp` ではなく、同じアプリで `DataViewer.DevelopmentUser` の Cookie を変えた 2 つの client）が同時に POST → 204 が 1 件、409 が 1 件。
  - `設定ファイルに管理者がいればなれない`：`TestApp.SignedInAs("U9", administrator: "U1")` → `GET /api/setup` が false、POST が 409。
  - `だれがなったかが履歴に残る`：なった後、`GET /api/admin/history`（または ConfigHistories）に、変更者 `U1` の `accessRules` と `permissions` の行がある。
  - `CSRFのトークンがなければ断る`：トークンなしの POST → 400。
- [ ] **Step 6: 失敗を確かめる**：`SetupApiTests` が 404 などで失敗する。
- [ ] **Step 7: `SetupApi` と `AccessGate`・`BootstrapAdministrators` の変更を実装する。** POST は `IConfigStore.GetSnapshotAsync` → `IsOpen` → `IConfigStore.ApplyAsync(Claim(...), userId, ct)`。成功したら `IUserAccessService.Clear()` を呼び、LoggerMessage（Warning）「最初の管理者になりました {UserId}」を出す。`ApplyAsync` が `SettingsConflictException` を投げたら 409。
- [ ] **Step 8: 結合のテストと、既存の `AccessGateTests` が通ることを確かめる。**
- [ ] **Step 9: コミット**：`feat: 管理者がいないときは、最初に開いた人が管理者になれるようにする`

### Task 2: すべての設定を消す（サーバー、開発環境だけ）

**Files:**
- Create: `src/DataViewer.Infrastructure/Storage/AppDataReset.cs`
- Modify: `src/DataViewer.Server/Api/Admin/TransferApi.cs`（`/backups` の応答に `canResetAll`、`/reset` を開発環境だけ登録）
- Test: `tests/DataViewer.Integration.Tests/TransferApiTests.cs`（または新しい `AppDataResetTests.cs`）

**Interfaces:**
- Produces:
  - `AppDataReset.ResetAsync(Func<AppDbContext> open, CancellationToken ct) -> Task`：1 つのトランザクションで、`ConfigDocuments`、`ConfigHistories`、`IconAssets`、`AccessLogs`、`UserViews`、`DataChangeLogs` を空にし、`ConfigRevisions` の値を 1 増やす（メモリの写しが読み直されるように）。暗号化の鍵、`backups`、`exports` のファイルは残す。
  - `GET /api/admin/transfer/backups` の応答に `canResetAll: bool`（`IWebHostEnvironment.IsDevelopment()`）。
  - `POST /api/admin/transfer/reset` → 204。開発環境でなければ登録しない（404）。

- [ ] **Step 1: テストを書く**
  - `開発環境ではすべての設定を消せる`：管理者 `U1` で、接続・メニュー・アイコン・利用者の条件を 1 件ずつ保存 → POST `/api/admin/transfer/reset` → 204。DB の 6 つの表が空。
  - `消した後は再起動しなくても管理者がいない状態になる`：上に続けて、`TestApp(("Access:BootstrapAdministrators:0", ""), ...)` で `U1` を Task 1 の API で管理者にしてから消す → `GET /api/session` が 403 と `access_denied`、`GET /api/setup` の `canClaimAdministrator` が true。
  - `本番の環境では消せない`：`builder.UseEnvironment("Production")` のアプリ（`TestApp` に環境を指定できるようにする）→ POST が 404、`GET /api/admin/transfer/backups` の `canResetAll` が false。
  - `暗号化の鍵は残る`：消した後も `keys` フォルダーのファイルが残っている。
- [ ] **Step 2: 失敗を確かめる。**
- [ ] **Step 3: `AppDataReset` と API を実装する。** 消した後に `IUserAccessService.Clear()` を呼ぶ。`ISettingsStore` などがメモリに写しを持っていれば、それも読み直されることを確かめる（持っていれば無効にする）。LoggerMessage（Warning）「すべての設定を消しました {UserId}」。
- [ ] **Step 4: テストが通ることを確かめる。**
- [ ] **Step 5: コミット**：`feat: 開発環境では、すべての設定を消してまっさらな状態に戻せるようにする`

### Task 3: 画面（「まだ管理者がいません」と「すべての設定を消す」）

**Files:**
- Create: `src/DataViewer.Client/src/app/FirstAdministratorPage.tsx`、`FirstAdministratorPage.test.tsx`
- Modify: `src/DataViewer.Client/src/app/SessionProvider.tsx`（403 の `access_denied` のとき `FirstAdministratorPage` を出す）
- Modify: `src/DataViewer.Client/src/features/admin/transfer/TransferPage.tsx`、`transferTypes.ts`（`Backups` に `canResetAll`）、`TransferPage.test.tsx`

**Interfaces:**
- Consumes: Task 1 の `GET /api/setup`、`POST /api/setup/administrator`。Task 2 の `canResetAll`、`POST /api/admin/transfer/reset`。

文言（このとおりにする）：
- 見出し「まだ管理者がいません」
- 本文「最初に管理者になった人が、設定画面ですべての設定を登録できます。管理者になれるのは 1 人だけです。ユーザー ID：{userId}」
- ボタン「管理者になる」
- 409 のとき「ほかの人が先に管理者になりました。」と出して、今までの「このシステムを利用できません」の画面に切り替える
- 移行の画面の節の見出し「すべての設定を消す（開発環境だけ）」、説明「設定、アイコン、利用者が保存した条件、履歴と記録をすべて消して、まっさらな状態に戻します。元に戻せません。」、ボタン「すべての設定を消す」、確認「すべての設定を消します。消した後は管理者もいなくなり、最初に開いた人が管理者になれます。よろしいですか？」

- [ ] **Step 1: テストを書く**（vitest、API はこれまでのテストと同じ方法でまねる）
  - `管理者になれるときはボタンを出す`：`/api/setup` が `canClaimAdministrator: true` → 見出しとボタンが出る。
  - `管理者になれないときは今までの画面`：false → 「このシステムを利用できません」。
  - `押すとトークンを付けて送り、セッションを読み直す`：POST に `X-CSRF-Token` が付き、成功後に `/api/session` をもう一度呼ぶ。
  - `先を越されたら知らせる`：POST が 409 → 「ほかの人が先に管理者になりました。」と「このシステムを利用できません」。
  - `開発環境だけ消すボタンを出す`：`canResetAll` が true で節が出る、false で出ない。
  - `確認してから消し、画面を開き直す`：確認で OK → POST `/api/admin/transfer/reset`、その後 `window.location.reload` を呼ぶ。キャンセルなら送らない。
- [ ] **Step 2: 失敗を確かめる。**
- [ ] **Step 3: 実装する。** 確認は既存の `Feedback` の確認ダイアログを使う。
- [ ] **Step 4: `npm test -- --run`、`npm run typecheck` が通ることを確かめる。**
- [ ] **Step 5: コミット**：`feat: 管理者がいないときの画面と、開発環境ですべての設定を消すボタンを加える`

### Task 4: Aspire の AppHost

**Files:**
- Create: `src/DataViewer.AppHost/DataViewer.AppHost.csproj`、`src/DataViewer.AppHost/Program.cs`、`src/DataViewer.AppHost/Properties/launchSettings.json`
- Modify: `DataViewer.slnx`（AppHost を加える）、`Directory.Packages.props`（`Aspire.Hosting.JavaScript` 17.0.2 など）
- Modify: `src/DataViewer.Server/Properties/launchSettings.json`（2 つのプロファイル）
- Delete: `src/DataViewer.Server/appsettings.Development.json`（中身は `http` プロファイルの環境変数へ移す）
- Modify: `src/DataViewer.Client/package.json`（`build:dev`、`build:watch`）

決めたこと：
- AppHost の csproj は `Sdk="Aspire.AppHost.Sdk/17.0.2"`、`TargetFramework` は `net11.0`（Aspire 17 が受け付けなければ、受け付ける最も新しい版にして理由を書く）。Server を `ProjectReference` で参照する。
- `Program.cs` の資源は 3 つ：
  - `client-build`：`AddJavaScriptApp("client-build", "../DataViewer.Client", "build:dev")`。パッケージを入れてから 1 回だけビルドして終わる。
  - `client`：`build:watch` を動かし続ける。`WaitForCompletion(client-build)`。
  - `server`：`AddProject<Projects.DataViewer_Server>("server", launchProfileName: "aspire")`、`WaitForCompletion(client-build)`（画面のフォルダーができてから起動しないと、サーバーが画面のファイルを見つけられないため）。
- `package.json`：`"build:dev": "vite build"`、`"build:watch": "vite build --watch"`（型検査は省いて速くする）。
- Server の launchSettings：
  - `http`（今の `dotnet run`）：`ASPNETCORE_ENVIRONMENT=Development`、`Authentication__Mode=Development`、`Authentication__DevelopmentUserId=DEV001`、`Access__BootstrapAdministrators__0=DEV001`、URL `http://localhost:5080`。
  - `aspire`：`ASPNETCORE_ENVIRONMENT=Development`、`Authentication__Mode=Windows`、`ASPNETCORE_WEBROOT=../DataViewer.Client/dist`、URL `http://localhost:5080`。
- VS のスタートアップは利用者の手元の設定（`.vs`）にしか残らないため、手順書で「AppHost をスタートアップ プロジェクトに設定」と案内する。

- [ ] **Step 1: 作る前の確認**：`dotnet test` の全件（Core・Integration）が通る状態であること。`appsettings.Development.json` を消すと、既存のテストで `DEV001` を暗黙に頼っていたものが落ちないかを、消した後に Step 4 で確かめる。
- [ ] **Step 2: 上のファイルを作り、変える。**
- [ ] **Step 3: ビルドを確かめる**：`dotnet build DataViewer.slnx` が警告なしで通る。`dotnet publish src/DataViewer.Server -c Release -o /tmp/dv-publish` の結果に AppHost の DLL が入らず、`wwwroot/index.html` が入る。
- [ ] **Step 4: 既存のテストを確かめる**：Core・Integration・vitest・E2E がすべて通る（E2E は `server.mjs` で設定を渡しているので影響しないはず）。
- [ ] **Step 5: 起動を確かめる**（Mac で。Windows 認証は確かめられないため、起動と配信まで）：`dotnet run --project src/DataViewer.AppHost` をバックグラウンドで起動し、`client-build` が終わったあと、`curl http://localhost:5080/api/health` が 200、`src/DataViewer.Client/dist/index.html` ができていること。画面のファイルを 1 つ変えると `dist` が作り直されること。確かめたら、起動したプロセスだけを止める。
- [ ] **Step 6: コミット**：`feat: VS 2026 の F5 でサーバーと画面をまとめて起動する Aspire の AppHost を加える`

### Task 5: 手順書と設計書

**Files:**
- Modify: `README.md`（「VS 2026 でのデバッグ」の節を加える。今の「開発中の起動」は残す）
- Modify: `docs/deployment/` の IIS の手順書（導入直後に管理者になること、設定 DB を写すときの注意）
- Modify: `docs/superpowers/specs/2026-12-24-aspire-debug-design.md`（「設計書から変えたこと」を反映）

書くこと：
- 前提：VS 2026（「ASP.NET と Web 開発」）、Node.js（`npm` が使えること）。Docker は要らない。
- 起動：AppHost をスタートアップ プロジェクトに設定 → F5 → Aspire のダッシュボードが開く → `server` の URL（http://localhost:5080）を開く。ご自身の Windows のアカウントでログインする。
- 最初の管理者：「まだ管理者がいません」で「管理者になる」を押す。
- まっさらに戻す：設定画面「移行・バックアップ」の「すべての設定を消す」。
- 画面を直したとき：自動でビルドし直されるので、ブラウザーを読み込み直す。
- 本番へ写すとき：`App_Data` の `dataviewer.db` と `keys` フォルダーを一緒に写す。ユーザー ID の変換規則（`Authentication:UserIdRule`）を本番の `appsettings.local.json` と同じにする。デバッグの `App_Data` は `src/DataViewer.Server/App_Data`。
- 本番の発行：Server プロジェクトを発行すると画面も埋め込まれる（IIS は WebDeploy）。発行する PC にも Node.js が要る。AppHost は発行しない。
- IIS の手順書：導入したら、ほかの人が開く前に自分で開いて管理者になる。設定ファイルに管理者を書いた場合は「管理者になる」は出ない。

- [ ] **Step 1: 書く。**
- [ ] **Step 2: 手順書に書いたコマンドとパスが実在することを確かめる**（`launchSettings.json` のプロファイル名、`App_Data` の場所、設定の名前）。
- [ ] **Step 3: コミット**：`docs: VS 2026 でのデバッグ起動と、最初の管理者の手順を書く`
