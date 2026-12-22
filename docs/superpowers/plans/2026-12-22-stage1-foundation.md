# 段階 1「土台」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** ログインすると共通レイアウトの画面が開き、IIS の `Default Web Site/{任意のサブフォルダー}` へ Web Deploy で発行できるアプリの土台を作る。

**構成:** ASP.NET Core が API と React の画面を 1 つのアプリとして配信する。設定は SQLite に版番号付きで保存し、保存先と認証方式は起動時に選ぶ。画面は `<base href>` を配信時に書き込み、どのサブフォルダーでも同じ発行物が動くようにする。

**技術:** .NET 11（SDK 11.0.101）、EF Core Sqlite 11.0.1、React 19.3、React Router 8.5、TypeScript 7.1、Vite 8.4、Vitest 5.1、xUnit v3 4.0、Playwright 1.66

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md)、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md)、[画面サンプル](../../dataviewer-overview.html)

## 全体の決まり

- 対象は `net11.0`。`Nullable` と `TreatWarningsAsErrors` を有効にする。
- コードのコメント、画面の文言、Markdown は日本語。識別子は英語。
- ウインドウのタイトルは `{画面名}|{システム名}`、ヘッダのタイトルは `{システム名} - {画面名}`。
- ヘッダ右上に赤枠・白背景・赤文字の `Confidential`。フッタに `ユーザID`、`表示名`、`所属名`。
- 画面の最小サイズは幅 1024px、高さ 600px。下回ったときだけ画面全体をスクロールする。
- 画面部品集は使わない。標準の HTML と CSS で作る。対象は Edge と Chrome の最新版。
- 利用許可のない人には、全 API で 403 と理由コード `system_access_denied` だけを返す。
- 書き込みを伴う API は CSRF トークン（ヘッダ `X-CSRF-TOKEN`）を必須とする。
- パスワード、秘密の値、実在のサーバー名を、リポジトリとログに残さない。
- 配色は画面サンプルの値を使う：`--ink #16291f`、`--deep #17392b`、`--green #2f7d5b`、`--band #edf6ef`、`--rule #b9d3c2`、`--desk #e4ebe6`、`--blue #1f4e8c`、`--blue-bg #e3ecf8`、`--red #c8102e`、`--amber #fff0b8`、`--muted #51655a`。文字は `"BIZ UDPGothic","Hiragino Sans","Yu Gothic UI",sans-serif`。

## 重点的に確認すること

1. **URL の大文字と小文字**：`/dataviewer` と `/DataViewer` のどちらで開いても、画面と保存が動く（タスク 4、5）。
2. **下の階層を直接開く・再読み込みする**：`/DataViewer/sales/orders` でも画像と API の URL が正しい（タスク 5）。
3. **データの置き場所に書き込めない**：起動時に、場所と対処が分かるメッセージを出して止まる（タスク 2）。
4. **利用許可のない人への情報漏れ**：システム名も返さない（タスク 4）。
5. **サーバーにつながらない**：白い画面にせず、再試行できる画面を出す（タスク 6）。

## ファイル構成

```
global.json, Directory.Build.props, Directory.Packages.props, DataViewer.slnx, .gitignore, README.md
src/DataViewer.Core/
  Identity/UserIdNormalizer.cs          ログイン結果を共通のユーザー ID に変換
  Identity/AuthenticationSettings.cs    認証方式と変換規則
  Settings/ISettingsStore.cs            設定の読み書き
  Settings/SystemSettings.cs            システム名、機密表示
  Access/IAccessEvaluator.cs            システムの利用許可の判定
src/DataViewer.Infrastructure/
  Storage/StorageOptions.cs             保存先の種類と場所
  Storage/DataDirectoryResolver.cs      データの置き場所の決定
  Storage/AppDbContext.cs, Migrations/  SQLite
  Storage/EfSettingsStore.cs            版番号付きの保存と履歴
src/DataViewer.Server/
  Program.cs                            組み立てだけを行う
  Hosting/StorageStartup.cs             データの置き場所、DB、鍵の準備
  Hosting/SpaIndexRenderer.cs, SpaEndpoints.cs  画面の配信
  Authentication/AuthenticationStartup.cs, DevelopmentAuthenticationHandler.cs
  Access/BootstrapAdminAccessEvaluator.cs, AccessGateMiddleware.cs
  Api/SessionEndpoints.cs, SystemSettingsEndpoints.cs, AntiforgeryFilter.cs
  Properties/PublishProfiles/IIS-WebDeploy.pubxml
src/DataViewer.Client/src/
  app/basePath.ts, App.tsx, Layout.tsx, SessionProvider.tsx, StatusPage.tsx, HomePage.tsx
  api/client.ts
  styles/tokens.css, base.css, layout.css
scripts/iis/Setup-DataViewerSite.ps1    IIS 側の準備
docs/deployment/iis.md                  IIS への発行手順
tests/DataViewer.Core.Tests/, tests/DataViewer.Integration.Tests/, tests/DataViewer.E2E/
```

