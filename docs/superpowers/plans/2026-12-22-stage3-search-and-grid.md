# 段階 3「検索と一覧」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** 管理者が SQL と列を設定すると検索画面ができ、利用者が条件を組み立てて、10 万行を超える表も止まらずに見られる。

**構成:** 検索条件とソートから SQL を組み立てる処理は、DB に接続しない Core の純粋な関数とし、DB ごとの書き方だけを差し替える。続きの行は、暗号化した「最後の行の位置」を渡して取る。一覧グリッドは検索画面を知らない独立部品とし、最初に試作して速さを測ってから本体に使う。

**技術:** 段階 2 の構成に、@tanstack/react-table 9.3.5（列の状態の管理）、@tanstack/react-virtual 3.15.4（見えている行と列だけの描画）を加える。どちらも MIT ライセンス。

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md) 5.3、6、7.1、7.4、9.5、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md) 3.1、3.2、4、5、7.3、7.4、8、11、[画面サンプル](../../dataviewer-overview.html)

## 全体の決まり

[段階 1](2026-12-22-stage1-foundation.md) と [段階 2](2026-12-22-stage2-settings-and-permissions.md) の「全体の決まり」をすべて引き継ぐ。加えて次を守る。

- 値は必ずパラメーターで渡す。列名は定義にあるものだけを受け付け、画面から SQL の断片を受け取らない。
- 上限：条件の深さ 5、条件 100 個、`in` の値 500 個、値の合計 2,000 個。1 回に取る行は 500 まで。無限スクロールの表示は 300,000 行まで。
- 否定の条件には、値が空（NULL）の行も含める。並び順は、どの DB でも「NULL は最後」とする。
- 週は月曜日から始まる。日付の計算は、設定画面「システム」に加える「日付の基準にする地域」（`SystemSettings.TimeZone`、既定 `Asia/Tokyo`）で行う。段階 2 で作った `:today` も同じ基準に揃える。
- 接続先の Oracle は 11g R2 以降とする（利用者の指示。最も多い接続先になる見込み）。どの版でも同じ SQL を使い、12c 以降だけの書き方（`OFFSET … FETCH` など）は使わない。テストは 11g と 23ai の両方の実物で行う。
- 検索画面の問い合わせは、画面ごとの制限時間（既定 30 秒、1〜300 秒）で打ち切る。段階 2 で作った問い合わせの 10 秒は変えない。
- SQL はログに記録し、パラメーターの値は記録しない。接続情報と SQL を、管理者以外への応答に含めない。
- 性能の目標：10 万行の表で、最初の 200 行までのアプリ側の処理（DB の実行時間を除く）が 1 秒以内。スクロール中に操作が止まらない。
- 新しい設定項目は、省略されても読めるように既定値を持たせる。段階 4 と 5 で `edit` と `gantt` を足すため。

## この段階の範囲

| 作らないもの | 作る段階 |
|---|---|
| 編集開始、保存、更新方法の判定、「更新」の設定、編集させない列の適用 | 4 |
| ガントとその設定 | 5 |
| 印刷、Excel、CSV | 6 |
| 旧 XML の取り込み、設定全体の書き出し | 7 |

検索画面には、まだ動かない「編集開始」「出力」「印刷」のボタンを出さない。「編集させない列」は設定だけ保存できるようにし、段階 4 から効くことを画面に書く。

## 設計から変える点

1. **検索画面と、列と行の制限を、設定の共通の表に入れる。** `SearchScreen` と `ScreenRestriction` の表は作らず、`ConfigType.Screen` の 1 文書にまとめる。履歴、復元、重複の検査をそのまま使え、画面と制限の片方だけが古い版に戻ることもない。
2. **検索画面が自分の URL を持つ。** メニューからは検索画面を選んでリンクする。同じ画面を複数のメニューに置いても URL は 1 つになる。
3. **行を一意にする列（`keyColumns`）を `edit` から `source` に移す。** 編集しない画面でも、行の抜けと重複を防ぐために使う。
4. **行の取得では、必要な列名を渡し、その順に値を受け取る。** 管理者が列を変えた直後に、値が別の列に表示されるのを防ぐ。応答の `key` と `version` は、使い始める段階 4 で加える。
5. **`after` は署名ではなく暗号化する。** 見せない列がキーのとき、その値が画面側から読めてしまうため。
6. **日時の比較は、入力の細かさに合わせた範囲とする。** 「10:30 と等しい」は 10:30:00 以上 10:31:00 未満とする。日付だけの場合の決まりと同じ考え方。
7. **文字の「空」には、空文字も含める。** Oracle は空文字と NULL を区別しないため、3 種類の DB で結果を揃える。
8. **大文字と小文字の区別は、接続先の DB の設定に従う。** 無理に揃えると索引が使えず遅くなる。同じ条件でも、SQL Server（通常は区別しない）と Oracle・PostgreSQL（区別する）で結果が違うことを、設定画面に書く。

## 重点的に確認すること

1. **スクロールで行が抜ける・重複する**：NULL、同じ値の並び、日本語、`VARCHAR` と `NVARCHAR` の違い、38 桁の数値を含む列で並べても、全行がちょうど 1 回ずつ出る（タスク 5）。
2. **見せない列の漏れ**：定義、条件、ソート、合計、`after`、選択肢、エラーの文言のどれからも、存在や値が分からない（タスク 6）。
3. **条件を素早く変える**：前の検索の結果が後から届いても、新しい結果に混ざらない。前の問い合わせは DB 側でも止まる（タスク 5、9）。
4. **固定長の文字列（`CHAR`）**：末尾の空白を意識せずに「等しい」「終わる」で検索できる（タスク 4）。
5. **管理者の SQL の末尾にコメントがある・見られる範囲の条件に括弧が余っている**：外側の条件が無効にならない（タスク 3、4）。

## ファイル構成

