# 段階 5「ガント」実装プラン

> **エージェントへ:** 必須スキル：superpowers:subagent-driven-development または superpowers:executing-plans を使い、タスクごとに実装する。進み具合はチェックボックス（`- [ ]`）で管理する。

**目標:** ガントを設定した検索画面で、一覧の右側に、行の高さと縦スクロールを揃えたガントチャートを出す。編集中は、線とマイルストーンをマウスとキーボードで動かし、その結果をセルの未保存の変更として「保存」で書き込める。

**構成:** ガントは一覧グリッドとは別の部品にし、一覧の縦スクロールの位置を読んで同じ行を描く（ガント側には縦のスクロールバーを持たせない）。行の値は、一覧と同じ「行の読み手」（読み込んだ行と、変更の控えと、追加した行を重ねたもの）から読むので、セルの編集はすぐ線に反映し、ドラッグの結果は段階 4 の控えにそのまま入る。日付の計算は、DB にも画面にも頼らない純粋な関数にする。

**技術:** 段階 4 の構成のまま。新しいライブラリは加えない（日付は `YYYY-MM-DD` の文字と、1970-01-01 からの日数で扱い、`Date` の時差に頼らない）。

**設計書:** [基本設計](../specs/2026-12-22-dataviewer-design.md) 7.2、7.5、12、13、[詳細設計](../specs/2026-12-22-dataviewer-detailed-design.md) 3.1、4.1、8.3、8.5、12、[画面サンプル](../../dataviewer-overview.html)（「データ検索（ガント付き）」「一覧とガント」タブ）、[段階 4 のプラン](2026-12-23-stage4-edit.md)

## 全体の決まり

段階 1〜4 の「全体の決まり」をすべて引き継ぐ。加えて次を守る。

- 1 日の幅は、日 28px、週 10px、月 4px（詳細設計 8.5）。横位置は `(日付 − 表示開始日) × 1 日の幅`。
- 終了日は当日を含む。1 日だけの予定も 1 日分の幅で描く。値がない日付は描かない。線は開始と終了の両方があるときだけ描く。
- 表示期間は、検索結果全体の最小日と最大日に前後 7 日を加える。最小日と最大日は合計と同じ非同期の問い合わせで取る。
- ドラッグの刻みは 1 日。日時の列では時刻の部分（時差を含む、日付より後ろの文字）をそのまま保つ。
- 開始日より前に終了日を動かせない（開始日を終了日より後にもできない）。
- ドラッグは「編集開始」の後だけ。対象の日付列が本人にとって編集できる列（追加した行では入力できる列）のときだけ動かせる。削除の印の行と、保存中は動かせない。
- ドラッグ中は画面だけを動かし、離したときにセルの未保存の変更にする。元の位置に戻したら変更として残さない（段階 4 の控えの決まり）。
- 見せない列は、線・マイルストーン・ラベル・色の決まり・表示期間のどれにも使わない（値を推測させない）。
- 新しい設定項目は既定値を持たせ、段階 4 までに保存した検索画面は「ガントなし」として読める。

## この段階の範囲

| 作らないもの | 作る段階 |
|---|---|
| ガントの印刷 | 6 |
| 依存関係線（タスク同士の矢印） | 作らない（基本設計 1 章） |
| 線のない行で、ドラッグして新しい線を作る | 作らない（日付はセルで入力する） |
| 祝日の色分け | 作らない（土日だけ。祝日の暦を持たない） |

## 設計から変える点

