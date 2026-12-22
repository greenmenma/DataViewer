# 段階 2「設定とメニュー、権限」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** 管理者が画面から接続、メニュー、グループ、権限を設定でき、利用できる人とメニューの見え方が、その設定どおりに変わる。

**構成:** 設定は種類によらず「版番号と履歴を持つ JSON 文書」として SQLite に保存し、全体をメモリに読み込んで判定する。判定は Core の純粋な関数とし、外部 DB への問い合わせだけを差し替えられるようにする。設定画面は、一般の利用者が読み込まないように分けて配信する。

**技術:** 段階 1 の構成に、Microsoft.Data.SqlClient 8.0.0、Oracle.ManagedDataAccess.Core 23.26.401、Npgsql 11.0.0、Testcontainers（MsSql、Oracle、PostgreSql）4.17.0、Microsoft.Extensions.TimeProvider.Testing（時刻を進めるテスト用）、codemirror 6.0.2、@codemirror/lang-sql 6.10.0 を加える。

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md) 5.2、8、9、11.1、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md) 2、4、7、8.1、[画面サンプル](../../dataviewer-overview.html)

## 全体の決まり

[段階 1 のプラン](2026-12-22-stage1-foundation.md)の「全体の決まり」をすべて引き継ぐ。加えて次を守る。

- コマンドの前に `export DOTNET_ROOT=$HOME/.dotnet-11 PATH=$HOME/.dotnet-11:$PATH` を実行する。
- 権限の判定はサーバーだけで行う。画面側で隠すのは見た目のためとする。
- パスワードは、API の応答、履歴、ログ、例外の文言のどれにも出さない。
- 外部 DB への問い合わせは 10 秒で打ち切る。値は必ずパラメーターで渡す。
- 保存はすべて版番号を付け、違えば 409 `settings_conflict`。入力エラーは 400 `validation_failed` とし、`errors: [{ field, message }]` を付ける。
- 判定結果の保持は 10 分。問い合わせに失敗した結果は 30 秒だけ保持し、復旧後すぐに戻るようにする。

## この段階の範囲

作る設定画面は、システム、接続、メニュー、ユーザー情報、グループ、利用許可、権限の割り当て、権限の確認、履歴と記録の 9 つ。

| 作らないもの | 作る段階 |
|---|---|
| データ検索の設定画面、メニューから検索画面へのリンク | 3 |
| 列と行の制限（詳細設計 7.4） | 3。検索画面がないと確かめられないため |
| 認証、移行・バックアップの設定画面、SQLite の自動バックアップ | 7 |

検索画面の権限の判定（詳細設計 7.3）は、この段階で作ってテストする。割り当て画面には「すべての検索画面」だけを出す。

## 設計から変える点

1. **設定の表をまとめる。** 詳細設計 2 の `AppSetting`、`Connection`、`Route`、`MenuNode`、`UserSource`、`PermissionGroup`、`GroupRule`、`AccessRule`、`PermissionEntry` を、`ConfigDocument` 1 つにする。版番号、履歴、復元、段階 7 の書き出しを、種類ごとに作らずに済む。件数は多くても数百なので、全体をメモリに置ける。
2. **接続テストは保存前にもできる。** `POST /api/admin/connections/test` に入力中の内容を渡す。
3. **判定できないグループの扱いを、メニューと検索画面にも広げる。** 「拒否」に使うグループを判定できないときは拒否とする。基本設計 9.6 は利用許可についてだけ定めているが、同じ考え方に揃える。

## 重点的に確認すること

1. **外部 DB が止まっている**：設定ファイルの管理者は、問い合わせを待たずに設定画面を開ける。ほかの人も、画面が止まらず 10 秒以内に結果が出る（タスク 4）。
2. **自分を締め出す設定**：保存すると自分が設定画面に入れなくなる変更は、確認なしに保存できない（タスク 6）。
3. **保存済みパスワードの持ち出し**：接続先だけを別のサーバーに変え、保存済みのパスワードを送らせることができない（タスク 2）。
4. **危険なリンクと画像**：`javascript:` のリンクは登録できず、SVG 内のスクリプトは動かない（タスク 5）。
5. **権限のない項目の名前の漏れ**：メニュー、パンくず、エラー応答に、見られない項目の名前が出ない（タスク 5）。

## ファイル構成