```
src/DataViewer.Core/
  Queries/SqlTemplate.cs（変更）         DB の種類ごとの検査、{{filter}}、条件の断片
  Queries/SqlStatement.cs               組み立てた SQL と、型付きのパラメーター
  Queries/SqlSyntax.cs                  DB ごとの書き方（SqlServer、Oracle、PostgreSql）
  Screens/ScreenConfig.cs, ScreenValidator.cs   検索画面の定義と検査
  Screens/ScreenView.cs, ScreenViewBuilder.cs   1 人分の、見える列と行の条件
  Screens/FilterCompiler.cs, FilterRange.cs     条件から SQL、日付の範囲
  Screens/ScreenQuery.cs                行・件数・合計の SQL
  Filtering/FilterValidator.cs（変更）   型ごとの検査
src/DataViewer.Infrastructure/
  External/ExternalDatabase.cs（変更）   ScreenDatabase と共用する接続処理、読み取り専用の実行
  External/ScreenDatabase.cs            検索の実行、値の文字列化、列の情報
  Storage/UserViewStore.cs              保存した条件と表示設定
src/DataViewer.Server/Api/
  ScreensApi.cs, ScreenCursor.cs, UserViewsApi.cs, Admin/ScreensApi.cs
src/DataViewer.Client/
  bench/                                グリッドの性能測定用の画面（発行には含めない）
  src/grid/                             Grid, RowSource, layout, cells, keyboard
  src/ui/filter/                        FilterBuilder（admin/shared から移す）, operators, ValueInput
  src/features/search/                  SearchPage, FilterPane, ResultPane, ColumnsMenu, FilterDialogs, LayoutDialog
  src/features/admin/screens/           ScreensPage と 4 つのタブ
tests/DataViewer.Database.Tests/        条件・並び・性能の実物テスト
tests/DataViewer.E2E/                   search.spec.ts, grid-performance.spec.ts
```

---

### Task 1: 先送りした検査の修正

**ファイル:** 変更：`Core/Queries/{SqlTemplate,SqlInput}.cs`、`Core/Access/{UserSourceValidator,GroupValidator,GroupResolver,UserProfileLoader}.cs`、`Infrastructure/External/{ExternalDatabase,SqlDialect と 3 種類}.cs`、`Server/Api/Admin/{ConfigWriter,GroupsApi}.cs`。テスト：`Core.Tests/SqlTemplateTests.cs`、`Integration.Tests/` の該当 API、`Database.Tests/ExternalDatabaseTests.cs`

**受け渡し:**

```csharp
public static SqlTemplate Parse(string sql, DatabaseProvider provider);   // 引数 1 つの形は消す
public static string? Validate(string? sql, DatabaseProvider provider, IReadOnlyCollection<string> allowed, IReadOnlyCollection<string> requiredAny);
```

- 引用とコメントは DB ごとに読み分ける。`[ ]` の引用は SQL Server だけ、`q'…'` は Oracle だけ、`$$` と `e'…\'…'` は PostgreSQL だけ。入れ子のコメントは SQL Server と PostgreSQL だけ。
- 禁止語に全 DB で `REVOKE`、`CALL`、`LOCK` を加える。SQL Server では `SHUTDOWN`、`BACKUP`、`RESTORE`、`DBCC`、`KILL`、`RECONFIGURE`、`DENY`、`USE`、`SET`、`DECLARE`、`WAITFOR`、`PRINT`、`RAISERROR`、`WRITETEXT`、`UPDATETEXT` も禁止する。
- 「`.` の直後なら列名」とみなすのは、`.` の前が名前か閉じた引用符のときだけにする。
- PostgreSQL の問い合わせは、読み取り専用のトランザクションで実行する。SQL Server と Oracle では、`SELECT` から呼んだ関数は表を更新できないため不要。どの DB でも参照専用アカウントを使うことは変わらない。
- ユーザー情報の SQL は `:userId` を必須とする。1 人ずつ判定するグループの SQL は、`:today` 以外を 1 つ以上必須とする。
- ユーザー ID の変換後が空になる入力（`DOMAIN\` など）は、500 ではなく 400 `validation_failed` とする。

- [ ] **手順 1：テストを書く**

```csharp
[Theory]
[InlineData(SqlServer,  "SELECT /* /* */ ' */ 1; DELETE FROM T --'")]
[InlineData(Oracle,     "SELECT /* /* */ 1 FROM T; DELETE FROM T")]
[InlineData(PostgreSql, "SELECT x['a]'] ; DELETE FROM T --']")]
[InlineData(SqlServer,  "SELECT 1.DELETE FROM T")]
[InlineData(SqlServer,  "SELECT 1 SHUTDOWN")]
public void 書き込みや複数の文を見つける(DatabaseProvider provider, string sql)   // SqlTemplateException
[Theory]
[InlineData(SqlServer,  "SELECT [DELETE], t.[a;b] FROM T t")]
[InlineData(SqlServer,  "SELECT t.DELETE FROM T t")]
[InlineData(PostgreSql, "SELECT tags[1] FROM T")]
[InlineData(Oracle,     "SELECT q'[it's; ok]' FROM DUAL")]
public void 正しい SQL は受け付ける(DatabaseProvider provider, string sql)
[Fact] public async Task ユーザー情報の SQL にユーザーIDがなければ保存しない()     // :today だけ → 400、field は items[0].sql
[Fact] public async Task 一人ずつの SQL が今日だけなら保存しない()
[Fact] public async Task ドメインだけのユーザーIDは入力エラーになる()             // "DOMAIN\\" → 400
[Fact] public async Task 検査をすり抜けても書き込めない()   // 実物の PostgreSQL。書き込みを行う関数を呼ぶ → 失敗し、行は変わらない
```

- [ ] **手順 2：** 失敗を確認し、実装する。段階 2 のテストも含めて `dotnet test` が全件成功。
- [ ] **手順 3：** 段階 2 で保存できた SQL が新しい検査に通らない場合、保存済みの設定はそのまま読めて、実行時に理由が「権限の確認」に出ることを確かめる。
- [ ] **手順 4：コミット** `fix: SQL とユーザー ID の検査の抜けを直す`

---

### Task 2: グリッドの試作と計測

本体に進む前に、自作グリッドの作り方が性能目標に届くか確かめる。

**ファイル:** 作成：`Client/src/grid/{Grid.tsx,RowSource.ts,layout.ts,grid.css}`、`Client/bench/{index.html,main.tsx}`、`Client/vite.bench.config.ts`、`E2E/tests/grid-performance.spec.ts`。変更：`Client/package.json`。テスト：`Client/src/grid/RowSource.test.ts`

**受け渡し:**

```ts
export type CellValue = string | null;
export interface RowBlock { rows: CellValue[][]; nextAfter: string | null; hasMore: boolean }
export type LoadBlock = (request: { offset: number; limit: number; after: string | null }, signal: AbortSignal) => Promise<RowBlock>;
export class RowSource {
  constructor(options: { load: LoadBlock; blockSize: number; maxRows: number });
  setRange(first: number, last: number): void;   // 見えている範囲。80 ミリ秒止まってから取りに行く
  setTotal(total: number): void;
  getRow(index: number): CellValue[] | undefined; // 未取得なら undefined
  readonly rowCount: number;                      // 件数が届く前は、分かっている行数 + 続きがあれば 1 単位
  readonly error: unknown;
  retry(): void;
  subscribe(listener: () => void): () => void;
  getVersion(): number;                           // useSyncExternalStore 用
  dispose(): void;                                // 取得中の要求を取り消す
}
export interface GridColumn { name: string; label: string; type: ColumnType; format: string | null; width: number; pinned: boolean; sortable: boolean }
export type ColumnType = 'text' | 'number' | 'date' | 'datetime' | 'boolean';
```

- 1 単位は 200 行。見えている単位の前後 5 単位まで保持し、離れたものから捨てる。各単位の `nextAfter` は、行を捨てた後も残し、戻ったときに `offset` を使わずに取り直す。
- 直前の単位の `nextAfter` があれば `after`、なければ `offset` で取る。
- 行の高さは 30px、前後 10 行を余分に描く。列も見えているものと固定列だけを描く。スクロールのたびに変わるのは行の部品だけとし、React の再描画を表全体に広げない。
- 測定用の画面は、30 列の架空のデータを、1 単位あたり 50 ミリ秒の遅れを付けて返す。専用の `vite.bench.config.ts` で一時フォルダーにビルドし、発行物に含めない。

**合格の基準**（Playwright、製品用のビルド、CPU を 4 分の 1 に落とした状態、10 万行と 30 万行の両方）

| 測るもの | 基準 |
|---|---|
| 10 秒間の連続スクロール中のフレーム間隔（95 パーセンタイル） | 33 ミリ秒以下 |
| 最も長く操作を止めた処理 | 100 ミリ秒以下 |
| 描画しているセルの数 | 2,000 以下 |
| 端から端まで 20 往復した後に増えたメモリ | 30MB 以下 |
| 最終行へ移動してから表示されるまで（データの遅れを除く） | 300 ミリ秒以下 |

- [ ] **手順 1：** `modern-web-guidance` で大量の行の表示とスクロールの指針を読む。
- [ ] **手順 2：テストを書く**

```ts
it('見えている範囲の単位だけを取りに行く')
it('スクロールが止まってから80ミリ秒後に取りに行く')
it('前後5単位を残して捨て、戻ったときは保存した位置から取り直す')
it('離れた位置へ移ったときだけoffsetを使う')
it('同じ単位を同時に2回取りに行かない')
it('破棄した後に届いた結果は無視する')
it('30万行を超える分は行数に含めない')
it('取得に失敗すると理由を持ち、再試行で続きから取る')
```

- [ ] **手順 3：** 失敗を確認し、`RowSource` と `Grid` の表示部分を実装する。
- [ ] **手順 4：** 10 万行と 30 万行で測り、結果をこのプランの末尾の「計測の記録」に書く。
- [ ] **手順 5：** 基準に届かなければ原因を調べて直す。**直しても届かない場合はここで止め、測定結果と代わりの案を示して利用者に相談する。**
- [ ] **手順 6：コミット** `feat: 一覧グリッドの試作と性能測定を追加`

---

### Task 3: 検索画面の定義と検査

**ファイル:** 作成：`Core/Screens/{ScreenConfig,ScreenValidator}.cs`。変更：`Core/Configuration/ConfigDocuments.cs`、`Core/Queries/SqlTemplate.cs`、`Core/Access/{ConfigUsage,PermissionValidator}.cs`、`Core/Menus/{MenuConfig,MenuValidator,MenuTree}.cs`。テスト：`Core.Tests/ScreenValidatorTests.cs`

**受け渡し:**

```csharp
// ConfigType に Screen、MenuLinkType に Screen（Target は検索画面の ID）を加える
public enum SourceMode { Table, Sql }
public enum ColumnType { Text, Number, Date, DateTime, Boolean }
public enum PagingMode { Infinite, Page }
public enum Aggregate { Sum, Avg, Min, Max, Count }
public enum SortDirection { Asc, Desc }
public sealed record ScreenConfig(string Name, string Path, string ConnectionId, ScreenSource Source,
  IReadOnlyList<ScreenColumn> Columns, IReadOnlyList<SortKey> InitialSort, ScreenPaging Paging, bool ShowTotals,
  IReadOnlyList<ScreenRestriction> Restrictions, int SchemaVersion = 1);
