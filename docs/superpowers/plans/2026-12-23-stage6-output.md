# 段階 6「出力」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** 検索画面の結果を、今の条件・列・並び順のまま、印刷専用画面で印刷（PDF はブラウザーの印刷画面から保存）でき、全件を Excel と CSV に書き出せる。10 万行でも、サーバーのメモリを使い切らない。

**構成:** 出力は「準備」と「受け取り」の 2 段階にする。準備の要求で、サーバーが外部 DB から行を 1 行ずつ読みながら一時ファイルへ書き、書き終えたら番号を返す。画面はその番号の URL をブラウザーに直接開かせて保存させる（画面のメモリにも載せない）。印刷は、サーバーが上限までの行を取って短い間だけ預かり、新しいタブの印刷専用画面がそれを読んで、用紙に合わせて表を組む。

**技術:** 段階 5 の構成のまま。新しいライブラリは本体に加えない（Excel は `System.IO.Compression` の ZIP で最小の .xlsx を自分で書く。理由は「設計から変える点」2）。テストだけで、書いた .xlsx の正しさを確かめるために `DocumentFormat.OpenXml`（Open XML SDK）を使う。Shift_JIS は .NET の `CodePagesEncodingProvider` を使う。

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md) 5.3、6.3、7.6、8、12、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md) 1（U05）、4.1、7.3、7.4、9、12、[画面サンプル](../../dataviewer-overview.html)（「印刷と出力」、出力と印刷設定のダイアログ、印刷専用画面、システム設定）、[段階 5 のプラン](2026-12-23-stage5-gantt.md)

## 全体の決まり

段階 1〜5 の「全体の決まり」をすべて引き継ぐ。加えて次を守る。

- 出力と印刷は、検索と同じ入力（条件、並び順、列）で、検索と同じ `ScreenQuery` を使う。見せない列は出さず、行の制限は必ず効く（詳細設計 7.4）。並び順の末尾には、検索と同じくキーの列を加える。
- 出力には `export`、印刷には `print` の権限が要る（詳細設計 7.3）。権限がなければ、ボタンを出さず、API も 403 で断る。
- 未保存の変更は、印刷と出力に含めない。未保存の変更があれば、実行の前のダイアログでそのことを知らせる。
- Excel は値を文字・数値・日付の型付きで書き、数式としては書かない。1 シートの上限は見出しを除いて 1,048,575 行。
- CSV は RFC 4180（区切りは `,`、改行は CRLF、`"` `,` 改行を含む値は `"` で囲み、`"` は `""` にする）。文字コードは UTF-8（BOM 付き）が既定で、Shift_JIS も選べる。
- CSV の数式対策は、システム設定で選べる（既定は「しない」）。する場合は、文字の値が `=` `+` `-` `@` で始まるとき、先頭に `'` を付ける。数値の列の負の数は対象外。
- 出力の読み出しは全件を 1 行ずつ処理し、行をまとめてメモリに持たない。出力の要求が切れたら（取り消し、タブを閉じる）、外部 DB の問い合わせも止め、一時ファイルを消す。
- 印刷の上限は、システム設定の「印刷の上限」（既定 5,000 行、100〜20,000）。超えるときは印刷せず、件数と上限を示して絞り込みを促す。
- 印刷の見出しは全ページに繰り返し、システム名、画面名、条件、出力日時、出力者、ページ番号、機密表示（設定で表示するとき）を入れる。用紙は A4・A3 の縦横。
- 預かった出力ファイルと印刷の内容は、作った本人だけが、10 分の間だけ受け取れる。出力ファイルは 1 回受け取ったら消す。
- 新しい設定項目は既定値を持たせ、段階 5 までに保存した設定はそのまま読める。

## この段階の範囲

| 作らないもの | 作る段階 |
|---|---|
| PDF をサーバーで作る | 作らない（ブラウザーの印刷画面で PDF に保存する。基本設計 7.6） |
| 出力の予約・定期実行、メールでの送付 | 作らない |
| 出力と印刷の記録を DB に残す | 作らない（サーバーのログにだけ残す。「設計から変える点」10） |
| 設定の書き出しと取り込み（`/transfer/*`） | 7 |

## 設計から変える点