---

### Task 1: 開発環境とリポジトリ

**ファイル:** 作成：`.gitignore`、`global.json`、`Directory.Build.props`、`Directory.Packages.props`、`DataViewer.slnx`、`README.md`、上記 5 プロジェクトの `.csproj`、`src/DataViewer.Server/Program.cs`。テスト：`tests/DataViewer.Integration.Tests/HealthTests.cs`

**受け渡し:**
- 提供：`GET /api/health` は、認証なしで 200 と `{"status":"ok"}`。`public partial class Program`（テストから使う）

- [ ] **手順 1：.NET 11 SDK を入れる。** [公式の配布ページ](https://dotnet.microsoft.com/download/dotnet/11.0)の macOS 用インストーラーを使う。管理者パスワードが必要なため、利用者に実行してもらう。既存の 10.0.400 は残す。

確認：`dotnet --list-sdks` に `11.0.101` 以降の 11.0 系と `10.0.400` が出る。

- [ ] **手順 2：Git を始め、既存の文書を最初のコミットにする。** `.gitignore` には `bin/`、`obj/`、`node_modules/`、`dist/`、`App_Data/`、`*.pubxml.user`、`*.local.json`、`.DS_Store`、`playwright-report/`、`test-results/` を入れる。

```bash
git init -b main && git add .gitignore memo.md docs && git commit -m "docs: 設計書と段階1のプランを追加"
git switch -c feature/stage1-foundation
```

- [ ] **手順 3：プロジェクトを作る。** `global.json` は `11.0.101`、`rollForward: latestFeature`。パッケージの版は `Directory.Packages.props` で一括管理する。参照の向きは Server → Infrastructure → Core。

- [ ] **手順 4：失敗するテストを書く**

```csharp
[Fact]
public async Task Health_は認証なしで応答する()
{
    using var factory = new WebApplicationFactory<Program>();
    var response = await factory.CreateClient().GetAsync("/api/health", TestContext.Current.CancellationToken);
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
}
```

- [ ] **手順 5：** `dotnet test` で 404 により失敗することを確認し、エンドポイントを実装して成功させる。
- [ ] **手順 6：コミット** `chore: ソリューションを作成`

---

### Task 2: データの置き場所と設定の保存

**ファイル:** 作成：`Core/Settings/*`、`Infrastructure/Storage/*`、`Server/Hosting/StorageStartup.cs`。テスト：`Core.Tests/DataDirectoryResolverTests.cs`、`Integration.Tests/SettingsStoreTests.cs`、`Integration.Tests/StorageStartupTests.cs`

**受け渡し:**

```csharp
// Core
public sealed record SystemSettings(string SystemName = "データビュアー", bool ShowConfidential = true, string ConfidentialText = "Confidential")
{ public const string Key = "system"; }
public sealed record StoredSetting<T>(T Value, int Version);
public sealed class SettingsConflictException(string key) : Exception;
public interface ISettingsStore
{
    Task<StoredSetting<T>?> GetAsync<T>(string key, CancellationToken ct) where T : class;
    // expectedVersion は新規なら 0。戻り値は新しい版番号
    Task<int> SaveAsync<T>(string key, T value, int expectedVersion, string changedBy, CancellationToken ct) where T : class;
}
// Infrastructure
public enum StorageProvider { Sqlite, SqlServer }
public sealed class StorageOptions { public StorageProvider Provider { get; set; } public string? DataDirectory { get; set; } }
public static class DataDirectoryResolver
{
    public static string Resolve(StorageOptions options, string contentRoot, bool isWindows, string? programData, bool isAppService);
}
```

- [ ] **手順 1：`Resolve` のテストを書く**

| 入力 | 期待 |
|---|---|
| 未指定、Windows、contentRoot `C:\inetpub\wwwroot\DataViewer` | `C:\ProgramData\DataViewer\DataViewer` |
| 未指定、Windows 以外 | `{contentRoot}/App_Data` |
| 絶対パスを指定 | 指定どおり |
| 相対パスを指定 | `InvalidOperationException`。文言に `Storage:DataDirectory` を含む |
| `\\server\share` を指定 | `InvalidOperationException`。文言に「ネットワーク共有」を含む |
| App Service で `Sqlite` | `InvalidOperationException`。文言に「App Service では SQLite を使えません」を含む |
| `SqlServer` | `NotSupportedException`。文言に「まだ対応していません」を含む |

Windows のパスは Mac のテストでも判定できるよう、`Path` ではなく文字列で組み立てる。App Service かどうかは環境変数 `WEBSITE_SITE_NAME` の有無で決める。

- [ ] **手順 2：** 失敗を確認し、実装して成功させる。
- [ ] **手順 3：保存のテストを書く**（一時フォルダーの実物の SQLite を使う）

```csharp
[Fact] public async Task 保存した値と版番号を読める()          // 0 → 1、値が一致
[Fact] public async Task 古い版番号では保存できない()          // 版 1 で 2 回保存 → 2 回目は SettingsConflictException、値は 1 回目のまま
[Fact] public async Task 同時の新規保存は片方だけ成功する()    // expectedVersion 0 を 2 本並行 → 成功 1、SettingsConflictException 1
[Fact] public async Task 保存すると履歴が残る()                // ConfigHistory に EntityType "AppSetting"、版 1、ChangedBy
```

- [ ] **手順 4：** 詳細設計 2 章の `AppSetting` と `ConfigHistory` だけを作る（ほかの表は使う段階で追加）。保存と履歴は同じトランザクションにする。WAL、書き込み待ち 5 秒。
- [ ] **手順 5：起動時の準備をテストする**

```csharp
[Fact] public void 置き場所に書き込めないと理由を示して止まる()
// 置き場所の親を通常のファイルにして起動 → InvalidOperationException。文言にそのパスと「書き込み」を含む
```

- [ ] **手順 6：`StorageStartup.Prepare(WebApplicationBuilder builder) : string` を実装する。** 順に、場所の決定、フォルダー作成と書き込み確認、`{data}/appsettings.local.json` の読み込み（最も優先）、`{data}/dataviewer.db` のマイグレーション、Data Protection の鍵を `{data}/keys` に保存（Windows では DPAPI のマシン単位で保護、アプリ名 `DataViewer`）。戻り値は決定した場所。`Storage:DataDirectory` 自体は `appsettings.json` か環境変数からだけ読む。あわせて、アプリの組み立て前に設定を読む `StorageStartup.ReadStored<T>(string dataDirectory, string key) : T?` を用意する（タスク 3 で認証設定の読み込みに使う）。
- [ ] **手順 7：ログを追加する。** Serilog で `{data}/logs/` に 1 日 1 ファイル、30 日分残す。
- [ ] **手順 8：** `dotnet test` が全件成功。コミット `feat: データの置き場所と設定の保存を追加`

---

### Task 3: 認証とユーザー ID の変換

**ファイル:** 作成：`Core/Identity/*`、`Server/Authentication/*`。テスト：`Core.Tests/UserIdNormalizerTests.cs`、`Integration.Tests/AuthenticationTests.cs`

**受け渡し:**

```csharp
public enum AuthenticationMode { Windows, EntraId, Development }
public enum UserIdCasing { Keep, Upper, Lower }
public sealed record UserIdRule(bool StripDomain = true, bool StripUpnSuffix = false, UserIdCasing Casing = UserIdCasing.Upper);
public sealed record EntraIdSettings(string TenantId, string ClientId, string UserIdClaim = "preferred_username");
public sealed record AuthenticationSettings(AuthenticationMode Mode, UserIdRule UserIdRule, EntraIdSettings? EntraId)
{ public const string Key = "authentication"; }
public static class UserIdNormalizer { public static string Normalize(string raw, UserIdRule rule); }
// Server
public interface ICurrentUser { string UserId { get; } }   // 変換後の ID。未認証なら InvalidOperationException
```

- [ ] **手順 1：変換のテストを書く**

| 入力 | 規則 | 期待 |
|---|---|---|
| `EXAMPLE\u1001` | 既定 | `U1001` |
| `u1001@example.com` | StripUpnSuffix | `U1001` |
| `EXAMPLE\u1001` | StripDomain = false、Keep | `EXAMPLE\u1001` |
| `" u1001 "` | 既定 | `U1001` |
| `""`、`EXAMPLE\` | 既定 | `ArgumentException` |

大文字・小文字の変換はカルチャに依存しない方法を使う。

- [ ] **手順 2：** 失敗を確認し、実装して成功させる。
- [ ] **手順 3：方式の選択のテストを書く**

```csharp
[Fact] public void 設定がなければWindows認証になる()
[Fact] public void サーバーの設定ファイルがDBの設定より優先される()
[Fact] public void 本番で開発用ログインを選ぶと起動しない()     // InvalidOperationException。文言に「Development」を含む
[Fact] public void EntraIdの必須項目がないと起動しない()        // 文言に不足した項目名を含む
[Fact] public async Task 未認証のAPIは転送せず401を返す()       // EntraId を選んでも 302 ではなく 401
```

- [ ] **手順 4：`AuthenticationStartup.Add(WebApplicationBuilder builder, AuthenticationSettings? stored) : AuthenticationSettings` を実装する。** Windows は `Microsoft.AspNetCore.Authentication.Negotiate`、Entra ID は `Microsoft.Identity.Web`、開発用は `Authentication:DevelopmentUserId` の値でログイン済みにする。Entra ID の秘密の値は、設定キー `Authentication:EntraId:ClientSecret` からだけ読み、DB とログに書かない。画面の URL は既定の認証要求、`/api` は 401 とする。
- [ ] **手順 5：** `dotnet test` が全件成功。コミット `feat: 認証方式の切り替えとユーザーIDの変換を追加`

---

### Task 4: 利用許可、セッション、設定の API

**ファイル:** 作成：`Core/Access/IAccessEvaluator.cs`、`Server/Access/*`、`Server/Api/*`。テスト：`Integration.Tests/AccessGateTests.cs`、`SessionTests.cs`、`SystemSettingsApiTests.cs`

**受け渡し:**

```csharp
public sealed record AccessDecision(bool IsAllowed, bool IsAdministrator);
public interface IAccessEvaluator { ValueTask<AccessDecision> EvaluateAsync(string userId, CancellationToken ct); }
```

- `GET /api/session` → `{ userId, displayName, department, systemName, showConfidential, confidentialText, isAdministrator, csrfToken }`
- `GET /api/admin/settings/system` → `{ value: SystemSettings, version }`
- `PUT /api/admin/settings/system`（本文は `{ value, version }`）→ 200 `{ version }`、競合は 409 `code: "settings_conflict"`、入力エラーは 400

段階 1 の `BootstrapAdminAccessEvaluator` は、設定 `Access:BootstrapAdministrators` のユーザー ID だけを許可し、管理者とする。グループによる許可は段階 2 で追加する。`displayName` は段階 2 まで `userId`、`department` は空文字とする。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 許可のない人には理由コードだけを返す()
// GET /api/session → 403、code が "system_access_denied"、本文に "データビュアー" を含まない
[Theory] /* "/api/session", "/api/admin/settings/system", "/api/none" */
public async Task 許可のない人は全APIで403になる(string path)
[Fact] public async Task 許可された人はセッションを取得できる()            // userId "U1001"、systemName "データビュアー"、csrfToken が空でない
[Fact] public async Task 管理者の指定は大文字小文字を区別しない()          // 設定 "u1001"、ログイン U1001 → 200
[Fact] public async Task CSRFトークンなしの保存は400になる()               // code "csrf_invalid"。値は変わらない
[Fact] public async Task システム名を保存すると次のセッションに反映される()
[Fact] public async Task 古い版での保存は409になる()
[Fact] public async Task 空のシステム名は400になる()                       // 前後の空白を除き 1〜100 文字
[Fact] public async Task URLの大文字小文字が変わっても保存できる()
// UsePathBase("/DataViewer")。GET /dataviewer/api/session の Cookie とトークンで PUT /DataViewer/api/admin/settings/system → 200
[Fact] public async Task 例外の詳細を返さない()                            // 500、traceId あり、例外の文言なし
```

- [ ] **手順 2：** 失敗を確認する。
- [ ] **手順 3：実装する。** 順序は、例外処理、認証、利用許可（`/api/health` だけ除外）、認可、エンドポイント。CSRF の Cookie は `Path=/`、`HttpOnly`、`SameSite=Strict`、名前は `.DataViewer.Csrf.` ＋ 小文字にした PathBase の SHA-256 先頭 8 文字。応答は `Cache-Control: no-store`。拒否したアクセスは、ユーザー ID、URL、理由をログに残す（画面で見るための `AccessLog` 表は段階 2）。
- [ ] **手順 4：** `dotnet test` が全件成功。コミット `feat: 利用許可とセッションのAPIを追加`

---

### Task 5: サブフォルダーに対応した画面の配信

**ファイル:** 作成：`Server/Hosting/SpaIndexRenderer.cs`、`SpaEndpoints.cs`、`Client/index.html`、`Client/vite.config.ts`、`Client/src/app/basePath.ts`、`Client/src/api/client.ts`。テスト：`Integration.Tests/SpaHostingTests.cs`、`Client/src/app/basePath.test.ts`、`Client/src/api/client.test.ts`

**受け渡し:**

```csharp
public static class SpaIndexRenderer { public static string Render(string html, PathString pathBase); }
```

```ts
export function getBasePath(baseUri?: string): string;            // "/DataViewer"。直下なら "/"
export class ApiError extends Error { status: number; code?: string; traceId?: string }
export function apiGet<T>(path: string, signal?: AbortSignal): Promise<T>;   // path は "api/session" の形
export function apiSend<T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body: unknown): Promise<T>;
export function setCsrfToken(token: string): void;
```

- [ ] **手順 1：サーバー側のテストを書く**（テスト用の `index.html` を使う）

```csharp
[Theory]
[InlineData("", "<base href=\"/\">")]
[InlineData("/DataViewer", "<base href=\"/DataViewer/\">")]
[InlineData("/社内 表示", "<base href=\"/%E7%A4%BE%E5%86%85%20%E8%A1%A8%E7%A4%BA/\">")]
public void baseを書き込む(string pathBase, string expected)
[Fact] public async Task 下の階層を直接開いても画面を返す()       // /DataViewer/sales/orders → 200 text/html、base は /DataViewer/
[Fact] public async Task 存在しないAPIは画面ではなく404のJSONを返す()
[Fact] public async Task 存在しない画像は画面ではなく404を返す()   // /assets/none.js
[Fact] public async Task 画面はキャッシュせず部品は長期キャッシュする() // index: no-store、assets: immutable
[Fact] public async Task 応答に保護用ヘッダが付く()
// Content-Security-Policy: default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'self'
// X-Content-Type-Options: nosniff
```

- [ ] **手順 2：画面側のテストを書く。** `getBasePath` は `http://h/DataViewer/` → `/DataViewer`、`http://h/` → `/`。`apiGet('api/session')` は `document.baseURI` を基準にした URL を呼ぶ。`apiSend` は `X-CSRF-TOKEN` を付ける。Problem Details は `ApiError` の `code` と `traceId` になる。通信できないときの `status` は 0。
- [ ] **手順 3：** 失敗を確認し、実装する。`index.html` の元の記述は `<base href="/">`、Vite の `base` は `'./'`、開発サーバーは `/api` を `http://localhost:5080` へ中継する。開発時だけ `Hosting:PathBase` でサブフォルダーを再現できるようにする。
- [ ] **手順 4：** `dotnet test` と `npm test -- --run` が全件成功。コミット `feat: サブフォルダーに対応した画面の配信を追加`