public sealed record ScreenSource(SourceMode Mode, string? Schema, string? Table, string WithClause, string Sql,
  int TimeoutSeconds, IReadOnlyList<string> KeyColumns);
public sealed record ScreenColumn(string Name, string Label, ColumnType Type, string? DbType, string? Format, int Width,
  bool Visible, bool Pinned, bool Filterable, bool Sortable, string? FilterExpression, ColumnOptions? Options, Aggregate? Aggregate);
public sealed record ColumnOptions(IReadOnlyList<OptionItem> Items, string? Sql);   // どちらか一方
public sealed record OptionItem(string Value, string Label);
public sealed record SortKey(string Column, SortDirection Direction);
public sealed record ScreenPaging(PagingMode Mode, int PageSize);                    // 1 単位 200 行は固定
public sealed record ScreenRestriction(string GroupId, IReadOnlyList<string> HiddenColumns, IReadOnlyList<string> ReadOnlyColumns, string? RowFilterSql);

// SqlTemplate に加える
public bool HasFilterMarker { get; }                                        // {{filter}} を含む
public string Render(Func<string, string> parameterMarker, string filterSql);
public static SqlTemplate ParseCondition(string condition, DatabaseProvider provider);   // WHERE に入れる断片
```

検査の決まり（文言は画面にそのまま出す）：

- 名前は 1〜100 文字。URL は `MenuPath.Validate` に従い、メニューのページとほかの検索画面のどれとも重ならない。
- 列は 1〜300 個。列名は重複しない（大文字と小文字は区別する）。初期幅は 40〜1,000、1 ページは 10〜500 行。
- `KeyColumns`、`InitialSort`、制限の列名は、定義した列にあるものだけ。初期ソートは並べ替えできる列だけ、5 個まで。
- 書式は、数値が `#,##0`、`0`、`#,##0.00`（小数は 10 桁まで）とその末尾の `%`、日付と日時が `yyyy MM dd M d HH mm ss` と区切り文字の組み合わせだけ。
- `Sum` と `Avg` は数値だけ。`Min` と `Max` は数値、日付、日時だけ。
- `{{filter}}` を使うときは、検索できる全列に `FilterExpression` が必要。使わないときは指定できない。
- `Sql` で使えるパラメーターは `:userId`、`:displayName`、`:department`、`:today`。行の条件も同じ。行の条件は、括弧の数が合い、途中で閉じすぎないこと。`WITH` 句は、先頭の `WITH` を除いた部分だけを受け付ける。
- 接続とグループは存在するものだけ。同じグループの制限は 1 つだけ。

そのほか：