1. **出力の API を 2 段階にする。** `POST /api/screens/{id}/exports` で全件を一時ファイルに書き終えてから `exportId` を返し、`GET /api/exports/{exportId}` でファイルを受け取る。詳細設計 4.1 の `POST /export` の 1 段階では、途中で失敗したときに壊れたファイルが利用者に渡り、理由も出せない。2 段階なら失敗をダイアログに出せ、受け取りは `<a download>` でブラウザーが直接保存するので、画面のメモリに 10 万行を載せない。
2. **Excel は Open XML SDK を使わず、ZIP に最小の .xlsx（ブック、シート 1 枚、書式）を自分で書く。** 基本設計 4 章の主なライブラリには Open XML SDK を挙げているが、SDK が使う `System.IO.Packaging` は、保存のときに部品（シートの XML）をメモリに展開することがあり、10 万行では数百 MB になるおそれがある。`ZipArchive` の作成モードは、エントリを逐次圧縮して書ける。文字はシートの中に直接書く（共有文字列表を作らない。表を作るには全件の文字をメモリに持つ必要があるため）。ファイルの正しさは、テストで Open XML SDK の検査にかけて確かめる。
3. **値の書き方を決める。** 基本設計は「型と書式を保って」としか書いていないため、次のとおりにする。

   | 型 | Excel | CSV |
   |---|---|---|
   | 数値 | 数値。列の書式（`#,##0` など）を表示形式にする。有効数字が 15 桁を超える値は文字で書く（Excel は 15 桁で丸めるため） | DB の値のまま（桁区切りなし） |
   | 日付 | 日付（シリアル値と `yyyy/mm/dd`、列の書式があればそれ）。1900-03-01 より前は文字で書く（Excel の暦の誤りを避ける） | `yyyy/MM/dd` |
   | 日時 | 日時（シリアル値と `yyyy/mm/dd hh:mm`、列の書式があればそれ） | `yyyy/MM/dd HH:mm:ss` |
   | 真偽 | 文字「はい」「いいえ」（画面と同じ） | 同じ |
   | 文字 | 文字（数式にならない、シートに直接書く文字の型） | そのまま |
   | 選択肢の列 | 表示名の文字（画面と同じ）。DB から取る選択肢は出力の前に 1 回だけ取り、取れなければ値のまま | 同じ |

4. **出力の制限時間は 10 分に固定する。** 画面ごとの制限時間（既定 30 秒）は 1 回の検索のためのもので、全件の読み出しには短い。10 分を過ぎたら打ち切り、ダイアログに理由を出す。
5. **出力ダイアログの「対象の列」は「表示中の列」「すべての列」から選ぶ（画面サンプルどおり）。** 「すべての列」も本人に見える列だけ。並びは表示設定の順で、表示設定で隠した列は画面の定義の順で後ろに付ける。
6. **印刷の条件の文は、画面で作って印刷の内容に入れる。** 列の表示名と選択肢の表示名は画面が持っているため。サーバーは長さ（2,000 文字まで）だけを確かめる。例：「受注日 が 2026/10/01 以上、かつ（顧客名 が 田中 を含む、または 状態 が 未出荷 と等しい）」。
7. **印刷で列を分けるときは、固定した列（`pinned`）を各ページの左に繰り返す。** 分けた列のまとまりは、全行を印刷してから次のまとまりへ進む。分けるときも 60% までは縮めて、ページ数を減らす。
8. **ガントの印刷は、最後の列のまとまりの右側に、用紙の幅の 35% 以上で描く。** 期間は印刷する行の日付の最小〜最大に前後 1 日を加え、1 日の幅はその幅を日数で割って決める（画面の日・週・月の単位は使わない）。見出しは月の目盛りだけにする。
9. **システム設定に「印刷の上限」と「CSV の数式対策」を加える（画面サンプルの「システム」どおり）。** 印刷の上限は `/api/session` でも返し、画面が実行の前に件数と比べられるようにする。
10. **出力と印刷は、サーバーのログにだけ記録する（だれが、どの画面を、何行、どの形式で）。** 設計書は記録の要否を決めていない。データの変更ではないため `DataChangeLog` には入れない。
11. **ダウンロードのファイル名は `{画面名}_{yyyyMMdd_HHmm}.xlsx`（または `.csv`）。** 時刻は「設定」の地域。ファイル名に使えない文字（`\ / : * ? " < > |`）は `_` にし、日本語の名前は `filename*`（RFC 5987）で送る。

## 重点的に確認すること

1. **メモリ**：10 万行 × 30 列の Excel と CSV を書く間、サーバーのメモリが行数に比例して増えない（タスク 2、3、4）。
2. **値の境界**：15 桁を超える数値、指数表記、負の数、NULL、改行・`,`・`"` を含む文字、`=` で始まる文字、Shift_JIS にない文字（絵文字は `?` になる）、1900 年以前の日付、うるう日、日時の秒。ファイルが壊れず、値が変わらない（タスク 3）。
3. **見せない列・行の制限・権限**：`export`・`print` がなければ 403、「すべての列」でも見せない列は出ない、行の制限が効く、他人の `exportId`・`jobId` は開けない、10 分を過ぎると開けない（タスク 4、5）。
4. **取り消し**：出力中にダイアログで取り消すか、タブを閉じると、外部 DB の問い合わせが止まり、一時ファイルが消える。サーバーを再起動しても一時ファイルが残らない（タスク 2、4、8）。
5. **印刷の体裁**：A4・A3 の縦横、見出しの繰り返し、ページ番号、60% までの縮小と列の分割、長い日本語の値の折り返し、ブラウザーの拡大率 125%（タスク 7、8）。

## ファイル構成