1. **色は決まった 6 色から選ぶ。** 緑・青・橙・赤・灰・紫（`green`、`blue`、`orange`、`red`、`gray`、`purple`）。任意の色を許すと、背景や文字と見分けにくい色を選べてしまうため。画面サンプルの配色に合わせて、どの色も白い文字と背景の上で見分けられる濃さにする。
2. **色の決まりは「列の値が等しいとき」だけにする。** 例：「進捗が 100 なら灰色」。上から順に調べ、最初に合ったものを使い、どれにも合わなければ既定の色。大小の比較は、条件ツリーと同じ複雑さを持ち込むため作らない。
3. **線とマイルストーンは、それぞれ 5 個まで、色の決まりは 1 つにつき 10 個まで。** 1 行に重ねすぎると読めないため。線が複数あるときは、行の高さ（30px）を線の数で分けて縦に並べる。
4. **一覧とガントの境界の位置、表示単位、ガントの表示・非表示は、利用者の表示設定に保存する。** 表示単位の初期値は、管理者が画面ごとに決める。1024px 幅の画面でも一覧を広く使えるよう、ガントは隠せる。
5. **キーボードでの同じ行の中の切り替えは Alt＋左右キーにする。** 詳細設計 8.5 の「左右キーで 1 日移動、Shift と左右キーで終了日だけを伸縮」に加え、上下キーで行を移り、Alt＋左右キーで同じ行の次の線・マイルストーンへ移る。開始日だけを伸縮するキーは作らない（マウスで両端を伸縮できる）。
6. **今日は、サーバーが「設定」の地域で計算した日付を使う。** 画面の応答に `today` を加える。利用者の PC の時計や時差に頼らない（`:today` と同じ日付になる）。
7. **終了日が開始日より前になっているデータ（DB にすでにあるもの）は、開始日の 1 日分を破線で描き、読み上げで「終了日が開始日より前」と伝える。** 描かないと、直す手がかりがなくなるため。動かせる（終了日を伸ばせば直る）。

## 重点的に確認すること

1. **一覧とガントの行のずれ**：追加した行（一覧の先頭に出る）、合計の行、横スクロールバーの有無、ページの切り替え、10 万行の末尾、ブラウザーの拡大率 125%（端数の px）。どの場合も、同じ行の線が一覧の行と同じ高さに出る（タスク 5、7）。
2. **日付の境界**：月末・うるう日（2028-02-29）・年またぎ、日時の列の時刻と時差（`+09:00`）、開始日＝終了日、開始か終了だけが NULL、終了日が開始日より前のデータ。ずれず、時刻を失わず、例外にならない（タスク 4、6）。
3. **ドラッグと控え**：元の位置に戻したら変更として残らない、ドラッグ中のスクロール、保存中・削除の印の行・編集できない列の線は動かない、セルの編集がすぐ線に出る（タスク 6）。
4. **見せない列と権限**：見せない列を使う線・マイルストーン・ラベル・色の決まりは、その人には出さず、表示期間の計算にも使わない。保存の API は段階 4 のまま、日付の列の編集権限を確かめる（タスク 1、2）。
5. **長い期間と大量の行**：10 年分を日単位で表示（約 10 万 px の幅）しても、見出しは見えている範囲だけ描く。30 万行・編集中・ガント表示で、段階 3 のスクロールの基準を満たす（タスク 5）。

## ファイル構成

```
src/DataViewer.Core/
  Screens/GanttConfig.cs（新規）          ガントの設定（線、マイルストーン、色の決まり）
  Screens/ScreenConfig.cs（変更）         Gantt を加える
  Screens/ScreenValidator.cs（変更）      ガントの設定の検査
  Screens/ScreenQuery.cs（変更）          合計の問い合わせに、表示期間の最小・最大を加える
src/DataViewer.Server/Api/
  ScreensApi.cs（変更）                   画面の応答に gantt と today、合計の応答に ganttRange
  UserViewsApi.cs（変更）                 表示設定に gantt（境界の幅、単位、表示）
src/DataViewer.Client/src/
  gantt/dates.ts（新規）                  日数の計算、時刻を保つ移動、見出しの目盛り
  gantt/colors.ts（新規）                 6 色と、色の決まりの評価
  gantt/GanttPane.tsx（新規）             描画、縦スクロールの連動、見出し
  gantt/useGanttDrag.ts（新規）           マウスとキーボードでの移動・伸縮
  gantt/gantt.css（新規）
  grid/rowReader.ts（新規）               行の読み手（Grid から切り出す）
  grid/Grid.tsx（変更）                   行の読み手を使い、スクロールする要素を外へ渡す
  ui/Splitter.tsx（新規）                 一覧とガントの境界
  features/search/ResultPane.tsx（変更）  一覧とガントを並べる、ガントの道具（単位、今日、表示）
  features/search/{types,useSearch,mergeLayout}.ts（変更）
  features/admin/screens/GanttSettings.tsx（新規）、ListTab.tsx・screenTypes.ts（変更）
tests/DataViewer.E2E/
  externalDatabase.mjs（変更）            工程の表 plan_tasks
  tests/gantt.spec.ts（新規）
```