```
src/DataViewer.Core/
  Configuration/ConfigDocuments.cs, ConfigSnapshot.cs, IConfigStore.cs   設定の型、全体の写し、保存
  Queries/SqlTemplate.cs            :userId の変換と、SELECT 1 文かの検査
  Queries/IExternalDatabase.cs      外部 DB への問い合わせ
  Filtering/FilterNode.cs, FilterEvaluator.cs   条件ツリーと、メモリ上での判定
  Access/GroupResolver.cs           所属グループの決定
  Access/AccessEvaluator.cs         利用許可と管理者
  Access/PermissionEvaluator.cs     メニュー・検索画面の権限と理由
  Menus/MenuPath.cs, MenuTree.cs    URL の規則、ツリー、パンくず
src/DataViewer.Infrastructure/
  Storage/EfConfigStore.cs          ConfigDocument、履歴、更新番号
  External/ExternalDatabase.cs, SqlServerDialect.cs, OracleDialect.cs, PostgreSqlDialect.cs
  External/ConnectionSecrets.cs     パスワードの暗号化
src/DataViewer.Server/
  Access/UserAccessService.cs       ユーザーごとの判定結果の保持
  Access/AccessLogger.cs            拒否の記録
  Api/PagesApi.cs, IconsApi.cs, Admin/*Api.cs
src/DataViewer.Client/src/
  ui/                               Dialog, Field, Tabs, Toast, SqlEditor, TriState, UnsavedGuard
  features/menu/                    MenuPage, MenuButton, icons
  features/admin/                   AdminLayout と、設定画面ごとのフォルダー
tests/DataViewer.Database.Tests/    実物の DB でのテスト（コンテナーが必要）
```

---

### Task 1: 設定の保存の共通化

**ファイル:** 作成：`Core/Configuration/*`、`Infrastructure/Storage/EfConfigStore.cs`、マイグレーション `ConfigDocuments`。変更：`AppDbContext.cs`、`EfSettingsStore.cs`。テスト：`Integration.Tests/ConfigStoreTests.cs`

**受け渡し:**

```csharp
public enum ConfigType { AppSetting, Connection, Menu, UserSource, Group, AccessRules, Permissions }
public abstract record ConfigChange(ConfigType Type, string Id, int ExpectedVersion);
public sealed record SaveConfig(ConfigType Type, string Id, object Value, int ExpectedVersion) : ConfigChange(Type, Id, ExpectedVersion);
public sealed record DeleteConfig(ConfigType Type, string Id, int ExpectedVersion) : ConfigChange(Type, Id, ExpectedVersion);
public sealed class ConfigSnapshot {
  public long Revision { get; }
  public StoredSetting<T>? Find<T>(ConfigType type, string id) where T : class;
  public IReadOnlyDictionary<string, StoredSetting<T>> All<T>(ConfigType type) where T : class;
}
public interface IConfigStore {
  ValueTask<ConfigSnapshot> GetSnapshotAsync(CancellationToken ct);
  Task<ConfigSnapshot> ApplyAsync(IReadOnlyList<ConfigChange> changes, string changedBy, CancellationToken ct);
}
public interface IConfigValidator { IEnumerable<ConfigError> Validate(ConfigSnapshot after); }
public sealed record ConfigError(string Field, string Message);
```