---

### Task 6: 共通レイアウトと状態の画面

**ファイル:** 作成：`Client/src/main.tsx`、`app/App.tsx`、`Layout.tsx`、`SessionProvider.tsx`、`StatusPage.tsx`、`HomePage.tsx`、`styles/*.css`。テスト：`Client/src/app/App.test.tsx`

**受け渡し:**

```ts
export interface Session { userId: string; displayName: string; department: string; systemName: string;
  showConfidential: boolean; confidentialText: string; isAdministrator: boolean; csrfToken: string }
export function useSession(): Session;
export interface Crumb { label: string; to?: string }
export function Layout(props: { screenName: string; crumbs: Crumb[]; children: React.ReactNode }): React.JSX.Element;
export function StatusPage(props: { kind: 'denied' | 'notFound' | 'error'; traceId?: string; onRetry?: () => void }): React.JSX.Element;
```

- [ ] **手順 1：** `frontend-design` と `modern-web-guidance` のスキルを読み、画面サンプルの共通レイアウトを基準にする。
- [ ] **手順 2：テストを書く**

```tsx
it('タイトルとヘッダを決まった形で表示する')   // document.title === 'メニュー|データビュアー'、見出し 'データビュアー - メニュー'
it('Confidential の表示を設定で切り替える')
it('フッタにユーザ情報を表示し、空の所属名は「未設定」とする')
it('403 のときは利用できない画面だけを表示する')   // 「このシステムを利用できません」。システム名とメニューがない
it('つながらないときは再試行できる')               // 1 回目 status 0 →「もう一度読み込む」→ 成功して画面を表示
it('存在しない URL では見つからない画面を表示する')
it('サブフォルダーの下でもリンクが正しい')          // basename '/DataViewer' でパンくずのホームが '/DataViewer/'
```