- 接続の削除は、検索画面が使っていれば 409 `in_use`。グループの削除は、列と行の制限で使っていれば同じ。検索画面の削除は、メニューがリンクしていれば同じ。
- 権限の対象に、存在する `Screen:{id}` を許す。検索画面を消すと、その権限も一緒に消す。復元では一緒に戻す（段階 2 のメニューと同じ）。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public void メニューや検索画面と重なる URL は使えない()        // 大文字小文字の違いも重複
[Fact] public void 行の条件で括弧を閉じすぎると受け付けない()         // "1=1) OR (1=1"
[Fact] public void 目印を使うなら検索できる列すべてに内側の列名が要る()
[Theory] public void 列の型に合わない集計と書式を受け付けない(...)
[Fact] public void 知らない列をキーや初期ソートや制限に使えない()
[Fact] public void 使われている接続とグループと検索画面は削除できない()
[Fact] public void 検索画面を消して戻すと権限も戻る()
[Fact] public void 目印は文字列とコメントの中では無視する()
[Fact] public void 項目を省いた古い定義も読める()                     // source と columns だけの JSON
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 検索画面の定義と検査を追加`

---

### Task 4: 検索条件から SQL への変換

**ファイル:** 作成：`Core/Queries/{SqlStatement,SqlSyntax}.cs`、`Core/Screens/{FilterCompiler,FilterRange,ScreenView,ScreenQuery}.cs`、`Infrastructure/External/ScreenDatabase.cs`。変更：`Core/Filtering/FilterValidator.cs`、`ExternalDatabase.cs`、`SqlDialect` と 3 種類。テスト：`Core.Tests/{FilterCompilerTests,FilterRangeTests,ScreenQueryTests}.cs`、`Database.Tests/ScreenFilterTests.cs`

**受け渡し:**

```csharp
public sealed record SqlValue(string Name, object? Value, string? DbType);   // DbType は列の DB 上の型名
public sealed record SqlStatement(string Text, IReadOnlyList<SqlValue> Parameters);
public abstract class SqlSyntax {
  public static SqlSyntax For(DatabaseProvider provider);
  public abstract string Quote(string identifier);           // 中の引用符は 2 つ重ねる
  public abstract string Page(string orderedSql, string offsetMarker, string limitMarker);   // 並べ替え済みの SQL を包む。Oracle は ROWNUM を使う
  public abstract string OrderBy(string expression, SortDirection direction, bool nullable);   // NULL は最後
  public abstract string EscapeLike(string value);           // ESCAPE '\' と組で使う
}
public sealed record ScreenView(string ScreenId, ScreenConfig Config, DatabaseProvider Provider,
  IReadOnlyList<ScreenColumn> Columns, IReadOnlyList<string> RowFilters, IReadOnlyDictionary<string, object?> UserParameters);
public static class FilterValidator {
  public static IReadOnlyList<string> Validate(FilterNode node, IReadOnlyList<ScreenColumn> columns);   // ValidateText は残す
}
public sealed record DateRange(DateTime? From, DateTime? Before);            // From 以上、Before 未満
public static class FilterRange { public static DateRange Of(FilterOperator op, IReadOnlyList<string> values, DateOnly today); }
public sealed class ScreenQuery(ScreenView view, FilterNode filter, DateOnly today) {
  public SqlStatement Rows(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort, int offset, int limit, CursorPosition? after);
  public SqlStatement Count();
  public SqlStatement Totals(IReadOnlyList<string> columns);
}
public sealed record CursorValue(string? Value, string? DbType);
public sealed record CursorPosition(IReadOnlyList<CursorValue> Values);