```
src/DataViewer.Core/
  Settings/SystemSettings.cs（変更）        PrintLimit、CsvFormulaGuard
  Screens/ScreenQuery.cs（変更）            All(columns, sort)：件数の上限なしで全件を並び順どおりに
  Queries/IScreenDatabase.cs（変更）        StreamAsync：1 行ずつ渡す
  Exporting/ExportColumn.cs（新規）          出力する列（名前、表示名、型、書式、選択肢の表示名）
  Exporting/ExportValues.cs（新規）          値の変換（Excel のシリアル値、15 桁、書式の置き換え、CSV の文字）
  Exporting/CsvExportWriter.cs（新規）       RFC 4180、UTF-8 BOM / Shift_JIS、数式対策
  Exporting/XlsxExportWriter.cs（新規）      ZIP に最小の .xlsx を逐次書く
  Exporting/IExportWriter.cs（新規）
src/DataViewer.Infrastructure/External/
  ScreenDatabase.cs（変更）                 StreamAsync
src/DataViewer.Server/
  Api/ExportsApi.cs（新規）                 POST /screens/{id}/exports、GET /exports/{exportId}
  Api/PrintJobsApi.cs（新規）               POST /screens/{id}/print-jobs、GET /print-jobs/{jobId}
  Api/OutputRequest.cs（新規）              出力と印刷に共通の入力の検査（条件、並び順、列）
  Exporting/ExportStore.cs（新規）          一時ファイルの預かり（本人、10 分、1 回）と掃除
  Exporting/PrintJobStore.cs（新規）        印刷の内容の預かり（本人、10 分）
  Api/SystemSettingsApi.cs・SessionApi.cs（変更）
  Program.cs（変更）                        CodePages の登録、預かりの登録と掃除
src/DataViewer.Client/src/
  features/search/output/OutputMenu.tsx（新規）    ツールバーの「出力▼」「印刷」
  features/search/output/ExportDialog.tsx（新規）  形式、文字コード、対象の列、進み具合と取り消し
  features/search/output/PrintDialog.tsx（新規）   用紙、列幅、ガント
  features/search/output/outputColumns.ts（新規）  対象の列の並び
  ui/filter/describe.ts（新規）                    条件を文にする
  features/print/PrintPage.tsx（新規）             印刷専用画面 /print/:jobId
  features/print/layout.ts（新規）                 用紙の幅、縮小、列の分割
  features/print/PrintGantt.tsx（新規）            印刷用のガント
  features/print/print.css（新規）                 @page、見出しの繰り返し、ページ番号
  features/search/ResultPane.tsx（変更）、app/App.tsx（変更：/print/:jobId）
  features/admin/system/SystemPage.tsx（変更）
```

---

### Task 1: システム設定（印刷の上限、CSV の数式対策）

**ファイル:** 変更：`Core/Settings/SystemSettings.cs`、`Server/Api/SystemSettingsApi.cs`、`Server/Api/SessionApi.cs`、`Client/src/features/admin/system/SystemPage.tsx`、`Client/src/app/SessionProvider.tsx`（型）、`Client/src/test/fakeApi.tsx`（既定の応答）。テスト：`Integration.Tests/SystemSettingsApiTests.cs`、`Integration.Tests/SessionTests.cs`、`Client/src/features/admin/system/SystemPage.test.tsx`

**受け渡し:**

```csharp
public sealed record SystemSettings(
    string SystemName = "データビュアー", bool ShowConfidential = true, string ConfidentialText = "Confidential",
    string TimeZone = DefaultTimeZone, int PrintLimit = 5_000, bool CsvFormulaGuard = false)
{
    public const int MinPrintLimit = 100;
    public const int MaxPrintLimit = 20_000;
}
// /api/session の応答に printLimit を加える
```

- 段階 5 までに保存した設定（2 つの項目がない JSON）は既定値で読む。
- 文言：「印刷の上限は 100〜20,000 行で入力してください。」。画面の項目名は「印刷の上限」（単位「行」、ヒント「これより多い行は印刷できません。絞り込みを促します。」）と「CSV の数式対策」（チェック「`=` などで始まる値を、表計算ソフトで数式として動かないようにする」）。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 印刷の上限とCSVの数式対策を保存して読める()
[Fact] public async Task 印刷の上限が範囲の外なら保存しない()          // 99 と 20,001 で 400、文言を確かめる
[Fact] public async Task 前の段階の設定は既定値で読む()                // 5,000 と false
[Fact] public async Task セッションの応答に印刷の上限を返す()
```

```ts
it('印刷の上限とCSVの数式対策を保存する')                             // 送る値に printLimit と csvFormulaGuard
it('印刷の上限が範囲の外なら理由を出して保存しない')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: システム設定に印刷の上限とCSVの数式対策を加える`

---

### Task 2: 全件を 1 行ずつ読む

**ファイル:** 変更：`Core/Screens/ScreenQuery.cs`、`Core/Queries/IScreenDatabase.cs`、`Infrastructure/External/ScreenDatabase.cs`。テスト：`Core.Tests/Screens/ScreenQueryTests.cs`、`Database.Tests/ScreenStreamTests.cs`（SQL Server、Oracle 23ai、Oracle 11g、PostgreSQL）

**受け渡し:**

```csharp
// ScreenQuery：Rows と同じ列・条件・並び順（キーを足した並び順）で、件数の上限と位置を付けない
public SqlStatement All(IReadOnlyList<string> columns, IReadOnlyList<SortKey> sort);