- [ ] **手順 3：** 失敗を確認し、実装する。ヘッダ、パンくず、フッタは固定し、メインだけが伸縮する。長い表示名と所属名は 1 行で省略し、`title` で全文を示す。読み込みが 300 ミリ秒を超えたときだけ読み込み中と表示する。
- [ ] **手順 4：** `npm test -- --run`、`npm run typecheck` が成功。
- [ ] **手順 5：** 実際に起動し、1440×900、1024×600、800×500 で撮影して、画面サンプルとの違い、はみ出し、文字の見やすさ、キーボードのフォーカスを確認して直す。
- [ ] **手順 6：コミット** `feat: 共通レイアウトを追加`

---

### Task 7: Web Deploy での発行

**ファイル:** 作成：`Server/Properties/PublishProfiles/IIS-WebDeploy.pubxml`、`scripts/iis/Setup-DataViewerSite.ps1`、`docs/deployment/iis.md`。変更：`Server/DataViewer.Server.csproj`

- [ ] **手順 1：発行時に画面もビルドする。** `Microsoft.NET.Sdk.Web` の発行処理に、Client で `npm ci` と `npm run build` を行い、`dist` を発行物の `wwwroot` に入れるターゲットを追加する。通常の `dotnet build` と `dotnet test` では実行しない。
- [ ] **手順 2：発行設定を作る**