- `ApplyAsync` は、書き込みのロックを取った 1 つのトランザクションで、版番号の確認、変更後の全体に対する検査、保存、履歴の追加を行う。1 件でも失敗したら何も変えない。
- 更新番号（`Revision`）は 1 行の表に持つ。`GetSnapshotAsync` は番号だけを読み、変わっていたときだけ全体を読み直す。IIS の再起動で新旧の処理が重なっても、古い設定を使い続けないため。
- `ConfigHistory` に `Action`（`Save` / `Delete`）を加える。削除の履歴には、削除前の内容を残す。
- `ISettingsStore` は残し、中身を `IConfigStore` に任せる。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 段階1で保存した設定を引き継ぐ()      // 段階 1 の DB を作り、更新後にシステム名と版番号が同じ
[Fact] public async Task 複数の変更は全部成功か全部失敗になる()  // 2 件目の版番号が違う → 1 件目も変わらない
[Fact] public async Task 検査に通らない変更は保存しない()
[Fact] public async Task ほかの処理が保存した変更に気づく()      // store を 2 つ作り、片方で保存 → もう片方の写しが変わる
[Fact] public async Task 変更がなければ同じ写しを返す()          // Assert.Same
[Fact] public async Task 削除すると削除前の内容が履歴に残る()
[Fact] public async Task 同時の保存は片方だけ成功する()
```

- [ ] **手順 2：** 失敗を確認し、実装する。段階 1 のテストも含めて `dotnet test` が全件成功。
- [ ] **手順 3：コミット** `refactor: 設定の保存を共通化`

---

### Task 2: 外部 DB への接続

**ファイル:** 作成：`Core/Queries/*`、`Infrastructure/External/*`、`Server/Api/Admin/ConnectionsApi.cs`、`tests/DataViewer.Database.Tests/`。テスト：`Core.Tests/SqlTemplateTests.cs`、`Integration.Tests/ConnectionsApiTests.cs`、`Database.Tests/ExternalDatabaseTests.cs`

**受け渡し:**

```csharp
public enum DatabaseProvider { SqlServer, Oracle, PostgreSql }
public sealed record ConnectionAccount(string UserName, string? ProtectedPassword);
public sealed record ConnectionConfig(string Name, DatabaseProvider Provider, string Host, int? Port, string Database,
  bool IntegratedSecurity, bool TrustServerCertificate, ConnectionAccount? Read, ConnectionAccount? Write);
public sealed class SqlTemplate {
  public static SqlTemplate Parse(string sql);                  // SELECT 1 文でなければ SqlTemplateException
  public IReadOnlySet<string> ParameterNames { get; }
  public string Render(Func<string, string> parameterMarker);
}
public sealed record QueryResult(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);
public interface IExternalDatabase {
  Task<QueryResult> QueryAsync(string connectionId, SqlTemplate sql, IReadOnlyDictionary<string, object?> parameters, int maxRows, CancellationToken ct);
  Task TestAsync(ConnectionConfig config, CancellationToken ct);
}
public sealed class ExternalDatabaseException : Exception;      // 文言に接続文字列とパスワードを含めない
```

- 省略時のポートは、SQL Server 1433、Oracle 1521、PostgreSQL 5432。Oracle の `Database` はサービス名とする。
- `IntegratedSecurity`（アプリケーションプールの ID で接続）は SQL Server だけ。
- `TrustServerCertificate` の既定は `false`。
- パスワードは Data Protection（用途名 `Connection.Password`）で暗号化する。
- 応答のアカウントは `{ userName, hasPassword }` だけとする。保存時の `password` は、`null` なら今の値を残し、文字があれば置き換える。
- **種類、ホスト、ポート、データベース、ユーザー名のどれかを変えたときは、パスワードの再入力を必須とする。** 接続テストも同じ。
- 使用中の接続の削除を止める検査は、使う側の設定がそろうタスク 6 で加える。

- [ ] **手順 1：`SqlTemplate` のテストを書く**

| 入力 | 期待 |
|---|---|
| `SELECT 1 FROM T WHERE ID = :userId` | `@userId` などへ変換 |
| `SELECT ':userId' FROM T -- :userId` | 変換しない |
| `SELECT /* :userId */ "a:userId", [b:userId]` | 変換しない |
| `SELECT x::text FROM t WHERE id = :userId` | `::text` は残し、`:userId` だけ変換 |
| `SELECT 'it''s :userId', :userId` | 後ろだけ変換 |
| `SELECT $$ :userId $$, q'[ :userId ]'` | 変換しない |
| `WITH a AS (SELECT 1) SELECT * FROM a;` | 受け付け、末尾の `;` を除く |
| `SELECT 1; DELETE FROM T`、`UPDATE T SET A = 1`、`SELECT * INTO B FROM A`、空文字 | `SqlTemplateException` |

- [ ] **手順 2：** 失敗を確認し、実装して成功させる。
- [ ] **手順 3：接続 API のテストを書く**（`IExternalDatabase` は代用品）

```csharp
[Fact] public async Task 応答と履歴にパスワードが出ない()          // 応答、ConfigHistory、SQLite ファイル全体を文字列で検索
[Fact] public async Task パスワードを省略すると今の値を残す()
[Theory] /* host, port, database, userName, provider */
public async Task 接続先を変えたらパスワードの再入力が必要(string field)  // 400、errors[0].field == "read.password"
[Fact] public async Task 接続先を変えたテストに保存済みのパスワードを使わない()
[Fact] public async Task 同じ名前の接続は登録できない()
[Fact] public async Task 接続テストの失敗は理由を返しパスワードを含めない()
```

- [ ] **手順 4：実装する。** `/api/admin/connections` の `GET`、`POST`、`GET/PUT/DELETE /{id}` と、`POST /test`。
- [ ] **手順 5：実物の DB でテストする。** `colima` を起動し、3 種類の DB のコンテナーで、接続テスト、`:userId` を使った問い合わせ、日本語の値、間違ったパスワード、10 秒の打ち切り、行数の上限を確かめる。使うのは `mcr.microsoft.com/mssql/server:2022-latest`、`gvenzl/oracle-free:23-slim-faststart`、`postgres:17-alpine`。取得するイメージは合わせて数 GB で、SQL Server と Oracle は利用条件への同意が必要なため、**始める前に利用者の許可を得る**。SQL Server のイメージは Intel 用なので、`colima` は Rosetta を有効にして起動する。コンテナーが使えないときは、失敗ではなく「未実施」と表示する。

Run: `dotnet test --project tests/DataViewer.Database.Tests`
Expected: 3 種類 × 6 件が成功

- [ ] **手順 6：コミット** `feat: 外部DBへの接続を追加`

---

### Task 3: ユーザー属性とグループの判定

**ファイル:** 作成：`Core/Filtering/*`、`Core/Access/GroupResolver.cs`、`Core/Access/UserAttributes.cs`。テスト：`Core.Tests/FilterEvaluatorTests.cs`、`GroupResolverTests.cs`、`UserAttributesTests.cs`

**受け渡し:**

```csharp
public abstract record FilterNode;
public sealed record FilterGroup(FilterOp Op, IReadOnlyList<FilterNode> Items) : FilterNode;       // And / Or
public sealed record FilterCondition(string Column, FilterOperator Operator, IReadOnlyList<string> Values) : FilterNode;

public sealed record UserSourceConfig(IReadOnlyList<UserSourceItem> Items);
public sealed record UserSourceItem(string ConnectionId, string Sql, IReadOnlyDictionary<string, string> Mapping);  // 列名 → 属性名
public sealed record UserProfile(string UserId, string DisplayName, string Department,
  IReadOnlyDictionary<string, string?> Attributes, bool IsComplete);

public sealed record GroupConfig(string Name, string Description, IReadOnlyList<GroupRule> Rules);
public abstract record GroupRule;
public sealed record SqlPerUserRule(string ConnectionId, string Sql) : GroupRule;
public sealed record SqlListRule(string ConnectionId, string Sql) : GroupRule;
public sealed record AttributeRule(FilterNode Condition) : GroupRule;
public sealed record UserListRule(IReadOnlyList<string> UserIds) : GroupRule;
public sealed record NestedGroupRule(IReadOnlyList<string> GroupIds) : GroupRule;

public enum Membership { NotMember, Member, Unknown }
public sealed record GroupMembership(string GroupId, Membership State, string Reason);
```

- 条件ツリーは詳細設計 3.2 の JSON 形式とし、段階 3 の検索でも同じ型を使う。この段階では文字の比較だけを実装する。大文字と小文字は区別しない。否定の条件には、値がない場合も含める。
- 属性は、上の取得元から順に合わせ、先に見つかった値を使う。必ずある属性は `userId`、`displayName`（なければユーザー ID）、`department`（なければ空）。
- 1 件も見つからない人は、属性がないものとして扱う。複数行が返ったら最初の行を使う。
- 取得に失敗したら `IsComplete = false` とし、属性の条件は `Unknown` にする。
- 複数の規則は、1 つでも `Member` なら `Member`、なければ 1 つでも `Unknown` なら `Unknown`、それ以外は `NotMember`。
- 同じ接続への問い合わせも含め、規則は並行して実行する。

- [ ] **手順 1：テストを書く**

```csharp
[Theory] public void 文字の比較(...)                         // eq ne in contains notContains startsWith notStartsWith endsWith notEndsWith isNull isNotNull
[Fact] public void 値がない属性は否定の条件に当てはまる()
[Fact] public void 空のグループは無視する()
[Fact] public async Task 五つの方法それぞれで所属になる()
[Fact] public async Task どれか一つに当てはまれば所属になる()
[Fact] public async Task ユーザーIDの大文字小文字を区別しない()
[Fact] public async Task 入れ子のグループをたどる()             // 3 段
[Fact] public async Task 問い合わせに失敗すると不明になる()
[Fact] public async Task 失敗してもほかの規則で所属なら所属になる()
[Fact] public async Task 不明なグループを含む入れ子は不明になる()
[Fact] public async Task 上の取得元の値を優先する()
[Fact] public void グループの循環は検査で見つかる()              // A → B → C → A
```

- [ ] **手順 2：** 失敗を確認し、実装して成功させる。
- [ ] **手順 3：コミット** `feat: グループの判定を追加`

---

### Task 4: 利用許可と権限の判定

**ファイル:** 作成：`Core/Access/AccessEvaluator.cs`、`PermissionEvaluator.cs`、`Server/Access/UserAccessService.cs`、`AccessLogger.cs`。変更：`AccessGate.cs`、`SessionApi.cs`、`Program.cs`。削除：`IAccessEvaluator.cs`、`BootstrapAdminAccessEvaluator.cs`。テスト：`Core.Tests/AccessEvaluatorTests.cs`、`PermissionEvaluatorTests.cs`、`Integration.Tests/UserAccessTests.cs`

**受け渡し:**

```csharp
public enum Right { View, Edit, Insert, Delete, Export, Print }
public enum Effect { Allow, Deny }
public enum SubjectType { User, Group }
public sealed record Subject(SubjectType Type, string Id);
public enum ResourceType { Menu, Screen, Admin }
public sealed record Resource(ResourceType Type, string Id) { public const string All = "*"; }
public sealed record AccessRulesConfig(IReadOnlyList<AccessRule> Rules);
public sealed record AccessRule(Subject Subject, Effect Effect);
public sealed record PermissionsConfig(IReadOnlyList<PermissionEntry> Entries);          // 文書の ID は "Menu:{id}" の形
public sealed record PermissionEntry(Subject Subject, Right Right, Effect Effect);

public sealed record Decision(bool IsAllowed, string Reason);
public sealed class UserAccess {                                    // 1 人分の判定結果
  public UserProfile Profile { get; }
  public IReadOnlyList<GroupMembership> Groups { get; }
  public Decision System { get; }
  public Decision Administrator { get; }
  public Decision Can(Resource resource, Right right);
}
public interface IUserAccessService {
  Task<UserAccess> GetAsync(string userId, CancellationToken ct);
  Task<UserAccess> EvaluateFreshAsync(string userId, ConfigSnapshot snapshot, CancellationToken ct);  // 保持しない。確認画面と締め出しの検査で使う
  void Clear();
}
```

- 利用許可は詳細設計 7.1、権限は 7.3 の順序に従う。`Reason` は「グループ「派遣社員」への拒否」のように、設定の名前で示す。
- 上へたどる順は、メニューが「自身 → 親 → … → `Menu:*`」、検索画面が「自身 → `Screen:*`」、設定画面が `Admin:*`。
- 設定ファイルの管理者は、外部 DB に問い合わせる前に許可とする。表示名の取得だけを行い、失敗したらユーザー ID を表示名とする。
- 保持するときのキーは「ユーザー ID と設定の更新番号」とし、設定を保存すれば必ず判定し直す。同じ人の要求が重なったら、問い合わせは 1 回にまとめる。1 つの要求が中止されても、まとめた問い合わせは止めない。
- 拒否は `AccessLog` に残す。同じ人、URL、理由は 10 分に 1 回だけ記録し、90 日で消す。

- [ ] **手順 1：Core のテストを書く**

```csharp
[Fact] public void 設定ファイルの管理者は拒否されていても利用できる()
[Fact] public void 拒否は許可より優先する()
[Fact] public void 拒否に使うグループが不明なら利用を拒否する()
[Fact] public void 許可に使うグループが不明でもほかで許可されていれば利用できる()
[Fact] public void 何も設定がなければ利用を拒否する()
[Fact] public void 詳細設計7_5の三つの例がそのとおりになる()
[Fact] public void 本人への設定はグループより優先する()
[Fact] public void 近い階層の設定が上の階層より優先する()          // 親で拒否、自身で許可 → 許可
[Fact] public void 未設定なら上をたどり最後は拒否する()
[Fact] public void 閲覧が拒否ならほかの権限も拒否する()
[Fact] public void 拒否に使うグループが不明ならその階層で拒否する()
[Fact] public void 理由にどの設定で決まったかが出る()
```

- [ ] **手順 2：** 失敗を確認し、実装して成功させる。
- [ ] **手順 3：保持のテストを書く**

```csharp
[Fact] public async Task 二回目は問い合わせない()
[Fact] public async Task 十分たつと問い合わせ直す()               // FakeTimeProvider
[Fact] public async Task 失敗した結果は三十秒で問い合わせ直す()
[Fact] public async Task 設定を保存するとすぐ反映する()
[Fact] public async Task 同時の要求は一回にまとめ一方の中止に影響されない()
[Fact] public async Task 外部DBが応答しなくても管理者は入れる()      // 応答しない代用品。session が 200 で、表示名はユーザー ID
[Fact] public async Task 拒否したアクセスは一度だけ記録する()
[Fact] public async Task セッションに表示名と所属名が入る()
```

- [ ] **手順 4：** 失敗を確認し、実装する。`dotnet test` が全件成功。
- [ ] **手順 5：コミット** `feat: 利用許可と権限の判定を追加`

---

### Task 5: メニューのサーバー側

**ファイル:** 作成：`Core/Menus/*`、`Server/Api/PagesApi.cs`、`IconsApi.cs`、`Api/Admin/MenusApi.cs`。変更：`SpaEndpoints.cs`（保護用ヘッダの上書き）。テスト：`Core.Tests/MenuPathTests.cs`、`MenuTreeTests.cs`、`Integration.Tests/PagesApiTests.cs`、`MenusApiTests.cs`、`IconsApiTests.cs`

**受け渡し:**

```csharp
public enum MenuLinkType { Page, Url }                 // Page は下位メニューのページ。検索画面は段階 3 で加える
public sealed record MenuConfig(string? ParentId, int SortOrder, string Name, string Description,
  string BackColor, string ForeColor, string IconId, MenuLinkType LinkType, string Target);  // Page なら "/sales"、Url なら URL
public static class MenuPath { public static string Normalize(string path); public static string? Validate(string path); }
```

| API | 応答 |
|---|---|
| `GET /api/routes/resolve?path=/sales` | `{ type: "menu", id, name, crumbs: [{ name, path }] }`。ないときは 404 `page_not_found`、見られないときは 403 `permission_denied`（名前は返さない） |
| `GET /api/menus/{id}`（トップは `root`） | `{ items: [{ id, name, description, backColor, foreColor, icon, linkType, target }] }` |
| `GET /api/icons/{id}` | 登録した画像 |
| `/api/admin/menus` | 全件の `GET`、`POST`、`PUT/DELETE /{id}`、`PUT /{id}/position`（`{ parentId, index, version }`） |
| `/api/admin/icons` | `GET`、`POST`（ファイル）、`DELETE /{id}` |

- URL の規則：`/` で始まる。1 区切りは 1〜50 文字で、`. % ? # \ / : * " < > |`、空白、制御文字を使えない。日本語は使える。全体で 200 文字まで。大文字と小文字は区別せず、重複を認めない。先頭が `admin`、`api`、`print`、`assets`、`signin-oidc` のものは使えない。
- 外部リンクは `http` と `https` だけ。色は `#RRGGBB`。
- 削除すると、下位メニューとその権限も一緒に消す。
- パンくずの途中に見られないメニューがあれば、その項目を省く。
- 画像は PNG と SVG、256KB まで。拡張子ではなく中身で種類を判定する。応答には `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; sandbox` を付ける。使用中の画像は削除できない。
- 組み込みのアイコンは 24 個とし、ID は `builtin:folder` の形にする。登録した画像は `asset:{id}`。

- [ ] **手順 1：テストを書く**

```csharp
[Theory] public void URLの規則(string path, bool isValid)       // 上の規則を 1 つずつ
[Fact] public async Task 見られるメニューだけを返す()
[Fact] public async Task 見られないメニューのURLは403で名前を返さない()
[Fact] public async Task 見られない親の名前はパンくずに出ない()
[Fact] public async Task 大文字小文字の違うURLでも開ける()
[Fact] public async Task 日本語のURLを開ける()
[Theory] /* "javascript:alert(1)", " javascript:alert(1)", "data:text/html,x", "//evil.example" */
public async Task 危険なリンクは登録できない(string url)
[Fact] public async Task 自分の下へは移動できない()
[Fact] public async Task 重複するURLは登録できない()             // "/Sales" と "/sales"
[Fact] public async Task 削除すると下位と権限も消える()
[Fact] public async Task 並べ替えの結果を保つ()
[Fact] public async Task SVGのスクリプトが動かないヘッダが付く()
[Fact] public async Task 画像でないファイルは登録できない()        // HTML を .png で送る
[Fact] public async Task 二五六KBを超える画像は登録できない()
```

- [ ] **手順 2：** 失敗を確認し、実装する。`dotnet test` が全件成功。
- [ ] **手順 3：コミット** `feat: メニューのAPIを追加`

---

### Task 6: 権限まわりの管理 API

**ファイル:** 作成：`Server/Api/Admin/UserSourceApi.cs`、`GroupsApi.cs`、`AccessRulesApi.cs`、`PermissionsApi.cs`、`HistoryApi.cs`。テスト：`Integration.Tests/` に API ごとに 1 ファイル

**受け渡し:**

| API | 内容 |
|---|---|
| `GET/PUT /user-source`、`POST /user-source/preview` | 試し実行は `{ config, userId }` を受け、取得した属性と、取得元ごとの列名・エラーを返す |
| `/groups` の `GET`、`POST`、`GET/PUT/DELETE /{id}` | 使用中なら 409 `in_use` |
| `POST /groups/members/preview` | 入力中の内容で確認する。一覧が取れる規則は所属者を最大 200 人返し、1 人ずつの規則は「一覧にできない」と返す。`userId` を渡すと、その人の判定結果を返す |
| `GET/PUT /access-rules` | システムの利用許可 |
| `GET/PUT /permissions/{resource}` | `Menu:{id}`、`Menu:*`、`Screen:*`、`Admin:*`。引き継いでいる設定も返す |
| `POST /permissions/evaluate` | `{ userId }` を受け、利用可否、管理者か、グループごとの判定、メニューごとの判定を、理由付きで返す |
| `POST /permissions/cache/clear` | すぐに反映 |
| `GET /history?type=&before=`、`GET /history/{id}`、`POST /history/{id}/restore` | 50 件ずつ |
| `GET /access-log?before=` | 拒否したアクセス。50 件ずつ |

（URL はすべて `/api/admin` の下）

- **使用中の検査**：グループ、ユーザー情報が使っている接続と、利用許可、権限、他のグループが使っているグループは削除できない。409 `in_use` と、使っている設定の名前を返す。
- **締め出しの検査**：利用許可、`Admin:*` の権限、グループ、ユーザー情報の保存で、保存後に自分が設定画面に入れなくなるなら、409 `self_lockout` を返す。`?confirmed=true` を付けたときだけ保存する。設定ファイルの管理者は対象外とする。
- 復元も通常の保存と同じ検査を通し、新しい版として保存する。接続を復元したとき、今の接続先と同じなら今のパスワードを残し、違うならパスワードなしにする。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 自分が入れなくなる保存は確認を求める()        // 利用許可、Admin 権限、グループの 3 通り
[Fact] public async Task 確認済みなら保存できる()
[Fact] public async Task 設定ファイルの管理者には確認を求めない()
[Fact] public async Task 使用中の接続は削除できない()                 // ユーザー情報、グループの 2 通り
[Fact] public async Task 使用中のグループは削除できない()             // 利用許可、権限、他のグループの 3 通り
[Fact] public async Task 循環するグループは保存できない()
[Fact] public async Task ないグループや接続を指定すると保存できない()
[Fact] public async Task 所属者は二百人まで返し続きがあると示す()
[Fact] public async Task 権限の確認は実際の判定と一致する()
[Fact] public async Task 以前の版に戻すと新しい版になる()
[Fact] public async Task 削除した設定を復元できる()
[Fact] public async Task 違う接続先への復元ではパスワードが空になる()
[Fact] public async Task 管理者でない人は全ての管理APIで403になる()    // 登録済みの /api/admin の全エンドポイントを列挙して確かめる
```