// IScreenDatabase
/// <summary>行を 1 行ずつ onRow に渡す。行をまとめて持たない。値の形は ExecuteAsync と同じ。</summary>
/// <returns>結果の列。</returns>
Task<IReadOnlyList<ScreenResultColumn>> StreamAsync(
    string connectionId, SqlStatement statement, TimeSpan limit,
    Func<IReadOnlyList<string?>, CancellationToken, ValueTask> onRow, CancellationToken ct);
```

- `limit` は全件を読み終えるまでの時間（出力では 10 分）。超えたら `QueryTimeoutException`。取り消し（`ct`）でも時間切れでも、DB 側の問い合わせを止める（`ScreenDatabase` の `Cancel` の登録と同じ）。
- `onRow` に渡す配列は行ごとに新しく作る（呼ぶ側が持ち続けてもよいように）。`onRow` が例外を投げたら、読むのをやめて問い合わせを止め、その例外をそのまま投げる。
- ログは検索と同じ形で、件数と時間を残す。

- [ ] **手順 1：テストを書く**

```csharp
// Core.Tests
[Fact] public void 全件はRowsと同じ条件と並び順で件数の上限を付けない()   // 4 種類の DB の文で、OFFSET/FETCH/ROWNUM がない

// Database.Tests（4 種類の DB）
[Fact] public async Task 全件を並び順どおりに1行ずつ渡す()                // 10 万行（LARGE_CASES）、1 行目と最後の行、件数
[Fact] public async Task 行の制限と条件が効く()
[Fact] public async Task 読む途中で取り消すとDB側でも止まる()            // onRow の中で取り消し、RunningSql が 0
[Fact] public async Task 渡す側が失敗したら読むのをやめてその例外を投げる()
[Fact] public async Task 読み終わる前に時間切れになったら打ち切る()       // SlowSql、limit 2 秒、QueryTimeoutException
```

- [ ] **手順 2：** 失敗を確認し、実装する。4 種類の DB で通すこと（Oracle 11g は `ORACLE11G` を指定）。
- [ ] **手順 3：コミット** `feat: 出力のために全件を1行ずつ読めるようにする`

---

### Task 3: Excel と CSV の書き出し

**ファイル:** 作成：`Core/Exporting/*`。変更：`Directory.Packages.props`（テストだけの `DocumentFormat.OpenXml`）、`tests/DataViewer.Core.Tests/DataViewer.Core.Tests.csproj`。テスト：`Core.Tests/Exporting/ExportValuesTests.cs`、`CsvExportWriterTests.cs`、`XlsxExportWriterTests.cs`

**受け渡し:**

```csharp
/// <param name="Options">選択肢の値から表示名。なければ null。</param>
public sealed record ExportColumn(string Name, string Label, ColumnType Type, string? Format, IReadOnlyDictionary<string, string>? Options);

public enum ExportFormat { Xlsx, Csv }
public enum CsvEncoding { Utf8Bom, ShiftJis }

public interface IExportWriter : IAsyncDisposable
{
    /// <exception cref="ExportLimitException">Excel の 1 シートの上限（1,048,575 行）を超えた。</exception>
    ValueTask WriteRowAsync(IReadOnlyList<string?> values, CancellationToken ct);
    /// <summary>書き終える。呼ばずに破棄したら、書きかけのまま閉じる（呼ぶ側がファイルを消す）。</summary>
    ValueTask CompleteAsync(CancellationToken ct);
    long RowCount { get; }
}

public static class ExportWriters
{
    public static IExportWriter Create(
        ExportFormat format, Stream output, IReadOnlyList<ExportColumn> columns, CsvEncoding encoding, bool csvFormulaGuard, string sheetName);
}

public static class ExportValues
{
    /// <summary>Excel のシリアル値（1900 年式）。1900-03-01 より前や読めない値は null（文字で書く）。</summary>
    public static double? SerialOf(string value);
    /// <summary>有効数字が 15 桁以内で、Excel の数値として変わらずに書けるか。</summary>
    public static bool FitsExcelNumber(string value);
    /// <summary>画面の書式（yyyy/MM/dd HH:mm、#,##0.00、0.0% など）を Excel の表示形式にする。</summary>
    public static string ExcelFormatOf(ColumnType type, string? format);
    /// <summary>CSV に書く文字（3 の表の「CSV」の列）。数式対策もここで行う。</summary>
    public static string CsvTextOf(ExportColumn column, string? value, bool formulaGuard);
}
```

- .xlsx の中身は `[Content_Types].xml`、`_rels/.rels`、`xl/workbook.xml`、`xl/_rels/workbook.xml.rels`、`xl/styles.xml`、`xl/worksheets/sheet1.xml` の 6 つ。シートは `XmlWriter`（非同期）で `ZipArchive` のエントリへ直接書く。表示形式（書式ごとの `numFmt` と `cellXfs`）は列の一覧から先に決まるので、`styles.xml` は最初に書ける。
- 見出しの行は太字にし、1 行目を固定する（`<pane ySplit="1" state="frozen">`）。列の幅は画面の幅（px）÷ 7 を文字数として書く。
- シート名は画面名（31 文字まで、`[ ] : * ? / \` は `_` にする）。
- 1,048,575 行を超える行を書こうとしたら `ExportLimitException`（文言「Excel の 1 シートに入る 1,048,575 行を超えています。CSV で出力するか、条件を絞ってください。」）。
- CSV の Shift_JIS で表せない文字は `?` にする（ダイアログで前もって知らせる。タスク 6）。

- [ ] **手順 1：テストを書く**

```csharp
// ExportValuesTests
[Theory] public void シリアル値に変える(string value, double? expected)     // 2026-12-23 → 46379、2028-02-29、1900-03-01 → 61、1900-02-28 → null、時刻 12:00 → .5
[Theory] public void Excelの数値として書けるか(string value, bool expected)  // 123456789012345 true、1234567890123456 false、-0.5 true、1E+20 false、0001 false
[Theory] public void 画面の書式をExcelの表示形式にする(ColumnType type, string? format, string expected) // yyyy/MM/dd HH:mm → yyyy/mm/dd hh:mm、#,##0.00 → #,##0.00、null の日付 → yyyy/mm/dd
[Theory] public void CSVの文字にする(...)                                   // 日付 yyyy/MM/dd、日時の秒、真偽 はい・いいえ、選択肢の表示名
[Fact] public void 数式対策は文字の値だけに効く()                            // =SUM → '=SUM、数値の列の -5 はそのまま、対策しない設定ならそのまま

// CsvExportWriterTests
[Fact] public async Task RFC4180のとおりに書く()                            // "a,b"、"a""b"、改行入り、NULL は空、CRLF、見出しは表示名
[Fact] public async Task UTF8はBOMを付ける()
[Fact] public async Task ShiftJISで書き表せない文字は疑問符にする()          // 髙 は残る、絵文字は ?

// XlsxExportWriterTests（Open XML SDK で開いて確かめる）
[Fact] public async Task 書いたファイルはOpenXmlの検査を通る()               // OpenXmlValidator のエラーが 0 件
[Fact] public async Task 型ごとに値を書く()                                  // 数値、15 桁超は文字、日付と日時の表示形式、真偽、選択肢、= で始まる文字が数式にならない
[Fact] public async Task 見出しを太字にして1行目を固定する()
[Fact] public async Task 上限を超えたら例外にする()                          // 上限を小さくできる内部の口を使う
[Fact] public async Task 十万行三十列を書いてもメモリが増え続けない()        // Excel と CSV の両方。書き先は数えるだけの Stream。
                                                                             // 9 万行目で GC.GetTotalMemory(true) − 書き始め < 32MB
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: ExcelとCSVを1行ずつ書き出せるようにする`

---

### Task 4: 出力の API

**ファイル:** 作成：`Server/Api/ExportsApi.cs`、`Server/Api/OutputRequest.cs`、`Server/Exporting/ExportStore.cs`。変更：`Server/Program.cs`、`Server/Api/ScreensApi.cs`（`OutputRequest` の検査を `/rows` と共有する部分）。テスト：`Integration.Tests/ExportsApiTests.cs`

**受け渡し:**

```csharp
/// <param name="Columns">出す列。順番どおりに出す。</param>
public sealed record ExportRequest(
    FilterNode? Filter, IReadOnlyList<SortKey>? Sort, IReadOnlyList<string>? Columns, ExportFormat Format, CsvEncoding Encoding);
public sealed record ExportResponse(string ExportId, long Rows, string FileName);

// POST /api/screens/{id}/exports → 200 ExportResponse（全件を書き終えてから返す）
// GET  /api/exports/{exportId}    → ファイル（Content-Disposition: attachment; filename*=UTF-8''…）。受け取ったら消す

public sealed class ExportStore
{
    public string NewPath();                                             // {DataDirectory}/exports/{guid}.tmp
    public string Add(string userId, string path, string fileName, string contentType); // exportId を返す
    public StoredExport? Take(string userId, string exportId);           // 本人で 10 分以内なら取り出して一覧から外す
    public void Sweep();                                                 // 期限切れのファイルを消す
}
```

- 列・条件・並び順の検査は `/rows` と同じ（見えない列、並べ替えできない列、条件に使えない列は 400）。列は 1 列以上、重複なし。
- 選択肢の表示名：固定の選択肢は設定から、DB から取る選択肢は `/options` と同じ方法で 1 回だけ取る（行の制限の扱いも同じ）。取れなければ値のまま出し、ログに残す。
- 書く途中で失敗したら（時間切れ、接続できない、上限超え、取り消し）一時ファイルを消す。時間切れは 504「出力が 10 分以内に終わりませんでした。条件を絞ってください。」、上限超えは 400（タスク 3 の文言）。
- 掃除：1 分ごとに期限切れを消す（`BackgroundService`）。起動時に `exports` フォルダーの残りをすべて消す。
- ログ：`出力 {UserId} {Screen} {Format} {Rows}行 {Elapsed}ms`（値は残さない）。
- `GET /api/exports/{exportId}` は CSRF の対象外（GET で、本人の番号でしか開けないため）。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 条件と並び順と列のとおりに全件を出力する()        // 偽の DB。CSV の中身を確かめる
[Fact] public async Task 出力の権限がなければ断る()                          // 403
[Fact] public async Task 見せない列は出せない()                              // 400
[Fact] public async Task 選択肢の列は表示名で出す()                          // 固定と DB から取るものの両方、取れなければ値
[Fact] public async Task 他人の番号では受け取れない()                        // 404
[Fact] public async Task 一度受け取ったら消える()                            // 2 回目は 404、ファイルもない
[Fact] public async Task 十分を過ぎたら受け取れずファイルも消える()          // FakeTimeProvider と Sweep
[Fact] public async Task 書く途中で失敗したら一時ファイルを残さない()        // 偽の DB が途中で例外、exports フォルダーが空
[Fact] public async Task 要求が切れたらDBの読み出しも取り消す()              // 偽の DB に渡った ct が取り消される
[Fact] public async Task Excelの上限を超えたら理由を返す()
[Fact] public async Task 日本語のファイル名を送る()                          // filename* と、使えない文字の置き換え
[Fact] public async Task 起動時に前回の一時ファイルを消す()
[Fact] public async Task 十万行を出力してもメモリが増え続けない()            // 偽の DB が 10 万行を生成、9 万行目で測る（タスク 3 と同じ基準）
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 出力の準備と受け取りのAPIを作る`

---

### Task 5: 印刷の API

**ファイル:** 作成：`Server/Api/PrintJobsApi.cs`、`Server/Exporting/PrintJobStore.cs`。テスト：`Integration.Tests/PrintJobsApiTests.cs`

**受け渡し:**

```csharp
public enum PaperSize { A4, A3 }
public enum PaperOrientation { Landscape, Portrait }

/// <param name="Condition">画面で作った条件の文。2,000 文字まで。</param>
public sealed record PrintRequest(
    FilterNode? Filter, IReadOnlyList<SortKey>? Sort, IReadOnlyList<string>? Columns, string? Condition,
    PaperSize Paper, PaperOrientation Orientation, bool FitToPaper, bool WithGantt);
public sealed record PrintJobResponse(string JobId);

/// <param name="Rows">Columns の順の値。WithGantt ならガントの列（GanttInfo の列のうち Columns にないもの）を後ろに足す。</param>
public sealed record PrintJob(
    string ScreenId, string ScreenName, string SystemName, string? ConfidentialText, string Condition, string PrintedAt, string PrintedBy,
    IReadOnlyList<string> Columns, IReadOnlyList<string> GanttColumns, IReadOnlyList<IReadOnlyList<string?>> Rows,
    PaperSize Paper, PaperOrientation Orientation, bool FitToPaper, GanttInfo? Gantt);

// POST /api/screens/{id}/print-jobs → 200 { jobId }
// GET  /api/print-jobs/{jobId}       → 200 PrintJob（本人、10 分）
```

- 行は `Rows(columns, sort, 0, printLimit + 1, null)` で取り、上限を超えたら 400「印刷できるのは {上限} 行までです（{件数} 行以上あります）。条件を絞ってください。」。
- `PrintedAt` は「設定」の地域の `yyyy/MM/dd HH:mm`、`PrintedBy` は本人の表示名（なければユーザー ID）。機密表示は設定で表示するときだけ。
- `WithGantt` でも、ガントが本人に見えなければ（`GanttInfo.For` が null）ガントなし。
- 預かりはメモリ（`IMemoryCache`、10 分）。再起動で消えてよい。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public async Task 条件と並び順と列のとおりに印刷の内容を作る()
[Fact] public async Task 印刷の権限がなければ断る()
[Fact] public async Task 上限を超えたら件数と上限を示して断る()              // 上限 100 で 101 行
[Fact] public async Task 見出しに必要な情報を入れる()                        // システム名、画面名、条件、日時（地域）、表示名、機密表示の有無
[Fact] public async Task ガント付きならガントの列も取り見せない列は使わない()
[Fact] public async Task 他人の番号と十分を過ぎた番号では開けない()
[Fact] public async Task 条件の文が長すぎたら断る()
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 印刷の内容を作って預かるAPIを作る`

---

### Task 6: 画面の出力

**ファイル:** 作成：`features/search/output/OutputMenu.tsx`、`ExportDialog.tsx`、`outputColumns.ts`、`output.css`。変更：`features/search/ResultPane.tsx`。テスト：`features/search/output/ExportDialog.test.tsx`、`outputColumns.test.ts`

**受け渡し:**

```ts
/** 表示中の列か、すべての列（本人に見える列）を、表示設定の順に並べる。 */
export function outputColumns(screen: SearchScreen, layout: GridLayoutData, scope: 'visible' | 'all'): string[];
```

- ツールバーに「出力▼」（メニュー：「Excel で出力」「CSV で出力」）と「印刷」を、権限があるときだけ出す。
- 出力ダイアログ：形式（Excel / CSV）、CSV の文字コード（UTF-8（BOM 付き）/ Shift_JIS、Shift_JIS を選んだら「Shift_JIS で表せない文字は「?」になります。」）、対象の列（表示中の列 / すべての列）。冒頭に「検索結果の全件（{件数} 件）を出力します。」、未保存の変更があれば「保存していない変更は含みません。」。
- 件数が 1,048,575 を超えていたら Excel を選べず、理由を出す。
- 「出力」を押すと「出力しています…」と取り消しボタンを出す。終わったら `<a href download>` で受け取り、「{件数} 件を出力しました」と知らせる。取り消しは要求を止める（`AbortController`）。失敗したら理由をダイアログに出す。
- 押したときの条件・並び順で出力する（検索ボタンを押していない条件の入力は使わない。一覧と同じ条件）。

- [ ] **手順 1：テストを書く**

```ts
it('出力の権限がなければ出力のメニューを出さない')
it('表示中の列とすべての列を表示設定の順に並べる')                    // outputColumns
it('一覧と同じ条件と並び順と列で出力を頼み、終わったらファイルを受け取る') // 送る値、a[download] の href
it('未保存の変更があれば含まないことを知らせる')
it('Excelの上限を超える件数ならExcelを選べない')
it('出力中に取り消すと要求を止める')
it('失敗したら理由を出す')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 検索画面からExcelとCSVを出力できるようにする`

---

### Task 7: 印刷設定と印刷専用画面

**ファイル:** 作成：`ui/filter/describe.ts`、`features/search/output/PrintDialog.tsx`、`features/print/PrintPage.tsx`、`layout.ts`、`PrintGantt.tsx`、`print.css`。変更：`app/App.tsx`（`/print/:jobId`）、`OutputMenu.tsx`。テスト：`ui/filter/describe.test.ts`、`features/print/layout.test.ts`、`features/print/PrintPage.test.tsx`、`features/search/output/PrintDialog.test.tsx`

**受け渡し:**

```ts
/** 条件を文にする。比較の言葉は operators.ts と同じ。 */
export function describeFilter(filter: FilterGroup, columns: FilterColumn[], optionLabels: OptionLabels): string;