public sealed record ScreenResultColumn(string Name, string DbType, bool IsNullable, bool IsKey);
public sealed record ScreenResult(IReadOnlyList<ScreenResultColumn> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows);
public interface IScreenDatabase {
  Task<ScreenResult> ExecuteAsync(string connectionId, SqlStatement statement, int timeoutSeconds, bool withKeyInfo, CancellationToken ct);
}
public sealed class QueryTimeoutException(string connectionName) : Exception;   // 時間切れ
public sealed class QueryFailedException(string message) : Exception;           // SQL の誤り。文言は管理者だけに見せる
// 接続の失敗は ExternalDatabaseException のまま
```

- 基本形は詳細設計 5.1 に従い、`q.*` ではなく必要な列だけを引用符付きで選ぶ。管理者の SQL の直後には改行を入れ、末尾の `--` で括弧が消えないようにする。
- 行の条件は、それぞれを括弧と改行で囲み、`AND` でつなぐ。`{{filter}}` を使う定義でも、行の条件と続きの位置は外側に付ける。
- 比較の決まり
  - 日付と日時は、すべて `FilterRange` で「以上・未満」の範囲に直す。細かさは入力の形（`yyyy-MM-dd`、`yyyy-MM-ddTHH:mm`、`…:ss`）で決める。「より大きい」は範囲の終わり以降、「等しくない」は範囲の外か NULL とする。
  - `lastDays` N は、今日を含む過去 N 日。`nextDays` N は、今日を含む今後 N 日。N は 1〜3,650。
  - `between` は両端を含む。大小が逆なら入力エラー。
  - 数値は `decimal` で受け、28 桁を超えたら `SqlDecimal`、`OracleDecimal`、`CAST(@p AS numeric)` を使う。
  - 文字の列で DB の型が文字でないもの（PostgreSQL の `uuid` など）は、文字に変換してから比べる。`CHAR` 型は、末尾の空白を除いてから比べる。
  - 真偽は、`bit` と `boolean` はそのまま、数値の列は 0 以外を「はい」とする。使える比較は `eq`、`isNull`、`isNotNull`。
- パラメーターは列の `DbType` に合わせた型で渡す。SQL Server の `varchar` の列に `nvarchar` を渡すと、並び順の規則が変わり、続きの行が抜けることがあるため。
- 日時の値は `yyyy-MM-ddTHH:mm:ss` に、0 でない端数を足した文字列で返す。時差を持つ型は `SystemSettings.TimeZone` に直す。真偽は `true` / `false`、小数点は常に `.` とする。
- Oracle の接続では、並び順と比較の規則を `BINARY` に揃える（`NLS_SORT`、`NLS_COMP`）。片方だけが言語別の規則になると行が抜けるため。
- 問い合わせの取り消しは DB まで伝える。

- [ ] **手順 1：SQL を文字列で確かめるテストを書く**

```csharp
[Fact] public void 条件がなければ行の条件だけになる()
[Fact] public void 空のグループは無視する()
[Fact] public void 目印の位置に条件を入れ_外側には入れない()          // 条件なしなら 1 = 1
[Fact] public void 複数の行の条件を括弧で囲んでつなぐ()               // (a OR b) AND (c)
[Fact] public void 末尾のコメントで外側の条件が消えない()
[Fact] public void 列名の引用符を無害にする()                         // a"b、a]b
[Theory]
[InlineData("eq",  "2026-12-01",       "2026-12-01T00:00", "2026-12-02T00:00")]
[InlineData("lte", "2026-12-01",       null,               "2026-12-02T00:00")]
[InlineData("gt",  "2026-12-01",       "2026-12-02T00:00", null)]
[InlineData("eq",  "2026-12-01T10:30", "2026-12-01T10:30", "2026-12-01T10:31")]
[InlineData("thisWeek", null, "2026-12-21T00:00", "2026-12-28T00:00")]   // 今日が 2026-12-27（日）
[InlineData("lastDays", "7",  "2026-12-21T00:00", "2026-12-28T00:00")]
public void 日付の範囲を決める(...)
[Fact] public void 値の合計が二千を超えると入力エラーになる()
[Theory] public void 型に合わない比較と値を受け付けない(...)           // number に contains、"abc" など
```

- [ ] **手順 2：実物の DB のテストを書く。** 全型を持つ 12 行の表 `FILTER_CASES`（NULL、空文字、`100%`、`a_b`、`[x]`、日本語、`髙`、`CHAR(10)`、時刻付き、38 桁の数値、負の数を含む）を 3 種類の DB に作る。詳細設計 3.2 の比較をすべて `[Theory]` で並べ、**型ごとに期待する行番号の一覧を書き、3 種類の DB で同じ期待値を使う**。違ってよいのは、大文字と小文字の区別だけとする。

```csharp
[Theory, MemberData(nameof(Cases))] public async Task 全比較と全型で期待した行だけが返る(ColumnType type, FilterOperator op, string[] values, int[] expected)
[Fact] public async Task 全型と全比較の組み合わせを網羅している()     // Cases と、型ごとに使える比較の一覧を突き合わせる
[Fact] public async Task 固定長の文字列を空白なしで検索できる()
[Fact] public async Task 三十八桁の数値を桁落ちなく返す()
[Fact] public async Task 組み込みパラメーターを定義と行の条件の両方で使える()
[Fact] public async Task 取り消すと問い合わせが止まる()               // 1 秒後に取り消し、3 秒以内に終わる
```

- [ ] **手順 3：** 失敗を確認し、実装する。`dotnet test` と、3 種類の実物の DB（1 種類ずつ）が全件成功。
- [ ] **手順 4：コミット** `feat: 検索条件を 3 種類の DB の SQL に変換`

---

### Task 5: 行・件数・合計の取得

**ファイル:** 作成：`Core/Screens/ScreenViewBuilder.cs`、`Server/Api/{ScreensApi,ScreenCursor}.cs`、`Server/Hosting/ApplicationClock.cs`。変更：`ApiProblems.cs`、`Program.cs`、`SystemSettings` と設定画面「システム」、`:today` を作っている箇所。テスト：`Integration.Tests/{ScreensApiTests,ApplicationClockTests}.cs`、`Database.Tests/ScreenPagingTests.cs`、`tests/Shared/FakeScreenDatabase.cs`

**受け渡し:**

```csharp
public sealed record RowsRequest(FilterNode? Filter, IReadOnlyList<SortKey> Sort, IReadOnlyList<string> Columns, int Offset, int Limit, string? After);
public sealed record RowsResponse(IReadOnlyList<IReadOnlyList<string?>> Rows, int Offset, string? NextAfter, bool HasMore);
public sealed record CountRequest(FilterNode? Filter);                 // 応答 { count: long }
public sealed record TotalsRequest(FilterNode? Filter);                // 応答 { totals: { 列名: 値 } }
public static class ScreenViewBuilder {   // このタスクでは制限なしの内容を返す。制限はタスク 6 で加える
  public static ScreenView Build(string screenId, ScreenConfig config, DatabaseProvider provider, UserAccess access, DateOnly today);
}
public sealed class ApplicationClock(IConfigStore store, TimeProvider time) {
  public ValueTask<DateOnly> GetTodayAsync(CancellationToken ct);
  public ValueTask<TimeZoneInfo> GetTimeZoneAsync(CancellationToken ct);
}
public sealed class ScreenCursor(IDataProtectionProvider provider) {
  public string Protect(string userId, string screenId, string queryHash, CursorPosition position);
  public CursorPosition? Unprotect(string userId, string screenId, string queryHash, string text);   // 合わなければ null
}
```

`GET /api/screens/{id}` の応答は `{ id, name, columns, initialSort, paging, showTotals, hasKey, rights }`。`columns` は `name`、`label`、`type`、`format`、`width`、`visible`、`pinned`、`filterable`、`sortable`、`aggregate`、`options`（固定の値、または `"remote"`）だけを含める。SQL の選択肢は `GET /api/screens/{id}/options/{column}` で 1,000 件まで返す。

- 続きの位置の決まり
  - ソートの末尾に `KeyColumns` を加える（すでにあれば加えない）。位置は、最後の行の全ソート列の値とする。画面に出さない列なら、別に取り出して応答から除く。
  - 続きの条件は「先頭から k−1 列が等しく、k 列目が後ろ」を `OR` でつなぐ。昇順・降順が混ざる場合と NULL（最後）を扱う。
  - キーがない定義や、キーに NULL がある行では `nextAfter` を返さず、`offset` で続ける。
  - `queryHash` は、条件、ソート、定義の版番号から作る。合わない `after` は 400 `cursor_invalid` とし、画面は最初から検索し直す。
- `hasMore` は 1 行多く取って決める。合計は 1 つの SQL で求める。SQL Server の整数の合計と平均は、桁あふれと切り捨てを防ぐため `decimal(38, …)` に直してから計算する。
- 要求した列、条件、ソートに、見られない列や知らない列があれば 409 `screen_changed` とする。文言に列名を入れない。
- 権限の `view` がなければ 403 `permission_denied` とし、存在しない ID は 404 とする。
- エラーは、時間切れ 504 `query_timeout`、接続不可 502 `external_unavailable`（文言に接続の名前）、SQL の誤り 500 `query_failed`（文言は問い合わせ番号だけ）。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 閲覧できない人には定義も行も返さない()
[Fact] public async Task 応答に SQL と接続の情報を含めない()
[Fact] public async Task ほかの人や別の条件の位置は使えない()           // 400 cursor_invalid
[Fact] public async Task 時間切れと接続不可と SQL の誤りを区別する()
[Fact] public async Task 接続が切れたら問い合わせを取り消す()
[Fact] public async Task ログに SQL は残り値は残らない()
[Fact] public async Task 今日の日付は設定した地域で決まる()            // UTC 2026-12-21T15:30 → 東京では 12-22。グループの :today も同じ
// 実物の DB
[Theory] public async Task 続きを最後まで読むと全行が一回ずつ出る(string sortColumn, SortDirection direction)
   // 1,000 行。NULL 3 割、同じ値が多い列、日本語、記号、VARCHAR、NVARCHAR、日時の端数、38 桁の数値。1 回 37 行
[Fact] public async Task 途中へ飛んだ後の続きも同じ並びになる()
[Fact] public async Task 整数の合計があふれず平均が切り捨てられない()
[Fact] public async Task 十万行でアプリ側の処理が一秒以内に終わる()     // API 全体の時間 − DB の時間。最初の 200 行
```