| 項目 | 値 |
|---|---|
| `WebPublishMethod` | `MSDeploy` |
| `MSDeployPublishMethod` | `WMSVC` |
| `IisSubPath` | 既定 `DataViewer`。発行時に上書き可能 |
| `DeployIisAppPath` | `Default Web Site/$(IisSubPath)` |
| `MSDeployServiceURL`、`UserName` | 空。発行する人が指定 |
| `EnableMSDeployAppOffline` | `true` |
| `SkipExtraFilesOnServer` | `true` |
| `AllowUntrustedCertificate` | `false` |
| `SelfContained` | `false` |

- [ ] **手順 3：サーバー準備のスクリプトを作る。** 引数は `-SubPath`（既定 `DataViewer`、英数字・`-`・`_` のみ）、`-SiteName`（既定 `Default Web Site`）、`-Authentication`（`Windows` / `EntraId`、既定 `Windows`）、`-WhatIf`。何度実行しても同じ結果になるようにし、次を行う。
  1. 管理者権限、Windows 認証の機能、.NET 11 Hosting Bundle を確認し、なければ理由を示して止まる
  2. `DataViewer-{SubPath}` のアプリケーションプール（マネージドコードなし）を作る
  3. `{サイトの物理パス}\{SubPath}` のアプリケーションを作る。同名で別のプールのアプリケーションがあれば、変更せずに止まる
  4. `C:\ProgramData\DataViewer\{SubPath}` を作り、プールの ID にだけ変更の権限を付ける
  5. このアプリケーションに限り、Windows 認証と匿名認証の有効・無効を設定する（`Windows` なら匿名を無効、`EntraId` なら匿名を有効）