/** 余白 10mm を除いた用紙の幅（px、96dpi）。A4 横 1047、A4 縦 718、A3 横 1512、A3 縦 1047。 */
export function paperWidth(paper: 'A4' | 'A3', orientation: 'landscape' | 'portrait'): number;

export interface ColumnGroup { columns: string[]; scale: number }
/**
 * 列を用紙に割り当てる。fit なら 60% まで縮める。入らなければ列を分け、固定した列は各まとまりの左に繰り返す。
 * reserved は最後のまとまりの右に取る幅（ガント）。
 */
export function layoutColumns(
  columns: { name: string; width: number; pinned: boolean }[], available: number, fit: boolean, reserved: number,
): ColumnGroup[];
```

- 印刷設定ダイアログ：用紙（A4 横 / A4 縦 / A3 横 / A3 縦、既定 A4 横）、列幅（用紙に合わせて縮める / そのまま）、ガント（ガントがある画面だけ「ガントも印刷する」）。件数が印刷の上限を超えていたら「印刷の上限（{上限} 行）を超えています。条件を絞ってください。」を出して、ボタンを押せない。未保存の変更の知らせは出力と同じ。
- 「印刷画面を開く」で印刷の内容を作り、新しいタブで `/print/{jobId}` を開く（ポップアップを止められないよう、押した直後に `window.open` で空のタブを開いてから移動する）。
- 印刷専用画面：上の帯（画面だけ、印刷しない）に「印刷」ボタンと「A4 横　{件数} 件」。表ごとに `<thead>` に見出し（システム名 - 画面名、機密表示、条件、出力日時と出力者）と列の名前を入れ、全ページに繰り返す。ページ番号は `@page` の余白に `counter(page) " / " counter(pages)`。値は一覧と同じ書式（`formatCell`、選択肢の表示名）。数値は右寄せ、長い文字は折り返す。列のまとまりごとに改ページする。
- 印刷用のガント：設計から変える点 8。色の決まりと線の名前は画面のガントの関数（`colors.ts`、`items.ts`）を使う。
- 開けなかったら（期限切れ、他人の番号）「印刷の内容が見つかりません。検索画面からもう一度印刷してください。」。

- [ ] **手順 1：テストを書く**

```ts
// describe.test.ts
it('条件を文にする')                    // 「受注日 が 2026/10/01 以上、かつ（顧客名 が 田中 を含む、または 状態 が 未出荷 と等しい）」
it('条件がなければ「条件なし」')
it('範囲と一覧と空と日数の条件を文にする')