- [ ] **手順 2：** 失敗を確認し、実装する。3 種類の実物の DB も全件成功。
- [ ] **手順 3：** 10 万行の結果を「計測の記録」に書く。
- [ ] **手順 4：コミット** `feat: 検索結果の行と件数と合計を返す`

---

### Task 6: 列と行の制限、メニューからのリンク

**ファイル:** 変更：`Core/Screens/ScreenViewBuilder.cs`、`Server/Api/{PagesApi,ScreensApi}.cs`、`Core/Access/UserAccess.cs`、`Core/Menus/MenuTree.cs`。テスト：`Core.Tests/ScreenViewBuilderTests.cs`、`Integration.Tests/{ScreenRestrictionTests,PagesApiTests}.cs`

**受け渡し:**

`ScreenViewBuilder.Build` の形はタスク 5 のまま変えない。

```csharp
// GET /api/routes/resolve?path=&menu= → type は "menu" または "screen"。menu は、たどってきたメニュー項目の ID
```

- 当てはまるグループの制限をすべて合わせる。所属を判定できないグループの制限は、安全のため適用する。設定ファイルの管理者も特別扱いしない。
- 隠した列は `ScreenView.Columns` から除き、以後の処理はすべてこれだけを見る。初期ソートに使われていれば、そこからも除く。キーに使う列を隠した場合は、並べ替えの内部だけで使う。
- すべての列が隠れる人には、403 `permission_denied` を返す。
- 検索画面へのメニューは、メニューと検索画面の両方を閲覧できるときだけ表示する。`target` には検索画面の URL を入れる。
- パンくずは、`menu` が正しければそのメニュー、なければ並び順で最初の、見られるメニューから作る。どのメニューにもない画面は、画面名だけにする。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public void 複数のグループの制限をすべて合わせる()
[Fact] public void 所属を判定できないグループの制限も適用する()
[Fact] public async Task 隠した列を条件やソートや合計や選択肢に指定しても値を得られない()   // すべて 409 か 404 で、存在しない列と同じ応答
[Fact] public async Task 隠したキーの値が続きの位置から読めない()
[Fact] public async Task 行の条件が行と件数と合計のすべてに効く()       // 実物の DB
[Fact] public async Task リンク先を見られないメニューは表示しない()
[Fact] public async Task メニューを隠しても検索画面自体の権限で開ける()
[Fact] public async Task たどってきたメニューのパンくずになる()
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 列と行の制限とメニューからのリンクを追加`

---

### Task 7: 条件と表示設定の保存

**ファイル:** 作成：`Infrastructure/Storage/UserViewStore.cs`、`Server/Api/UserViewsApi.cs`、マイグレーション `UserViews`。変更：`AppDbContext.cs`。テスト：`Integration.Tests/UserViewsApiTests.cs`

**受け渡し:**

```csharp
public sealed record GridLayoutData(IReadOnlyList<LayoutColumn> Columns, IReadOnlyList<SortKey> Sort);   // Columns の並びが表示順
public sealed record LayoutColumn(string Name, bool Visible, int Width);
```

| URL（`/api/screens/{id}` の下） | 内容 |
|---|---|
| `GET /filters`、`POST /filters`、`PUT /filters/{filterId}`、`DELETE /filters/{filterId}` | `{ id, name, filter }` |
| `GET /layouts` | `{ current: GridLayoutData \| null, saved: [{ id, name, layout }] }` |
| `PUT /layouts/current`、`DELETE /layouts/current` | 自動保存とリセット |
| `POST /layouts`、`PUT /layouts/{layoutId}`、`DELETE /layouts/{layoutId}` | 名前付きの設定 |

- 表は詳細設計 2 の `SavedFilter` と `GridLayout`。ユーザー ID は変換後の値を使い、大文字と小文字を区別しない。
- 名前は 1〜100 文字。同じ名前での追加は 409 `name_exists` とし、画面が上書きを確かめてから `PUT` する。1 人 1 画面につき、それぞれ 100 件まで。
- 閲覧できない画面のものと、他人のものは扱えない。検索画面を消しても残し、復元したらまた使えるようにする。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 自分の条件だけが見える()                      // 他人の ID を指定しても 404
[Fact] public async Task 同じ名前なら上書きを確かめる応答になる()
[Fact] public async Task 表示設定は一件だけを上書きしていく()
[Fact] public async Task リセットすると名前付きの設定は残る()
[Fact] public async Task 段階2の DB を更新しても設定が残る()
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 検索条件と一覧の表示設定を保存`

---

### Task 8: グリッド本体

**ファイル:** 変更：`Client/src/grid/*`。作成：`grid/{cells.ts,keyboard.ts,HeaderCell.tsx,TotalsRow.tsx}`。テスト：`grid/{Grid,cells,keyboard}.test.ts(x)`

**受け渡し:**

```ts
export interface GridProps {
  label: string;
  columns: GridColumn[];                        // 表示する列だけ、表示順
  source: RowSource;
  sort: SortKey[];
  onSortChange: (sort: SortKey[]) => void;
  onColumnResize: (name: string, width: number) => void;
  onColumnMove: (name: string, beforeName: string | null) => void;
  optionLabels: Record<string, Map<string, string>>;
  totals?: Record<string, { label: string; state: 'loading' | 'error' | 'ready'; value?: CellValue }>;
}
export interface SortKey { column: string; direction: 'asc' | 'desc' }
export function formatCell(value: CellValue, column: GridColumn): string;   // 桁落ちを防ぐため数値に変換しない
```

- 見出しのクリックで「昇順、降順、なし」を切り替える。Shift を押しながらで複数列にし、順番の番号を出す。
- 列幅は境界のドラッグで変え、ダブルクリックで見えている内容に合わせる。見出しにフォーカスして Alt と左右キーでも変えられる。並び順はドラッグで変え、「列」の一覧のボタンでも変えられる（タスク 10）。
- 幅の変更中は CSS 変数だけを動かし、離したときに `onColumnResize` を呼ぶ。
- セルの操作は詳細設計 8.3 の「選択中」に従う。Home、End、PageUp、PageDown、Ctrl+Home、Ctrl+End も使える。コピーは画面に出ている文字とする。
- 数値は右寄せ、値が空なら何も出さない。長い文字は省略し、選択したセルの全文を `title` で示す。
- 読み込み中の行は灰色の仮表示。取得に失敗した範囲には、理由と「再試行」を出す。
- `role="grid"`、`aria-rowcount`、`aria-rowindex`、`aria-colindex`、`aria-sort`。フォーカスのあるセルは、画面の外へ出ても描画したままにする。