- [ ] **手順 2：** 失敗を確認し、実装する。`dotnet test` が全件成功。
- [ ] **手順 3：コミット** `feat: 権限まわりの管理APIを追加`

---

### Task 7: 画面部品と設定画面の枠、システム、接続

**ファイル:** 作成：`Client/src/ui/*`、`features/admin/AdminLayout.tsx`、`features/admin/system/`、`features/admin/connections/`。変更：`App.tsx`。テスト：各部品と画面の `*.test.tsx`

**受け渡し:**

```ts
export function Dialog(props: { open: boolean; title: string; onClose: () => void; children: ReactNode; actions: ReactNode }): JSX.Element;
export function Field(props: { label: string; hint?: string; error?: string; required?: boolean; children: ReactElement }): JSX.Element;
export function SqlEditor(props: { value: string; onChange: (v: string) => void; label: string; error?: string }): JSX.Element;
export function useToast(): (message: string) => void;
export function useUnsavedGuard(isDirty: boolean): void;       // 画面移動とタブを閉じる前に確認
export function useVersionedForm<T>(options: { queryKey: string[]; path: string; validate?: (v: T) => FieldErrors }): VersionedForm<T>;
```

- `useVersionedForm` が、読み込み、変更の有無、保存、409 の案内（「最新を読み込む」と「入力を残して閉じる」）、サーバーの入力エラーの割り当てをまとめて受け持つ。以後の設定画面はすべてこれを使う。
- 設定画面は `React.lazy` で分け、左に 9 項目の一覧、右に内容を置く。管理者でない人が開くと「この画面を表示する権限がありません」を出す。
- ログインが切れて 401 になったら、入力を残したまま、再ログインの案内を出す。