// layout.test.ts
it('入る列はそのまま1つのまとまりにする')
it('入らなければ60%まで縮める')
it('60%でも入らなければ列を分け、固定した列を繰り返す')
it('そのままを選んだら縮めずに分ける')
it('ガントの幅を最後のまとまりに取る')
it('1列だけで用紙より広くても1つのまとまりにする')                    // 無限に分けない

// PrintPage.test.tsx
it('見出しと列名を表の見出しに入れ、値を一覧の書式で出す')
it('列のまとまりごとに表を分ける')
it('ガント付きならガントを描く')
it('印刷の内容がなければ理由を出す')

// PrintDialog.test.tsx
it('用紙と列幅とガントを選んで印刷の内容を頼み、新しいタブで開く')
it('印刷の上限を超えていたら理由を出して開けない')
```

- [ ] **手順 2：** 失敗を確認し、実装する。A4 横・A4 縦・A3 横で、Chrome の印刷プレビューを撮って確かめる（見出しの繰り返し、ページ番号、縮小、列の分割）。
- [ ] **手順 3：コミット** `feat: 印刷設定と印刷専用画面を作る`

---

### Task 8: 通しのテストとレビュー

**ファイル:** 作成：`E2E/tests/output.spec.ts`。変更：`E2E/playwright.config.ts`（出力のテスト用のサーバー）、`E2E/performance/`（出力の時間とメモリの記録）、`README.md`、`docs/deployment/iis.md`（段階 5 からの更新）、詳細設計 4.1・9

- [ ] **手順 1：通しのテストを書く。** `DOCKER_HOST` がなければ理由を示してスキップする。最終確認では必ず実行する。受注 10 万行の表を使う。

```ts
test('管理者が出力と印刷を許可し、利用者が10万行をExcelで出力できる')  // 受け取ったファイルの行数と、1 行目・最後の行の値
test('CSVをShift_JISで出力すると表計算ソフトで読める文字になる')        // バイト列を Shift_JIS で読み、見出しと値を確かめる
test('数式対策を選ぶと=で始まる値に引用符が付く')
test('出力中に取り消すとDB側の問い合わせも止まる')                      // pg_stat_activity
test('出力の権限がない人には出力のボタンがなくAPIも断る')
test('印刷設定から印刷専用画面を開き、見出しと条件と行が出る')          // A4 横、ページ番号の CSS、列の分割
test('印刷の上限を超える件数では印刷画面を開けない')
```

- [ ] **手順 2：** 性能の記録：10 万行 × 6 列の Excel と CSV の出力時間と、出力中のサーバーのメモリの増え方（`/proc` がない Mac では、サーバーの `dotnet-counters` か `ps` の RSS）を記録する。基準は、出力の前後で RSS の増加が 200MB 未満。
- [ ] **手順 3：** README、発行手順書（段階 5 から 6 への更新：設定はそのまま、権限の割り当てで「出力」「印刷」を許可する、一時ファイルを置く `{データの場所}/exports` の空き容量、出力に最長 10 分かかるため IIS の前に置く負荷分散装置などの時間制限）、詳細設計（設計から変える点 1・3・4・6〜11）を更新する。
- [ ] **手順 4：レビュー 1 回目（別の担当）。** 「重点的に確認すること」、見せない列の抜け道、値の境界、メモリを中心に確認する。指摘は、失敗するテストを先に書いて直す。
- [ ] **手順 5：レビュー 2 回目。** 修正分を読み直し、印刷の見た目（A4・A3 の縦横、125%）と、出力したファイルを Excel 相当のアプリ（LibreOffice など）で開いた見た目を確認する。重大な指摘が残る間は繰り返す。
- [ ] **手順 6：最終確認。** `dotnet test`、4 種類の実物の DB のテスト、`npx vitest run`、`npx tsc --noEmit -p .`、`npx playwright test`、性能測定、段階 5 の DB からの更新、発行がすべて成功し、警告が 0 件であること。
- [ ] **手順 7：報告する。** `main` への取り込みは利用者の確認後に行う。

## 計測の記録

2026-12-23、Mac（Apple シリコン）、PostgreSQL のコンテナー、受注 10 万行 × 6 列。`tests/DataViewer.E2E/tests/output.spec.ts` の「10万行×6列のExcelとCSVの出力で、サーバーのメモリの増加が200MB未満」で測った（ボタンを押してからファイルを受け取るまで。RSS は 100 ミリ秒ごとに `ps` で読んだ最大値）。

| 形式 | 時間 | ファイルの大きさ | 出力前の RSS | 出力中の最大 | 増加 |
|---|---|---|---|---|---|
| Excel | 0.79 秒 | 5.3MB | 182MB | 184MB | 2MB |
| CSV（UTF-8） | 0.35 秒 | 5.0MB | 185MB | 189MB | 4MB |

基準（増加が 200MB 未満）を満たす。200 万行（Excel の上限を超える）の CSV の出力中に取り消すと、PostgreSQL の問い合わせが止まることも、同じファイルのテストで確かめた。