---

### Task 1: ガントの設定と、画面への情報

**ファイル:** 作成：`Core/Screens/GanttConfig.cs`。変更：`Core/Screens/{ScreenConfig,ScreenValidator}.cs`、`Server/Api/{ScreensApi,UserViewsApi}.cs`。テスト：`Core.Tests/Screens/GanttValidatorTests.cs`、`Integration.Tests/GanttInfoTests.cs`

**受け渡し:**

```csharp
public enum GanttUnit { Day, Week, Month }
public enum GanttShape { Diamond, Circle, Triangle }
public sealed record GanttColorRule(string Column, string? Value, string Color);
public sealed record GanttBar(string Start, string End, string? Label = null, string Color = "green", IReadOnlyList<GanttColorRule> ColorRules = null!);
public sealed record GanttMilestone(string Date, GanttShape Shape = GanttShape.Diamond, string Color = "orange", IReadOnlyList<GanttColorRule> ColorRules = null!);
public sealed record GanttConfig(bool Enabled = false, GanttUnit Unit = GanttUnit.Day,
    IReadOnlyList<GanttBar> Bars = null!, IReadOnlyList<GanttMilestone> Milestones = null!)
{
    public static readonly IReadOnlyList<string> Colors = ["green", "blue", "orange", "red", "gray", "purple"];
    public const int MaxItems = 5;
    public const int MaxRules = 10;
}
// ScreenConfig に GanttConfig Gantt = null!（既定は new()）を加える
// 画面の応答（GET /api/screens/{id}）に加える
public sealed record GanttInfo(GanttUnit Unit, IReadOnlyList<GanttBar> Bars, IReadOnlyList<GanttMilestone> Milestones);  // 本人に見える列だけ
//   gantt: GanttInfo | null（Enabled でないか、見える線もマイルストーンもなければ null）、today: "2026-12-23"
// 表示設定
public sealed record GanttLayout(int Width, GanttUnit Unit, bool Visible);
// GridLayoutData に GanttLayout? Gantt = null を加える
```

- 検査（`ScreenValidator`、エラーの場所は `gantt.bars[0].start` の形）：
  - 開始・終了・日付の列：定義にあり、型が日付か日時。「日付か日時の列を選んでください。」
  - 同じ線の開始と終了は別の列。「開始と終了には別の列を選んでください。」
  - ラベルと色の決まりの列は定義にある列。色は 6 色のどれか。「色を選んでください。」
  - 線・マイルストーンは 5 個まで、色の決まりは 1 つにつき 10 個まで。
  - 有効なのに線もマイルストーンもない。「線かマイルストーンを 1 つ以上設定してください。」
- 本人に見せない列の扱い（`GanttInfo` を作るとき）：
  - 開始・終了・日付の列が見えなければ、その線・マイルストーンを除く。
  - ラベルの列が見えなければ、ラベルを null にする。
  - 色の決まりの列が見えなければ、その決まりを除く。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public void 日付でない列を線に使えない()            // エラーの場所 gantt.bars[0].end、文言「日付か日時の列を選んでください。」