- [ ] **手順 4：手順書を書く。** サーバーの準備（Web Deploy、Hosting Bundle、上のスクリプト）、最初の管理者の指定（`appsettings.local.json` の `Access:BootstrapAdministrators`）、Visual Studio と次のコマンドでの発行、別名での 2 つ目の発行、更新と元に戻す方法、よくある失敗（親サイトの `web.config` の引き継ぎ、Hosting Bundle の入れ忘れ、フォルダーの権限不足）を書く。発行は Windows でしか行えないことを最初に示す。

```powershell
dotnet publish src/DataViewer.Server -c Release /p:PublishProfile=IIS-WebDeploy /p:IisSubPath=DataViewer /p:MSDeployServiceURL=<サーバー名> /p:UserName=<ユーザー名> /p:Password=<パスワード>
```

コマンドではパスワードが履歴に残るため、手順書では Visual Studio からの発行を先に案内する。

- [ ] **手順 5：Mac で確認できる範囲を確認する**

```bash
dotnet publish src/DataViewer.Server -c Release -o /tmp/dataviewer-publish
```

確認：`wwwroot/index.html`、`wwwroot/assets/`、`web.config` があり、`App_Data`、`*.db`、`*.local.json` がない。`Hosting:PathBase=/DataViewer` で発行物を起動し、`/DataViewer/` が開く。`/p:IisSubPath=Other` を渡すと `DeployIisAppPath` が `Default Web Site/Other` になる（`dotnet msbuild -getProperty:DeployIisAppPath` で確認）。スクリプトは Docker の PowerShell で構文を検査する。