- [ ] **手順 1：** `frontend-design` と `modern-web-guidance`（dialog、forms、tabs）を読み、画面サンプルの設定画面を基準にする。
- [ ] **手順 2：テストを書く**

```tsx
it('変更があるときに移動しようとすると確認する')
it('ほかの管理者が先に変更していたら、入力を残したまま知らせる')
it('サーバーの入力エラーを該当する欄に表示し、最初の欄へフォーカスする')
it('保存に成功すると通知し、変更なしの状態に戻る')
it('ダイアログを Esc で閉じると、開いたボタンへフォーカスが戻る')
it('接続先を変えると、パスワードの再入力を求める')
it('接続テストの結果を表示する')
it('システム名を保存すると、ヘッダとタイトルがすぐ変わる')
it('管理者でない人には設定画面を表示しない')
```

- [ ] **手順 3：** 失敗を確認し、実装する。`npm test -- --run` と `npm run typecheck` が成功。
- [ ] **手順 4：** 実際に起動し、1440×900 と 1024×600 で撮影して直す。
- [ ] **手順 5：コミット** `feat: 設定画面の枠と接続の設定を追加`

---

### Task 8: メニュー画面とメニューの設定

**ファイル:** 作成：`Client/src/features/menu/*`、`features/admin/menus/`。削除：`HomePage.tsx`。テスト：`MenuPage.test.tsx`、`MenusAdmin.test.tsx`