[Fact] public void 色は決まった6色だけ()
[Fact] public void 線とマイルストーンは5個まで_色の決まりは10個まで()
[Fact] public void 有効なのに線もマイルストーンもなければエラー()
[Fact] public void 段階4までの設定はガントなしとして読める()   // JSON に gantt がない → Enabled=false
[Fact] public async Task 見せない列を使う線とラベルと色の決まりは本人に出さない()
[Fact] public async Task 画面の応答に設定の地域の今日を付ける()   // Asia/Tokyo、UTC 15:30 → 翌日の日付
[Fact] public async Task 表示設定のガントの幅と単位と表示を保存して読める()
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: 検索画面にガントの設定を加える`

---

### Task 2: 表示期間（最小日と最大日）

**ファイル:** 変更：`Core/Screens/ScreenQuery.cs`、`Server/Api/ScreensApi.cs`（`/totals`）。テスト：`Core.Tests/Screens/ScreenQueryTotalsTests.cs`、`Integration.Tests/GanttInfoTests.cs`、`Database.Tests/ScreenFilterTests.cs`（4 種類の DB）

**受け渡し:**

```csharp
// ScreenQuery
/// <param name="rangeStarts">最小を取る列（線の開始とマイルストーン）。</param>
/// <param name="rangeEnds">最大を取る列（線の終了とマイルストーン）。</param>
public SqlStatement Totals(IReadOnlyList<string> columns, IReadOnlyList<string> rangeStarts, IReadOnlyList<string> rangeEnds);
// 列の別名は集計の列名、続けて "__min0"…、"__max0"…。今の Totals(columns) は残し、空の一覧で呼ぶ
// /totals の応答に ganttRange: { min: "2026-12-01", max: "2027-03-31" } | null を加える
```

- 合計と同じ 1 回の問い合わせで取る（DB への往復を増やさない）。ガントがある画面では、合計の欄を出さない設定でも `/totals` を呼ぶ。
- 最小・最大は列ごとに DB で取り、そのうちの最小と最大をサーバーで選ぶ。値の先頭 10 文字（`YYYY-MM-DD`）で比べる。すべて NULL なら `ganttRange` は null。
- 本人に見える列だけを使う（タスク 1 の `GanttInfo` の列）。行の制限と条件は合計と同じく効く。

- [ ] **手順 1：テストを書く**

```csharp
[Fact] public void 合計と表示期間を1つの問い合わせで取る()                   // MIN と MAX と SUM が 1 文に入る
[Fact] public async Task 表示期間は条件と行の制限で絞った行から取る()
[Fact] public async Task 日付がすべてNULLなら表示期間はnull()
[Fact] public async Task 見せない列は表示期間に使わない()
// Database.Tests（SQL Server、Oracle 23ai、Oracle 11g、PostgreSQL）
[Fact] public async Task 日付と日時の列の最小と最大を取る()                   // DATE と DATETIME2/TIMESTAMP の混在、年またぎ
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：コミット** `feat: ガントの表示期間を合計と一緒に取る`

---

### Task 3: 設定画面の「一覧とガント」

**ファイル:** 作成：`Client/src/features/admin/screens/GanttSettings.tsx`。変更：`ListTab.tsx`、`ScreensPage.tsx`（タブ名を「一覧とガント」に）、`screenTypes.ts`、`mergeColumns.ts`。テスト：`GanttSettings.test.tsx`、`ScreensPage.test.tsx`

**受け渡し:**

```ts
export type GanttUnit = 'day' | 'week' | 'month';
export type GanttColor = 'green' | 'blue' | 'orange' | 'red' | 'gray' | 'purple';
export interface GanttColorRule { column: string; value: string | null; color: GanttColor }
export interface GanttBar { start: string; end: string; label: string | null; color: GanttColor; colorRules: GanttColorRule[] }
export interface GanttMilestone { date: string; shape: 'diamond' | 'circle' | 'triangle'; color: GanttColor; colorRules: GanttColorRule[] }
export interface ScreenGantt { enabled: boolean; unit: GanttUnit; bars: GanttBar[]; milestones: GanttMilestone[] }
export const GANTT_COLORS: { value: GanttColor; label: string }[];  // 緑、青、橙、赤、灰、紫
export function ganttOf(config: { gantt?: ScreenGantt | null }): ScreenGantt;  // 既定値で補う
```