- [ ] **手順 6：コミット** `feat: IISへのWeb Deploy発行を追加`
- [ ] **手順 7：Windows での確認（利用者の環境が必要）。** スクリプトの実行、発行、Windows 認証での自動ログイン、再発行後も設定が残ること、別名での 2 つ目の発行を確認する。環境がまだなければ未確認として報告し、完了とは扱わない。

---

### Task 8: 通しのテストとレビュー

**ファイル:** 作成：`tests/DataViewer.E2E/package.json`、`playwright.config.ts`、`tests/foundation.spec.ts`。変更：`README.md`

- [ ] **手順 1：通しのテストを書く。** アプリを `Hosting:PathBase=/DataViewer`、開発用ログインで起動し、一時フォルダーをデータの置き場所にする。

```ts
test('許可された人に共通レイアウトが表示される')
test('/dataviewer と /DataViewer のどちらでも開ける')
test('下の階層を再読み込みしても見つからない画面が崩れない')
test('許可のない人には利用できない画面だけが表示される')
test('1024x600 でヘッダとフッタが画面内に収まる')
```

- [ ] **手順 2：** README に、必要なもの、Mac での起動、テスト、発行手順書へのリンクを書く。
- [ ] **手順 3：レビュー 1 回目（設計とコード）。** 基本設計 5.1、9.1〜9.3、9.6、11、詳細設計 2、4、7.1、10、11 章と照合し、`main` との差分のコードと安全性を確認する。指摘を直し、直した箇所にテストを足す。
- [ ] **手順 4：レビュー 2 回目（修正後と画面）。** 1 回目の修正を含めて差分をもう一度確認し、実際の画面の見た目と操作を画面サンプルと比べる。重大な指摘が残る間は、修正とレビューを繰り返す。
- [ ] **手順 5：最終確認。** `dotnet test`、`npm test -- --run`、`npm run typecheck`、`npx playwright test` が全件成功し、`dotnet build` の警告が 0 件であること。コミット `test: 通しのテストを追加`
- [ ] **手順 6：報告する。** できたこと、撮影した画面、残した指摘と理由、Windows で未確認の項目を示す。`main` への取り込みは利用者の確認後に行う。

## この段階で作らないもの

メニュー、設定画面、グループによる利用許可、ユーザー情報の取得は段階 2。検索は段階 3、編集開始の操作は段階 4。SQL Server を設定の保存先にする実装、App Service の発行設定、SQLite の自動バックアップは段階 7。