- [ ] **手順 1：テストを書く**

```tsx
it('38桁の数値を桁落ちなく書式どおりに表示する')          // 四捨五入と桁区切りを文字列のまま行う
it('矢印とTabで移動し、Escの後のTabで一覧の外へ出る')
it('Shiftを押しながら見出しを押すと複数列で並べ替える')
it('列幅を変えている間は行を描き直さない')
it('キーボードで列幅を変えられる')
it('取得に失敗した範囲に再試行を出す')
it('読み上げ用の行番号と列番号が、全体の中の位置になる')
it('固定した列は横にスクロールしても残る')
```

- [ ] **手順 2：** 失敗を確認し、実装する。タスク 2 の測定をもう一度行い、基準を満たすことを確かめる。
- [ ] **手順 3：コミット** `feat: 一覧グリッドの並べ替えと列の操作を追加`

---

### Task 9: 検索画面と検索条件

**ファイル:** 作成：`Client/src/features/search/{SearchPage,FilterPane,ResultPane,FilterDialogs}.tsx`、`useSearch.ts`、`filterFile.ts`、`src/ui/filter/{operators.ts,ValueInput.tsx}`、`src/styles/search.css`。移動：`admin/shared/FilterBuilder.tsx` → `ui/filter/`。変更：`features/menu/{MenuPage,MenuButton}.tsx`。テスト：`features/search/*.test.tsx`、`ui/filter/*.test.tsx`

**受け渡し:**

```ts
export function operatorsFor(type: ColumnType): FilterOperator[];
// FilterBuilder の columns に type と options を加える。type を省けば今と同じ「文字」
export interface FilterFile { app: 'DataViewer'; kind: 'filter'; schemaVersion: 1; screenName: string; name: string; filter: FilterGroup }
export function readFilterFile(text: string, columns: SearchColumn[]): { filter: FilterGroup; missing: FilterCondition[] };   // 形が違えば例外
```

- 画面は、上に検索条件、下に結果を置く。境界のドラッグと上下キーで高さを変えられ、条件は折りたためる。画面全体はスクロールさせず、それぞれの中でスクロールする。
- 検索画面は `React.lazy` で分け、メニューだけを使う人には読み込ませない。
- 開いたときは、条件なし・保存済みの並び順で検索する。行、件数、合計は同時に始め、行を先に表示する。
- 条件を直しただけでは検索しない。「検索」か、値の欄での Enter で検索する。変更後まだ検索していないことを、ボタンの横に示す。
- 値の欄は型に合わせる。日付は `type="date"`、日時は `datetime-local`、数値は `inputmode="decimal"`、選択肢がある列は選択、真偽は「はい・いいえ」。「いずれか」には Excel の 1 列を貼り付けられる。全角の数字は半角に直す。
- 件数は「12,345 件」。届くまでは「件数を計算中」。30 万行を超えたら、件数はそのまま示し、「先頭の 300,000 行まで表示します。条件を絞ってください。」と案内する。
- 合計の計算中は「計算中」、失敗したら「計算できませんでした」と「再試行」を出す。一覧の表示は妨げない。
- ページングの画面では、下に「前へ」「次へ」とページ番号の入力を出す。
- 保存した条件や取り込んだ条件に、今はない列があれば、その条件を示して「除いて読み込む」か「やめる」かを選んでもらう。ファイルは 1MB まで。
- 時間切れでは条件を残したまま絞り込みを案内する。`screen_changed` では定義を読み直し、使える条件を残す。

- [ ] **手順 1：** `frontend-design` と `modern-web-guidance`（forms、resizable panes、popover、file input）を読み、画面サンプルを基準にする。
- [ ] **手順 2：テストを書く**

```tsx
it('型ごとの比較と入力欄が出る')
it('条件を入れ子にして検索すると、その条件を送る')
it('行を先に表示し、件数と合計は後から出す')
it('続けて検索すると前の要求を取り消し、遅れて届いた結果を使わない')
it('件数が30万を超えると絞り込みを案内する')
it('同じ名前で保存しようとすると上書きを確かめる')
it('書き出したファイルを取り込むと同じ条件になる')
it('取り込んだ条件にない列があれば、除くかやめるかを選べる')
it('別の種類のファイルや壊れたファイルでは理由を示し、今の条件を残す')
it('時間切れのとき条件を残して案内する')
it('管理者が列を変えたら読み直し、使える条件を残す')
it('ページングの画面では前後のページへ移れる')
it('変換中のEnterでは検索しない')
it('グループの条件の設定画面は今までどおり動く')
```

- [ ] **手順 3：** 失敗を確認し、実装する。
- [ ] **手順 4：** 実際に起動し、1440×900 と 1024×600 で撮影して画面サンプルと比べる。条件 0 個、1 個、20 個、結果 0 件、読み込み中、失敗も確かめる。
- [ ] **手順 5：コミット** `feat: 検索画面と検索条件を追加`

---

### Task 10: 列の調整と表示設定

**ファイル:** 作成：`Client/src/features/search/{ColumnsMenu,LayoutDialog}.tsx`、`useLayout.ts`、`mergeLayout.ts`。テスト：`features/search/{layout,ColumnsMenu}.test.tsx`

**受け渡し:**

```ts
export function mergeLayout(columns: SearchColumn[], saved: GridLayoutData | null): GridLayoutData;
```

- `mergeLayout` は、保存後に増えた列を定義の並びで直前にある列の後ろに入れ、なくなった列を除く。固定した列は常に左に置く。
- 「列」のボタンから、表示の切り替え、上下の移動、名前を付けて保存、呼び出し、削除、「初期状態に戻す」を行う。最後の 1 列は隠せない。
- 変更の 1 秒後に自動保存する。画面を離れるときは待たずに保存する。失敗しても操作は止めず、「表示設定を保存できませんでした」と知らせる。
- 列を表示に変えたときは、その列を含めて取り直し、スクロール位置を保つ。

- [ ] **手順 1：テストを書く**

```tsx
it('増えた列は隣の列の後ろに入り、なくなった列は消える')
it('続けて変更しても、最後の変更から1秒後に1回だけ保存する')
it('画面を離れるときは待たずに保存する')
it('初期状態に戻しても、名前付きの設定は残る')
it('最後の1列は隠せない')
it('列を表示に変えてもスクロール位置が変わらない')
it('ボタンだけで列を並べ替えられる')
```

- [ ] **手順 2：** 失敗を確認し、実装する。2 つの大きさで撮影して直す。
- [ ] **手順 3：コミット** `feat: 列の調整と表示設定の保存を追加`

---

### Task 11: 検索画面の設定画面