- メニュー画面は、横長・角丸のボタンを左上から並べ、幅に応じて折り返す。サンプルの寸法は 232×74px、角丸 14px。長い名前と説明は 2 行で省略し、`title` で全文を示す。
- 外部リンクは別のタブで開き、`rel="noopener noreferrer"` を付ける。外部へ出ることを、アイコンと読み上げで示す。
- 管理者には、トップの最後に「設定」のボタンを出す。
- 設定側は、左にツリー、右に入力欄と実物大の見本を置く。並べ替えはドラッグと「上へ・下へ・中へ・外へ」のボタンの両方でできるようにする。
- 背景色と文字色の対比が 4.5:1 を下回ったら警告する。保存はできる。
- 削除の確認では、一緒に消える下位メニューの数を示す。

- [ ] **手順 1：テストを書く**

```tsx
it('URL に応じたメニューとパンくずを表示する')
it('見られない URL では権限がない画面を表示する')
it('外部リンクは別のタブで開く')
it('管理者にだけ設定のボタンを表示する')
it('ボタン操作で並べ替えと階層の移動ができる')
it('色の対比が足りないと警告する')
it('削除の確認に、一緒に消える数を表示する')
it('入力すると見本がすぐ変わる')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：** 2 つの大きさで撮影し、画面サンプルと比べて直す。メニュー 0 個、1 個、40 個、長い名前も確かめる。
- [ ] **手順 4：コミット** `feat: メニュー画面と設定を追加`

---

### Task 9: 権限まわりの設定画面

**ファイル:** 作成：`Client/src/features/admin/` の `user-source/`、`groups/`、`access/`、`permissions/`、`permission-check/`、`history/`、`FilterBuilder.tsx`。テスト：画面ごとに 1 ファイル

- **ユーザー情報**：取得元ごとに接続、SQL、列と属性の対応を設定する。ユーザー ID を入れて試せる。
- **グループ**：規則を種類から選んで追加する。属性の条件は `FilterBuilder` で作る。段階 3 の検索条件にも使えるよう、列と比較の一覧を外から渡す作りにする。
- **利用許可**：グループとユーザー ID を「許可・拒否」で並べる。誰も許可していないときは、設定ファイルの管理者だけが使えることを示す。
- **権限の割り当て**：左でメニューや「すべての検索画面」を選び、右で相手ごとに「許可・拒否・未設定」を切り替える。未設定の欄には、引き継いだ結果を薄く示す。
- **権限の確認**：ユーザー ID を入れると、結果と理由を文章で示す。保持中の判定結果を破棄する「すぐに反映」もここに置く。
- **履歴と記録**：変更前後を並べて示し、復元できる。拒否したアクセスは別のタブに出す。

- [ ] **手順 1：テストを書く**

```tsx
it('五種類の規則を追加して保存できる')
it('条件を入れ子にでき、五段より深くはできない')
it('使用中のグループを削除しようとすると、使っている場所を表示する')
it('自分が入れなくなる変更では、確認してから保存する')
it('権限の欄をキーボードで切り替えられる')
it('未設定の欄に引き継いだ結果を表示する')
it('権限の確認に理由を表示する')
it('以前の版に戻す前に、変更前後を表示する')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：** 全画面を 2 つの大きさで撮影し、画面サンプルと比べて直す。
- [ ] **手順 4：コミット** `feat: 権限まわりの設定画面を追加`