- 「一覧」タブを「一覧とガント」にし、今の表示方式と合計の下に「ガント」の区切りを置く（画面サンプルの「一覧とガント」タブ）。
  - 「右側に表示する」のチェック。
  - 表示単位の初期値（日・週・月のラジオ）。
  - 線の表：開始の列、終了の列、ラベルの列（なし可）、色、色の決まり。
  - マイルストーンの表：日付の列、形（ひし形・丸・三角）、色、色の決まり。
  - 「線を追加」「マイルストーンを追加」と各行の「削除」。上限に達したら追加を止め、理由を出す。
- 日付の列の選択肢は、型が日付か日時の列だけ。ない場合は「日付か日時の列がありません。「列」タブで型を確かめてください。」と出す。
- 色の決まりは「〈列〉が〈値〉なら〈色〉」の行を並べる。色の選択には色見本を付け、色の名前も文字で出す（色だけに頼らない）。
- 列が定義から消えたら、その列を使う線・マイルストーン・色の決まりに、保存の検査と同じ文言を出す（`mergeColumns` で消えた列を空にする）。
- サーバーの検査のエラー（`gantt.bars[0].start` など）を、その入力欄の下に出す。

- [ ] **手順 1：テストを書く**

```tsx
it('右側に表示するを選ぶと線とマイルストーンを設定できる')
it('日付の列の選択肢は日付と日時の列だけ')
it('色の決まりを上から並べて設定できる')
it('線は5個までで、上限では追加を止めて理由を出す')
it('サーバーの検査のエラーを入力欄の下に出す')
it('列が消えたら、その列を使う線に印を付ける')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：** 実際に起動し、1440×900 と 1024×600 で「一覧とガント」タブを撮影して直す。
- [ ] **手順 4：コミット** `feat: 設定画面でガントの線とマイルストーンを決められるようにする`

---

### Task 4: 日付の計算と色の決まり、行の読み手

**ファイル:** 作成：`Client/src/gantt/{dates,colors}.ts`、`grid/rowReader.ts`。変更：`grid/Grid.tsx`（行の読み手を使う）。テスト：`gantt/{dates,colors}.test.ts`、`grid/rowReader.test.ts`、今の `Grid.test.tsx` と `GridEdit.test.tsx` がそのまま通ること

**受け渡し:**

```ts
// gantt/dates.ts —— 日は「1970-01-01 からの日数」（整数）で扱う
export type Day = number;
export const DAY_WIDTH: Record<GanttUnit, number> = { day: 28, week: 10, month: 4 };
export function dayOf(text: string | null | undefined): Day | null;      // 'YYYY-MM-DD…' の先頭 10 文字。形が違えば null
export function textOfDay(day: Day): string;                              // 'YYYY-MM-DD'
export function shiftDate(text: string, days: number): string;           // 日付の部分だけを動かし、後ろ（時刻・時差）を保つ
export function isWeekend(day: Day): boolean;
export interface GanttRange { start: Day; end: Day }                      // 両端を含む
/** サーバーの最小・最大と、未保存の値を合わせ、前後 7 日を加える。どれもなければ今日の前 7 日から後 30 日 */
export function rangeOf(server: { min: string; max: string } | null, extra: Day[], today: Day): GanttRange;
export interface Tick { day: Day; label: string }
/** 見出しの目盛り。上段（月・年）と下段（日・週の始まりの月曜・月）を、見えている範囲だけ返す */
export function ticksOf(range: GanttRange, unit: GanttUnit, from: Day, to: Day): { upper: Tick[]; lower: Tick[] };

// gantt/colors.ts
export function colorOf(base: GanttColor, rules: GanttColorRule[], valueOf: (column: string) => string | null): GanttColor;