**ファイル:** 作成：`Server/Api/Admin/ScreensApi.cs`、`Client/src/features/admin/screens/{ScreensPage,SourceTab,ColumnsTab,ListTab,RestrictionsTab,PreviewPanel}.tsx`、`mergeColumns.ts`、`src/ui/Tabs.tsx`。変更：`AdminLayout.tsx`、`MenuEditor.tsx`、`PermissionsPage.tsx`、`describe.ts`。テスト：`Integration.Tests/AdminScreensApiTests.cs`、`features/admin/screens/*.test.tsx`

**受け渡し:**

```csharp
// POST /api/admin/screens/preview   入力 ScreenConfig、応答：
public sealed record PreviewColumn(string Name, string DbType, ColumnType Type, bool IsSupported, bool Sortable, bool Filterable);
public sealed record ScreenPreview(IReadOnlyList<PreviewColumn> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows,
  IReadOnlyList<string> SuggestedKeyColumns, IReadOnlyList<string> Warnings, string Sql, long ElapsedMilliseconds);
// GET /api/admin/connections/{id}/tables?search=   応答 [{ schema, name, isView }]、200 件まで
```

- 左に検索画面の一覧、右に「検索の定義」「列」「一覧」「列と行の制限」の 4 つのタブを置く。入力エラーのあるタブには印を付ける。
- 「試し実行」は最大 50 行を取り、列の追加・削除・型の変化を示してから反映する。すでに直した表示名や幅は残す。実行した SQL と時間も示す。値は管理者本人のもので実行し、行の制限は適用しない。
- 型の判定は、文字、数値、日付、日時、真偽に分ける。`CLOB`、`text`、`ntext`、`nvarchar(max)`、`xml`、`json` は表示だけ、画像などのバイナリは「表示できない列」とする。Oracle の `DATE` は時刻を持つため「日時」とし、管理者が「日付」に変えられる。
- キーの候補は、DB の主キーがすべて結果に含まれるときに示す。
- 警告：キーがない、キーが 50 行の中で重複または空、SQL に並べ替えがある、列名の重複、5 秒以上かかった。
- 保存のとき、サーバーが定義を 1 回実行して確かめる。SQL の誤りなら保存しない。接続できないときだけ 409 `definition_unchecked` を返し、確認の後に `?unchecked=true` で保存できる。
- メニューの設定にリンク先「検索画面」を加える。権限の割り当てには検索画面ごとの行を出し、6 つの権限を設定できるようにする。編集、追加、削除、出力、印刷は、使える段階を注記する。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 管理者でなければ試し実行も表の一覧も使えない()
[Fact] public async Task 誤った SQL は理由を示して保存しない()
[Fact] public async Task 接続できないときは確認してから保存できる()
[Fact] public async Task 主キーを候補に示しなければ警告する()           // 実物の DB
[Fact] public async Task 扱えない型の列を区別する()                      // 実物の DB
[Fact] public async Task 引用符や空白を含む表の名前でも検索できる()       // 実物の DB
```

```tsx
it('試し実行で増えた列だけを加え、直した表示名は残す')
it('入力エラーのあるタブに印を付け、最初の誤りを開く')
it('SQLと表の指定を切り替えても、書いたSQLは消えない')
it('キーがないとき、行が抜けるおそれを示す')
it('グループごとに見せない列と行の範囲を設定できる')
it('メニューのリンク先に検索画面を選べる')
it('検索画面ごとに権限を設定できる')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：** 4 つのタブを 2 つの大きさで撮影し、列が 1 個と 100 個の場合も確かめて直す。
- [ ] **手順 4：コミット** `feat: 検索画面の設定画面を追加`

---

### Task 12: 通しのテストとレビュー

**ファイル:** 作成：`E2E/tests/search.spec.ts`、`E2E/externalDatabase.mjs`（PostgreSQL のコンテナーに架空の受注 10 万行を作る）。変更：`playwright.config.ts`、`README.md`、`docs/deployment/iis.md`、詳細設計 2・3・4・5

- [ ] **手順 1：通しのテストを書く。** `DOCKER_HOST` がなければ理由を示してスキップする。最終確認では必ず実行する。

```ts
test('管理者が接続から検索画面とメニューまでを画面だけで作り、利用者が検索できる')
test('10万行を最後までスクロールし、並べ替えても行が抜けない')
test('検索を押してから最初の行が出るまで、DBの時間を除いて1秒以内')
test('条件を保存し、書き出し、別の利用者が取り込める')
test('列の調整が、開き直しても残る')
test('派遣社員には、隠した列と範囲外の行が見えない')
test('サブフォルダーに置いても検索画面を直接開ける')
```

- [ ] **手順 2：** README、発行手順書（参照専用アカウントの作り方、段階 2 からの更新）、詳細設計を「設計から変える点」に合わせる。
- [ ] **手順 3：レビュー 1 回目（別の担当）。** 「重点的に確認すること」、SQL の組み立ての安全、列と行の制限の抜け道、行の抜けと重複を中心に確認する。指摘は、失敗するテストを先に書いて直す。
- [ ] **手順 4：レビュー 2 回目。** 修正分を読み直し、実際の画面の見た目と操作を確認する。重大な指摘が残る間は繰り返す。
- [ ] **手順 5：最終確認。** `dotnet test`、3 種類の実物の DB のテスト、`npm test -- --run`、`npm run typecheck`、`npx playwright test`、グリッドの性能測定、段階 2 の DB からの更新、発行がすべて成功し、警告が 0 件であること。発行物に `bench/` が含まれないこと。
- [ ] **手順 6：報告する。** `main` への取り込みは利用者の確認後に行う。

---

## 計測の記録

2026-12-22、タスク 2 の試作で計測（CPU を 4 分の 1 に落とした Chrome）。再計測は `tests/DataViewer.E2E` で `npm run performance`。

| 項目 | 基準 | 10 万行 | 30 万行 |
|---|---|---|---|
| フレーム間隔（95 パーセンタイル） | 33 ミリ秒以下 | 16.8 ミリ秒 | 16.8 ミリ秒 |
| 最も長く止めた処理 | 100 ミリ秒以下 | 50 ミリ秒未満（記録なし） | 50 ミリ秒未満（記録なし） |
| 描画しているセルの数 | 2,000 以下 | 931 | 931 |
| 20 往復で増えたメモリ | 30MB 以下 | 1MB 未満 | 1MB 未満 |
| 最終行への移動 | 300 ミリ秒以下 | 91 ミリ秒 | 91 ミリ秒 |
| 最初の 200 行（DB の時間を含む） | 1 秒以内 | SQL Server 19 ミリ秒、Oracle 7 ミリ秒、PostgreSQL 8 ミリ秒 | 対象外 |