---

### Task 10: 通しのテストとレビュー

**ファイル:** 作成：`tests/DataViewer.E2E/tests/settings.spec.ts`。変更：`README.md`、`docs/deployment/iis.md`、詳細設計 2 と 4

- [ ] **手順 1：通しのテストを書く**

```ts
test('管理者がグループ、利用許可、メニュー、権限を画面だけで設定できる')
test('設定した人だけにメニューが見え、ほかの人には URL を開いても見えない')
test('利用許可から外すと、次の操作から利用できなくなる')
test('以前の版に戻すと、メニューが元に戻る')
```

- [ ] **手順 2：** README と発行手順書を更新する。手順書には、段階 1 からの更新方法と、暗号化の鍵を失うとパスワードの再入力が必要になることを書く。詳細設計を「設計から変える点」に合わせる。
- [ ] **手順 3：レビュー 1 回目（別の担当）。** 設計 9 章と詳細設計 7 章との一致、権限の抜け道、情報の漏れを中心に確認する。指摘は、失敗するテストを先に書いて直す。
- [ ] **手順 4：レビュー 2 回目。** 修正分を読み直し、実際の画面の見た目と操作を確認する。重大な指摘が残る間は繰り返す。
- [ ] **手順 5：最終確認。** `dotnet test`、実物の DB のテスト、`npm test -- --run`、`npm run typecheck`、`npx playwright test`、段階 1 の DB からの更新、発行がすべて成功し、警告が 0 件であること。
- [ ] **手順 6：報告する。** `main` への取り込みは利用者の確認後に行う。