// grid/rowReader.ts —— 一覧とガントが同じ行を読むための部品
export interface RowReader {
  /** 追加した行の数。表示の行番号は、この数だけ読み込んだ行より先に来る */
  extra: number;
  count: number;
  idOf(row: number): RowId | undefined;
  /** 控えがあればその値、なければ読み込んだ値。まだ読み込んでいなければ undefined */
  valueOf(row: number, column: string): CellValue | undefined;
  originalOf(row: number, column: string): CellValue;
  isLoaded(row: number): boolean;
  /** 控えに書き、入力の検査の印を付ける（Grid の write と同じ） */
  write(row: number, column: string, type: ColumnType, value: string | null, validation: ColumnValidation | null | undefined): void;
}
export function createRowReader(source: RowSource, edit: GridEditProps | undefined): RowReader;
```

- `Grid` の `idOf`、`originalOf`、`currentOf`、`write` を `rowReader` に移し、Grid はそれを使う（動きは変えない）。
- 日数の計算は `Date.UTC` で行い、PC の時差に影響されない。曜日は `(day + 4) % 7`（1970-01-01 は木曜）。

- [ ] **手順 1：テストを書く**

```ts
it('日付の文字と日数を行き来できる')                     // 1970-01-01 = 0、2028-02-29、2026-12-31 → 2027-01-01
it('日時の列は時刻と時差を保ったまま日付だけ動かす')     // '2026-01-31T09:30:00+09:00' を +1 → '2026-02-01T09:30:00+09:00'
it('形の違う値は日付として扱わない')
it('表示期間は前後7日を加え、未保存の値も含める')
it('日付がなければ今日の前7日から後30日')
it('見出しの目盛りは見えている範囲だけ返す')            // 10 年分の日単位でも、返す数は見えている日数程度
it('週の目盛りは月曜から始まる')
it('色の決まりは上から調べ、合わなければ既定の色')
it('行の読み手は、追加した行を先に数え、控えの値を優先する')
```

- [ ] **手順 2：** 失敗を確認し、実装する。今の一覧のテストがすべて通ること。
- [ ] **手順 3：コミット** `feat: ガントの日付の計算と、一覧と共通の行の読み手を作る`

---

### Task 5: ガントの表示と、一覧との連動

**ファイル:** 作成：`Client/src/gantt/{GanttPane.tsx,gantt.css}`、`ui/Splitter.tsx`。変更：`grid/Grid.tsx`（`onScroller`）、`features/search/{ResultPane.tsx,useSearch.ts,types.ts,mergeLayout.ts,useLayout.ts}`、ベンチの画面と `E2E/performance/grid.spec.ts`。テスト：`gantt/GanttPane.test.tsx`、`ui/Splitter.test.tsx`、`features/search/SearchPage.test.tsx`

**受け渡し:**

```ts
// GridProps に追加
onScroller?: (element: HTMLDivElement | null) => void;   // 縦スクロールする要素。ガントが位置を読む
// gantt
export interface GanttProps {
  gantt: GanttInfo;                     // タスク 1 の画面の情報
  columns: SearchColumn[];              // 型とラベル
  reader: RowReader;
  scroller: HTMLDivElement | null;      // 一覧のスクロールする要素
  range: GanttRange;
  unit: GanttUnit;
  today: Day;
  bottom: number;                        // 一覧の合計の行の高さ（なければ 0）
  edit?: GanttEditProps;                 // タスク 6。なければ参照のみ
}
export function GanttPane(props: GanttProps): JSX.Element;
export function Splitter(props: { label: string; value: number; min: number; max: number; onChange(value: number): void }): JSX.Element;
// SearchScreen に gantt: GanttInfo | null、today: string を加える。GridLayoutData に gantt?: { width; unit; visible }
```

- 並べ方：一覧（左）、境界（`role="separator"`、`aria-orientation="vertical"`、名前「一覧とガントの境界」、左右キーで 20px、マウスでドラッグ）、ガント（右）。ガントの幅の既定は全体の 40%、最小 240px、一覧も最小 240px。
- 縦の連動：ガントは縦のスクロールバーを持たず、一覧の `scrollTop` を読んで、同じ行を同じ高さに描く（見出しの高さ 32px、行の高さ 30px、合計の行の高さも揃える）。ガントの上でのホイールの縦の量は一覧へ渡す。横はガントだけでスクロールする。
- 描く行は一覧と同じく見えている範囲だけ。見出しの目盛りも見えている横の範囲だけ描く。土日は背景の色、今日は縦の線（読み上げは「今日 12月23日」）。
- 線は `開始 × 幅` から `(終了 + 1) × 幅` まで、ラベルは線の中（入らなければ右隣）。線が複数ある行は、行の高さを線の数で分ける。マイルストーンは日の中央に形を描く。色は `colorOf` で決める。
- 線とマイルストーンには、読み上げの名前を付ける（例：「工程 組立 12月7日から12月9日」「納期 12月11日」）。変更した行の線には段階 4 と同じ「●」の印を付ける。
- 道具（件数の横）：「ガント」の表示・非表示、表示単位（日・週・月）、「今日へ」（今日が中央に来るよう横に動かす）。どれも表示設定に保存する。
- 表示期間：`rangeOf(ganttRange, 控えの日付, today)`。`/totals` の応答を待つ間は「期間を計算しています…」を出し、線は描かない。
- 性能：ベンチの画面に `&gantt=1` を加え、性能測定に「30 万行・編集中・ガント表示」を加えて、段階 3 の基準（フレームの p95、空白のセル、飛んだときの表示）を満たす。

- [ ] **手順 1：テストを書く**

```tsx
it('一覧をスクロールすると、同じ行の線が同じ高さに出る')
it('追加した行があっても、一覧とガントの行がずれない')
it('ガントの上のホイールで一覧が縦に動く')
it('終了日を含めて線を描き、1日だけの予定も1日分の幅で描く')
it('開始か終了がない線は描かず、終了日が開始日より前なら破線で描く')
it('土日と今日の線を描き、今日へで今日を中央にする')
it('表示単位を変えると幅が変わり、表示設定に残る')
it('境界をキーボードとマウスで動かせ、表示設定に残る')
it('見えている範囲の見出しだけを描く')
it('セルの日付を変えると線がすぐ動く')
```

- [ ] **手順 2：** 失敗を確認し、実装する。性能測定を行い、基準を満たすことを確かめる。
- [ ] **手順 3：** 実際に起動し、1440×900 と 1024×600 で、日・週・月の表示、追加した行、合計の行、ガントを隠した状態を撮影して直す（frontend-design の指針）。拡大率 125% でも行がずれないことを確かめる。
- [ ] **手順 4：コミット** `feat: 一覧の右側にガントを出し、縦スクロールを連動させる`

---

### Task 6: ドラッグとキーボードでの移動

**ファイル:** 作成：`Client/src/gantt/useGanttDrag.ts`。変更：`gantt/GanttPane.tsx`、`features/search/ResultPane.tsx`。テスト：`gantt/useGanttDrag.test.ts`、`gantt/GanttEdit.test.tsx`

**受け渡し:**

```ts
export interface GanttEditProps {
  editableColumns: ReadonlySet<string>;   // 段階 4 の EditInfo.editableColumns
  insertColumns: ReadonlySet<string>;
  validation: Record<string, ColumnValidation>;
  isLocked: boolean;                       // 保存中
  buffer: EditBuffer;
}
export type DragPart = 'move' | 'start' | 'end';
/** ドラッグの結果。日数の差から、新しい開始と終了を決める（開始 ≤ 終了を保つ） */
export function dragged(part: DragPart, start: Day, end: Day, delta: number): { start: Day; end: Day };
/** その線・マイルストーンを、この部分で動かせるか。動かせなければ理由 */
export function blockedReason(part: DragPart, columns: string[], row: number, reader: RowReader, edit: GanttEditProps | undefined): string | undefined;
```

- マウス：線の中央をつかむと移動、両端の 6px をつかむと伸縮（カーソルを変える）。マイルストーンは移動だけ。ポインターを捕まえ（`setPointerCapture`）、ドラッグ中は線の位置だけを描き直す。離したら `reader.write` で開始・終了の列に書く（変わった列だけ）。Esc でドラッグを取り消す。
- キーボード：ガントの領域は 1 つのタブ位置（`tabIndex=0`、選んでいる線を `aria-activedescendant`）。
  - 上下キーで行を移る（見えなければ一覧をスクロール）。Alt＋左右キーで同じ行の次の線・マイルストーンへ。
  - 編集中は、左右キーで 1 日移動、Shift＋左右キーで終了日だけを伸縮する。参照のみのときの左右キーは横スクロール。
  - 動かしたら読み上げる（例：「組立 12月8日から12月10日」）。
- 動かせない理由（「編集を開始してください。」「この列は編集できません。」「削除する行は動かせません。」「保存しています。」）を読み上げ、マウスのカーソルは通常のままにする。
- 開始より前に終了を動かそうとしたら、開始と同じ日で止める（逆も同じ）。
- 入力の検査（最小・最大など）は段階 4 と同じく書いたときに印を付け、誤りのある線は赤い枠にする。

- [ ] **手順 1：テストを書く**

```ts
it('移動は開始と終了を同じ日数だけ動かす')
it('伸縮しても開始が終了を越えない')
it('ドラッグを元の位置に戻すと変更として残らない')
it('日時の列は時刻を保って動く')
it('左右キーで1日動き、Shiftと左右キーで終了日だけが伸びる')
it('上下キーで行を移り、Altと左右キーで同じ行の次の線へ移る')
it('編集開始の前、編集できない列、削除の印の行、保存中は動かさず理由を読み上げる')
it('Escでドラッグを取り消す')
it('ドラッグ中に一覧をスクロールしても、離した位置の日付になる')
it('ドラッグの結果を保存すると、日付の列の変更として送る')
```

- [ ] **手順 2：** 失敗を確認し、実装する。
- [ ] **手順 3：** 実際に起動して、ドラッグ中、伸縮のカーソル、変更あり、入力エラーの線を撮影して直す。
- [ ] **手順 4：コミット** `feat: ガントの線とマイルストーンをドラッグとキーボードで動かせるようにする`

---

### Task 7: 通しのテストとレビュー

**ファイル:** 作成：`E2E/tests/gantt.spec.ts`。変更：`E2E/externalDatabase.mjs`、`E2E/playwright.config.ts`、`README.md`、`docs/deployment/iis.md`（段階 4 からの更新）、詳細設計 3.1・4.1・8.5

- 工程の表 `plan_tasks`：`task_no`（主キー）、`task`、`starts`（日付）、`ends`（日時、時刻付き）、`due`（日付、NULL あり）、`progress`（数値）、`owner`。1,000 行。読む権限と更新用のアカウントの権限を付ける。

- [ ] **手順 1：通しのテストを書く。** `DOCKER_HOST` がなければ理由を示してスキップする。最終確認では必ず実行する。

```ts
test('管理者がガントを設定し、利用者の画面で一覧の右側に出る')
test('一覧を末尾までスクロールしても、一覧とガントの行がずれない')   // 行の上端の y 座標を比べる
test('線をドラッグして動かし保存するとDBの日付が変わり、日時の時刻は保たれる')
test('キーボードで線を動かし、Shiftで終了日を伸ばして保存できる')
test('セルの日付を変えると線がすぐ動く')
test('編集開始の前と、編集させない列の線は動かない')
test('境界の位置と表示単位が、開き直しても残る')
```

- [ ] **手順 2：** README、発行手順書（段階 4 から 5 への更新：設定はそのまま、ガントは「一覧とガント」タブで設定）、詳細設計を「設計から変える点」に合わせる。
- [ ] **手順 3：レビュー 1 回目（別の担当）。** 「重点的に確認すること」、見せない列の抜け道、日付の境界、性能を中心に確認する。指摘は、失敗するテストを先に書いて直す。
- [ ] **手順 4：レビュー 2 回目。** 修正分を読み直し、実際の画面の見た目と操作（ドラッグの手触り、キーボードだけでの操作、拡大率 125%）を確認する。重大な指摘が残る間は繰り返す。
- [ ] **手順 5：最終確認。** `dotnet test`、4 種類の実物の DB のテスト、`npx vitest run`、`npx tsc --noEmit -p .`、`npx playwright test`、性能測定、段階 4 の DB からの更新、発行がすべて成功し、警告が 0 件であること。
- [ ] **手順 6：報告する。** `main` への取り込みは利用者の確認後に行う。
