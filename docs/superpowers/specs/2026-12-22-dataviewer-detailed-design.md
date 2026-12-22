# データビュアー 詳細設計書

- 作成日：2026-12-22
- 状態：確認待ち
- 基本設計：[2026-12-22-dataviewer-design.md](2026-12-22-dataviewer-design.md)
- 全体の機能と画面：[dataviewer-overview.html](../../dataviewer-overview.html)

基本設計の動作を、実装できる細かさまで具体化する。食い違いがあれば基本設計を優先する。

## 1. 画面一覧

| ID | 画面 | URL | 使う人 |
|---|---|---|---|
| U01 | 利用できない場合の画面 | 全 URL | 許可のない人 |
| U02 | メニュー | `/` と、設定した URL | 利用者 |
| U03 | データ検索（一覧） | 設定した URL | 利用者 |
| U04 | データ検索（ガント付き） | 設定した URL | 利用者 |
| U05 | 印刷専用画面 | `/print/{jobId}` | 利用者 |
| U06 | 見つからない・権限がない・エラー | 該当 URL | 利用者 |
| A01 | システム | `/admin/system` | 管理者 |
| A02 | 接続 | `/admin/connections` | 管理者 |
| A03 | メニュー | `/admin/menus` | 管理者 |
| A04 | データ検索 | `/admin/screens`、`/admin/screens/{id}` | 管理者 |
| A05 | ユーザー情報 | `/admin/user-source` | 管理者 |
| A06 | グループ | `/admin/groups` | 管理者 |
| A07 | 利用許可 | `/admin/access` | 管理者 |
| A08 | 権限の割り当て | `/admin/permissions` | 管理者 |
| A09 | 権限の確認 | `/admin/permission-check` | 管理者 |
| A10 | 認証 | `/admin/authentication` | 管理者 |
| A11 | 移行・バックアップ | `/admin/transfer` | 管理者 |
| A12 | 履歴と記録 | `/admin/history` | 管理者 |

データ検索から開くダイアログは、条件保存、条件呼出、表示設定の保存、出力、印刷設定、競合の確認、保存できなかった行、未保存の確認の 8 つ。

## 2. アプリ専用 DB（SQLite）

日時は UTC の ISO 8601 文字列、ID は GUID 文字列、`*Json` は版番号付きの JSON とする。

| テーブル | 主な列 | 用途 |
|---|---|---|
| `ConfigDocument` | `Type`, `Id` の複合 PK, `Json`, `Version` | 設定全般。種類は下の表のとおり |
| `IconAsset` | `Id` PK, `Name`, `ContentType`, `Data` | 登録したアイコン（256KB まで） |
| `UserView` | `Id` PK, `UserId`, `ScreenId`, `Kind`（条件、表示設定、今の表示設定）, `Name`, `Json`。`UserId, ScreenId, Kind, Name` UQ | 利用者が保存した条件と、一覧の表示設定 |
| `ConfigHistory` | `Id` PK, `EntityType`, `EntityId`, `Version`, `Json`, `ChangedBy`, `ChangedAt` | 設定の履歴。秘密の値は含めない |
| `DataChangeLog` | `Id` PK, `OperationId`, `UserId`, `ScreenId`, `RowKeyJson`, `Action`, `ChangesJson`, `Result`, `At` | 外部 DB への更新記録 |
| `AccessLog` | `Id` PK, `UserId`, `Path`, `Reason`, `At` | 拒否したアクセス |

`ConfigDocument` に入れる設定の種類は次のとおり。件数は多くても数百なので、全体をメモリに置いて使う。版番号、履歴、復元は、種類によらず同じ仕組みを使う。名前や URL の重複、参照先の有無は、保存の直前に設定全体で検査する。

| `Type` | 内容 |
|---|---|
| `AppSetting` | システムと認証の設定 |
| `Connection` | 外部 DB 接続。パスワードは暗号化 |
| `Screen` | 検索画面の定義と、グループごとの列と行の制限（3.1）。画面と制限の片方だけが古い版に戻らないよう、1 文書にまとめる |
| `Menu` | メニュー 1 項目。親、並び順、名前、色、アイコン、URL |
| `UserSource` | ユーザー属性の取得元。1 件だけ |
| `Group` | グループと、所属の決め方 |
| `AccessRules` | システムの利用許可・拒否。1 件だけ |
| `Permissions` | 対象（`Menu:{id}`、`Menu:*`、`Screen:{id}`、`Screen:*`、`Admin:*`）ごとの権限 |

- WAL モードを使い、書き込み待ちは 5 秒までとする。
- `Version` が画面を開いたときと違う場合は、設定の保存を拒否し、他の管理者が変更したことを知らせる。
- `DataChangeLog` は更新前に `Pending` で書き、結果に応じて `Succeeded` / `Failed` にする。外部 DB とは同じトランザクションにできないため、`Pending` のまま残った記録は「結果不明」と表示する。1 回の保存の行は同じ `OperationId` を持つ。`RowKeyJson` はキーの列と値（見せない列でも残す）。`ChangesJson` は、画面の設定 `edit.logValues` が真のときだけ元の値と新しい値を持ち、偽なら変えた列の名前だけを持つ。

## 3. 設定の形式

### 3.1 検索画面（`ConfigDocument` の `Screen`）

```json
{
  "schemaVersion": 1,
  "name": "受注一覧",
  "path": "/sales/orders",
  "connectionId": "01a29e21-…",
  "source": {
    "mode": "sql",
    "schema": null, "table": null,
    "withClause": "",
    "sql": "SELECT o.ORDER_NO, o.CUSTOMER, o.ORDER_DATE, o.AMOUNT FROM ORDERS o",
    "timeoutSeconds": 30,
    "keyColumns": ["ORDER_NO"]
  },
  "columns": [
    {
      "name": "ORDER_DATE", "label": "受注日", "type": "date", "dbType": "DATE", "format": "yyyy/MM/dd",
      "width": 110, "visible": true, "pinned": false,
      "filterable": true, "sortable": true, "filterExpression": null,
      "options": null, "aggregate": null,
      "editable": true,
      "validation": { "required": false, "maxLength": null, "min": "2020-01-01", "max": null }
    }
  ],
  "initialSort": [{ "column": "ORDER_NO", "direction": "desc" }],
  "paging": { "mode": "infinite", "pageSize": 100 },
  "showTotals": true,
  "restrictions": [
    { "groupId": "…", "hiddenColumns": ["AMOUNT"], "readOnlyColumns": [], "rowFilterSql": "DEPT_NAME = :department" }
  ],
  "edit": {
    "enabled": true, "allowInsert": true, "allowDelete": false,
    "mode": "auto", "table": null, "versionColumn": null,
    "insertSql": null, "updateSql": null, "deleteSql": null,
    "logValues": false,
    "plan": { "canEdit": true, "table": { "schema": "SALES", "name": "ORDERS" },
              "columnMap": { "AMOUNT": "AMOUNT" }, "readOnlyColumns": ["ORDER_NO"], "reasons": [], "generatedColumns": [] }
  }
}
```

- `type` は `text` / `number` / `date` / `dateTime` / `boolean`。`mode` は `table` / `sql`、`paging.mode` は `infinite` / `page`。
- `path` は検索画面の URL。メニューからは画面の ID でリンクするため、同じ画面を複数のメニューに置いても URL は 1 つになる。
- `keyColumns` は行を一意にする列。編集しない画面でも、続きの行を取るときの行の抜けと重複を防ぐために使う。
- `dbType` は試し実行と保存時の確認で得た DB の型。画面には返さない。
- `options` は `{ "items": [{ "value": "1", "label": "東京" }], "sql": null }` の形。`sql` があれば、選択肢を DB から取る。選択肢の SQL には行の制限が効かないため、行の制限がある人には、見られる行にある値だけを返す（一覧を `SELECT DISTINCT` で調べる）。
- `readOnlyColumns` は、そのグループの人に編集させない列。追加する行でも入力できない。
- `editable` は列ごとに編集を許すか。`validation` は編集した値の検査で、画面とサーバーで同じ規則と文言を使う。`maxLength` は文字の列、`min` と `max` は数値・日付・日時の列だけに効く（数値は `.` 区切り、日付は `2026-01-31`、日時は `2026-01-31T09:00`）。
- `edit.mode` は `auto`（自動で判定）/ `table`（`edit.table` を更新先にする）/ `sql`（`insertSql`、`updateSql`、`deleteSql` を使う）。
- `edit.plan` は、確かめる保存のたびにサーバーが実物の DB を調べて決め直す（6.1）。画面から送られた値は使わない。確かめない保存（接続できないとき）では空にし、確かめる保存をし直すまで編集できない。
- `edit.versionColumn` は、DB が更新のたびに自動で変える列（`rowversion`、トリガーで更新する更新日時など）。指定すると競合の確認にこの列を使う。
- 段階 5 で `gantt` を加える。省略されても読めるよう、新しい項目には既定値を持たせる。

### 3.2 検索条件 `FilterJson`

```json
{
  "schemaVersion": 1,
  "root": {
    "kind": "group", "op": "and",
    "items": [
      { "kind": "condition", "column": "ORDER_DATE", "operator": "gte", "values": ["2026-12-01"] },
      { "kind": "group", "op": "or", "items": [] }
    ]
  }
}
```

| 種類 | `operator` |
|---|---|
| 共通 | `eq` `ne` `isNull` `isNotNull` `in` |
| 文字 | `contains` `notContains` `startsWith` `notStartsWith` `endsWith` `notEndsWith` |
| 数値・日付 | `gte` `lte` `gt` `lt` `between` |
| 日付のみ | `today` `thisWeek` `thisMonth` `lastDays` `nextDays` |

上限は、深さ 5、条件 100 個、`in` の値 500 個、値の合計 2,000 個。空のグループは無視する。週の始まりは月曜日とし、日付の計算は設定画面「システム」の「地域」（`SystemSettings.TimeZone`、既定 `Asia/Tokyo`）で行う。

- 日時の比較は、入力の細かさに合わせた範囲とする。「10:30 と等しい」は 10:30:00 以上 10:31:00 未満。
- 文字の「空」には空文字も含める（Oracle は空文字と NULL を区別しないため、3 種類の DB で結果を揃える）。
- 大文字と小文字の区別は、接続先の DB の設定に従う。SQL Server（通常は区別しない）と Oracle・PostgreSQL（区別する）で結果が違うことを、設定画面に書く。

## 4. API

共通の決まり：

- 応答は JSON。エラーは RFC 9457 の Problem Details で返し、`traceId`（問い合わせ番号）を付ける。
- 書き込みを伴う要求には CSRF トークンを必須とする。
- 利用許可のない人には、`GET /api/session` を含む全 API で 403 と理由コード `system_access_denied` だけを返す。

### 4.1 利用者向け

| メソッドと URL | 内容 |
|---|---|
| `GET /api/session` | ユーザー ID、表示名、所属名、システム名、管理者か、CSRF トークン |
| `GET /api/routes/resolve?path=` | URL に対応する画面、パンくず |
| `GET /api/menus/{id}` | 閲覧できるメニュー項目だけを返す |
| `GET /api/screens/{id}` | 画面定義。SQL と接続情報は含めない。使える権限と、本人ができる編集（`edit`：編集・追加・削除できるか、編集できる列、追加で入力できる列、検査、更新の方法）を付ける。何もできなければ `edit` は `null` |
| `POST /api/screens/{id}/rows` | 条件、ソート、必要な列名、位置を渡して行を取得 |
| `POST /api/screens/{id}/count` | 件数 |
| `POST /api/screens/{id}/totals` | 合計 |
| `POST /api/screens/{id}/changes` | 追加・変更・削除をまとめて保存 |
| `POST /api/screens/{id}/export` | `xlsx` / `csv` を順次書き出し |
| `POST /api/screens/{id}/print-jobs` | 印刷内容を作り `jobId` を返す。10 分で消え、作った本人だけが開ける |
| `GET/POST/PUT/DELETE /api/screens/{id}/filters` | 保存した条件 |
| `GET /api/screens/{id}/options/{column}` | 選択肢を DB から取る列の選択肢 |
| `GET/POST/PUT/DELETE /api/screens/{id}/layouts` | 名前を付けた一覧の表示設定 |
| `PUT/DELETE /api/screens/{id}/layouts/current` | 今の表示設定。開き直したときに使う |

### 4.2 管理者向け

`/api/admin/` の下に、`settings`、`connections`、`menus`、`screens`、`icons`、`user-source`、`groups`、`access-rules`、`permissions`、`history` の取得・追加・変更・削除を置く。そのほかの操作は次のとおり。

| メソッドと URL | 内容 |
|---|---|
| `POST /connections/test` | 入力中の内容で接続テスト。保存前でもできる |
| `POST /screens/preview` | 保存前の定義で最大 50 行を試し実行し、列、型、キーの候補、警告を返す。行の制限は使わない |
| `GET /connections/{id}/tables?search=` | 表とビューの一覧（200 件まで） |
| `POST /screens/update-plan` | 保存前の定義で更新方法を判定し、判定の結果と、保存のときに実行する SQL（値はパラメーター名のまま）を返す |
| `GET /data-changes` | 外部 DB への変更の記録（結果は `succeeded` / `failed` / `unknown`） |
| `POST /screens`、`PUT /screens/{id}` | 保存の前に定義を 1 回実行して確かめる。SQL の誤りなら保存しない。編集を許可していれば、更新方法も判定して保存し、判定できなければ `edit.mode` の誤りにする。接続できないか時間切れのときだけ 409 `definition_unchecked` を返し、確認の後に `?unchecked=true` で保存できる（このとき更新方法は空にする） |
| `POST /user-source/preview` | 入力中の内容で、指定ユーザーの属性を取得 |
| `POST /groups/members/preview` | 入力中の内容で、所属者の確認（最大 200 人） |
| `POST /permissions/evaluate` | 指定ユーザーの判定結果と理由 |
| `POST /permissions/cache/clear` | 「すぐに反映」 |
| `PUT /menus/{id}/position` | メニューの並べ替えと階層の移動 |
| `GET /access-log` | 拒否したアクセスの記録 |
| `POST /history/{id}/restore` | 以前の版に戻す。戻した結果を新しい版として保存 |
| `POST /transfer/export`、`/transfer/import/preview`、`/transfer/import/apply` | 設定の書き出しと取り込み |

### 4.3 行の取得

```json
// 要求
{ "filter": { }, "sort": [{ "column": "ORDER_NO", "direction": "desc" }],
  "columns": ["ORDER_NO", "CUSTOMER", "ORDER_DATE", "AMOUNT"],
  "offset": 400, "limit": 200, "after": null }
// 応答
{ "rows": [["1001", "田中商店", "2026-12-01", "5000"]],
  "offset": 400, "nextAfter": "…", "hasMore": true }
```

- 値は、要求の `columns` の順の配列で返す。管理者が列を変えた直後に、値が別の列に表示されるのを防ぐ。見えない列や存在しない列を指定すると 400 を返す。
- 数値は桁落ちを防ぐため文字列で返す。
- 1 回に取る行は 1,000 まで（画面は 500 ずつ）。1 行多く取って `hasMore` を決める。
- 続きの行は `after`（最後の行のソート値と行を一意にする列の値を、本人・画面・条件に結び付けて暗号化したもの）で取り、離れた位置へ移ったときだけ `offset` を使う。大きな `offset` は遅くなるため。見せない列がキーのとき、その値が画面側から読めないよう、署名ではなく暗号化する。
- 画面の型と DB の型が食い違う並べ替え列や、時差を持つ型では `nextAfter` を返さず、`offset` で続ける。
- ソート列に NULL を含む場合の並びは、どの DB でも「NULL は最後」に統一する。
- 応答の `Server-Timing: db;dur=…` に DB の時間を入れる。画面側の処理時間を分けて測るため。
- 本人が編集・追加・削除のどれかをできる画面では、応答に `rowKeys`（行ごとの「行の印」）を加える。行の印は、キーの列と版の列の値を、本人・画面・画面の版に結び付けて暗号化したもの。見せない列がキーでも、その値は画面から読めない。キーの列と版の列は、見せない列でも SQL に加え、`rows` には含めない。画面の版が変わった後の行の印は使えず、409 `screen_changed` を返す。
- 検索画面の問い合わせは、画面ごとの制限時間（既定 30 秒、1〜300 秒）で打ち切る。画面が要求を取り消したときは、DB 側の問い合わせも止める。

## 5. SQL の組み立て

### 5.1 基本形

```sql
WITH …                                   -- withClause があるとき
SELECT q.* FROM ( 定義した SQL ) q
WHERE (行の制限) AND (検索条件)
ORDER BY ソート列, 主キー
```

`{{filter}}` を使う定義では、検索条件をその位置に差し込む。列名は `filterExpression` を使う。条件がないときは `1 = 1` に置き換える。

### 5.2 DB ごとの違い

| 項目 | SQL Server | Oracle（11g R2 以降） | PostgreSQL |
|---|---|---|---|
| 識別子 | `[name]` | `"NAME"` | `"name"` |
| パラメーター | `@p0` | `:p0`（名前で対応付け） | `@p0` |
| ページ分け | `OFFSET … FETCH NEXT` | `ROWNUM`（並べ替えた結果を内側に置く） | `LIMIT … OFFSET` |
| LIKE で無効にする文字 | `% _ [` | `% _` | `% _` |
| 空文字 | 空文字のまま | NULL と同じ | 空文字のまま |
| NULL も含めた比較 | `EXISTS (SELECT a INTERSECT SELECT b)` | `DECODE(a, b, 1, 0) = 1` | `IS NOT DISTINCT FROM` |

- LIKE には必ず `ESCAPE` を付ける。
- 否定の条件は `(列 IS NULL OR 列 <> 値)` の形にする。
- 日時の列に日付だけで「等しい」を指定した場合は、`>= 当日 AND < 翌日` に置き換える。「以下」も翌日未満とする。
- 組み込みパラメーターは `:userId`、`:displayName`、`:department`、`:today`。定義では DB によらずこの書き方に統一し、実行時に変換する。文字列リテラルとコメントの中は変換しない。
- 管理者の SQL は、1 文だけの SELECT であることを保存時に検査する。検査は誤りを防ぐためのもので、実際の防御は参照専用の DB アカウントで行う。

## 6. 保存

### 6.1 更新方法の自動判定

1. 管理者の SQL を、検索のように包まずに `CommandBehavior.KeyInfo | SchemaOnly` で読み、列の元の表と元の列名を得る（実行はしない）。Oracle は包むと元の表が分からなくなり、SQL Server は別名のない列の元の列名を空で返すため、空なら結果の列名を元の列名とみなす。
2. 元の表の列、主キー、計算列と自動採番列は、ドライバーの情報ではなく、DB のカタログ（SQL Server の `sys.columns`、Oracle の `ALL_TAB_COLS` と `ALL_CONSTRAINTS`、PostgreSQL の `pg_attribute` と `pg_index`）から調べる。Oracle 11g は主キーを返さず、PostgreSQL と Oracle は計算列を示さないため。
3. 列がすべて同じ表に由来し、その表の主キーがすべて結果に含まれ、行を一意にする列（`keyColumns`）と主キーが一致するか確かめる。
4. 満たせば自動更新とし、生成した SQL を設定画面に出す。満たさなければ理由を示し、「更新先の表を指定する」か「更新の SQL を書く」を求める。

行を一意にする列、計算列、自動採番列、長い文字の列（`nvarchar(max)`、`CLOB`）は、自動で編集不可にする。行を一意にする列は、追加する行でだけ入力できる。

### 6.2 保存の手順

1. 編集権限（画面のボタンの有無に頼らず、保存のたびに確かめる）、列の制限、入力チェック、1 回 1,000 行までを確認する。誤りは 422 `validation_failed` と、行と列ごとの理由（`errors: [{ clientId, column, message }]`）で返す。
2. 行の印を復号し、本人・画面・画面の版が合わなければ 409 `screen_changed` を返す。
3. `DataChangeLog` に `Pending` で書いてから、更新用の接続（なければ参照用）でトランザクションを始める。
4. 削除、変更、追加の順に実行する。`WHERE` は「キー AND 競合の確認」とする。行の制限がある人は、実行の前に「その行が見られる範囲にあるか」、変更と追加の後に「見られる範囲に残るか」を同じトランザクションの中で確かめる。
5. 影響した行が 1 行でなければ、現在の値を読み直して次のどれかに分類する：競合、削除済み、範囲の外、失敗。2 行以上なら失敗とする。
6. 1 件でも問題があれば全件を取り消し、行ごとの結果を返す。DB のエラーの文言は表や制約の名前を含むため、ログにだけ残し、画面には問い合わせ番号を返す。
7. すべて成功したら確定し、変更した行だけを読み直して返す。追加がある画面と、版の列がある画面は `reload: true` を返し、画面は同じ条件で読み直す（追加した行の位置が分からないため／版の列は保存で変わり、行の印が古くなるため）。確定の途中で接続が切れたときは、確定したかが分からないので 500 を返し、記録は `Pending`（結果不明）のまま残す。

競合の確認には `versionColumn` を使い、指定がなければ変更した列の元の値を、DB の型のパラメーターに直して NULL も含めて比べる（`CHAR` は末尾の空白を除き、Oracle の空文字は NULL とみなす）。

```json
// 200 の応答
{ "rows": [{ "clientId": "…", "outcome": "saved", "message": null, "conflicts": [],
             "values": { "ORDER_NO": "1002", "AMOUNT": "9000" } }],
  "reload": false }
// 409 の応答（保存できなかった行だけ）
{ "code": "conflict", "detail": "保存できなかった行があるため、すべて取り消しました。", "rows": [
  { "clientId": "…", "outcome": "conflict", "message": "ほかの人が変更しました。",
    "conflicts": [{ "name": "AMOUNT", "original": "8000", "current": "8500", "yours": "9000" }], "values": null }
] }
```

`outcome` は `saved` / `conflict` / `deleted` / `outOfRange` / `failed`。`clientId` は画面が付けた行の名前（既存の行は行の印、追加した行は `new:` と連番）。

画面では行ごとに「相手の値を使う」「自分の値で上書きする」を選ぶ。上書きを選んだ場合は、現在の値を新しい元の値として保存し直す。

更新用 SQL を指定した場合は、`:列名` で新しい値（変えていない列は読み込んだときの値）、`:old_列名` で元の値を使える。キーと版の列の `:old_列名` は行の印の値を使う。影響した行数の決まりは同じとする。行の制限がある人と、見せない列（キーと版の列を除く）を使う画面では、範囲を確かめられないため、SQL で更新する画面を編集できない。

## 7. 権限の判定

### 7.1 システムの利用許可

```
設定ファイルで指定した管理者 → 許可
利用許可の「拒否」に、本人または所属グループが当てはまる → 拒否
「拒否」に使うグループを判定できない → 拒否
利用許可の「許可」に、本人または所属グループが当てはまる → 許可
それ以外 → 拒否
```

### 7.2 グループの決定

| 方法 | 設定 | 判定 |
|---|---|---|
| SQL（1 人ずつ） | `SELECT 1 FROM … WHERE USER_ID = :userId` | 1 行以上返れば所属 |
| SQL（一覧） | `SELECT USER_ID FROM …` | 結果に本人がいれば所属 |
| 属性の条件 | 検索条件と同じ形式 | 条件に当てはまれば所属 |
| 直接指定 | ユーザー ID の一覧 | 一致すれば所属。大文字と小文字は区別しない |
| 他のグループ | グループの一覧 | どれかに所属していれば所属 |

グループ同士の循環は保存時に検査して拒否する。判定結果はユーザーごとにメモリへ保持する。

### 7.3 メニューと検索画面の権限

権限の種類は `view` `edit` `insert` `delete` `export` `print`。

```
対象 = その画面自身
繰り返し：
  本人への設定がある            → 拒否があれば拒否、なければ許可
  所属グループへの設定がある    → 拒否があれば拒否、なければ許可
  対象 = 1 つ上（メニューは親メニュー、検索画面は「すべての検索画面」）
上がなくなったら → 拒否
```

- 「拒否」に使うグループを、DB の障害などで判定できないときは拒否とする。
- `view` が拒否なら、ほかの権限もすべて拒否とする。
- メニューと検索画面の権限は別々に判定する。検索画面へのリンクは、**リンク先も閲覧できるときだけ**表示する。
- メニューを隠しただけでは検索画面の URL は閉じない。検索画面自体の権限で判定する。
- 設定画面は、「設定画面の利用」を許可したユーザーとグループだけが使える。

### 7.4 列と行の制限

- 複数のグループに所属する場合、列の制限はすべて合わせて適用し、行の制限は `AND` でつなぐ。広い範囲を見せたい人は、制限のないグループに分けて管理する。
- 隠した列は、画面定義、検索条件、ソート、合計、出力、印刷のすべてから除く。
- 行の制限は、検索、件数、合計、出力、保存のすべてに適用する。

### 7.5 判定の例

| 設定 | ユーザー | 結果 |
|---|---|---|
| 「すべての検索画面」で全社員に閲覧を許可 | 田中（全社員） | 全検索画面を閲覧できる |
| 上に加え、「得意先検索」で派遣社員に閲覧を拒否 | 高橋（全社員、派遣社員） | 得意先検索だけ見られない |
| 上に加え、「得意先検索」で高橋に閲覧を許可 | 高橋 | 本人への設定が優先され、閲覧できる |

## 8. 画面側の設計

### 8.1 構成

```
src/
  app/        ルーティング、レイアウト、セッション
  ui/         ボタン、入力欄、ダイアログ、メニュー、タブ、通知
  features/
    menu/     search/    print/    admin/
  grid/       一覧グリッド（検索画面に依存しない独立部品）
  gantt/      ガント（日付計算と描画）
  api/        API 呼び出しと型
```

ダイアログは標準の `<dialog>`、メニューや吹き出しは Popover API を使う。

### 8.2 一覧グリッド

| 部分 | 設計 |
|---|---|
| 行の描画 | 高さ 30px 固定。見えている範囲と前後 10 行だけを描画 |
| 列の描画 | 見えている列と、固定した列だけを描画 |
| 行の取得 | 200 行単位。前後 5 単位まで保持し、離れたものから捨てる |
| 変更の保持 | 行の主キーをキーにして、行データとは別に保持 |
| 読み込み中の行 | 灰色の仮表示。素早いスクロールでは、止まってから 80 ミリ秒後に取得 |
| 読み上げ対応 | `role="grid"`、`aria-rowcount`、`aria-rowindex`、`aria-colindex` |

### 8.3 セルの状態と操作

一覧には「参照のみ」と「編集中」の状態がある。

| 状態 | 表示するボタン | できること |
|---|---|---|
| 参照のみ（初期状態） | 編集開始（編集・追加・削除のどれかの権限がある場合） | セルの選択とコピー |
| 編集中 | 保存、元に戻す、編集終了、行を追加、行を削除（権限に応じて） | 下の表の操作、ガントのドラッグ |

- 状態は画面を開くたびに「参照のみ」から始め、保存はしない。再検索しても編集中のままとする。
- 権限の確認は、編集開始の操作に頼らず、保存のたびにサーバーで行う。

編集中のセルの状態は次のとおり。

```
未選択 ──クリック──▶ 選択 ──もう一度クリック / F2 / 文字入力──▶ 編集中
                       ▲                                        │
                       └── Enter・Tab で確定 / Esc で取り消し ──┘
```

| 操作 | 選択中 | 編集中 |
|---|---|---|
| 矢印 | セルを移動 | 文字の中を移動 |
| Tab / Shift+Tab | 次・前のセル | 確定して次・前のセル |
| Enter | 下のセル | 確定して下のセル |
| Esc | 選択を解除（次の Tab で一覧の外へ） | 変更を取り消す |
| Delete | 値を空にする | 文字を削除 |

ダブルクリックは「選択して編集」と同じ結果になる。日本語を 1 文字目から変換できるよう、選択中のセルに透明な入力欄を重ねてフォーカスを置く。変換中のキー（`isComposing`）は一覧の操作に使わない。

- 編集中の Tab は、確定して次の**編集できる**セルへ移る。選択中の Tab は、編集できないセルも含めて次のセルへ移る。
- 日付と日時の列は日付の入力欄、選択肢のある列は一覧から選ぶ欄を出す（選んだ時点で確定）。真偽の列は入力欄を出さず、Space と F2 で「はい」「いいえ」を切り替える。
- 編集できないセルでは編集に入らず、理由（「この列は編集できません。」など）を読み上げる。
- 変更したセルは色と「●」、追加する行は「＋」、削除する行は取り消し線と「－」で示し、読み上げは `aria-description`（「変更あり」「追加する行」「削除する行」）で伝える。入力の誤りは、確定の時に赤い枠と理由（`title`）で示す（確定は止めない）。
- 追加した行は一覧の先頭に出し、保存するまで並べ替えの対象にしない。変更の控えは行の印で持つため、行がメモリから外れて読み直されても残る。
- 保存できなかったときは、控えを残したまま行とセルに印を付け、最初の問題の行へ移り、帯に最初の理由を出す。競合した行は、行ごとに「読み込んだときの値」「相手の値」「自分の値」を並べ、「相手の値を使う」「自分の値で上書きする」を選んでもらう。
- 未保存の変更があるとき、再検索、画面の移動、タブを閉じる、編集終了の前に確かめる。並べ替えとページの移動では控えを残す。合計は全件の値で、未保存の変更を含めない（帯にそう出す）。

### 8.4 表示設定

変更から 1 秒後にサーバーへ自動保存する。名前付きの設定は、保存を押したときだけ更新する。「リセット」は管理者が決めた初期状態に戻す。

### 8.5 ガント

- 横位置は `(日付 − 表示開始日) × 1 日の幅`。1 日の幅は、日 28px、週 10px、月 4px。
- 表示期間は、検索結果全体の最小日と最大日（合計と同じ非同期処理で取得）に、前後 7 日を加える。
- 終了日は当日を含む。1 日だけの予定も 1 日分の幅で描く。
- 開始日より前に終了日を動かせない。値がない日付は描画しない。
- ドラッグはマウスとキーボードの両方に対応する。線を選んで左右キーで 1 日移動、Shift と左右キーで終了日だけを伸縮する。
- ドラッグ中は画面だけを動かし、離したときにセルの未保存の変更にする。

## 9. 印刷と出力

- 印刷は A4・A3 の縦横に対応する。見出しは `<thead>` で各ページに繰り返し、ページ番号は CSS の `@page` で付ける。
- 列の合計幅が用紙を超える場合は 60% まで自動で縮め、それでも入らなければ列を分けて次のページに送る。
- Excel は値を文字・数値・日付の型付きで書き、数式としては書かない。
- CSV は RFC 4180 に従う。`=` `+` `-` `@` で始まる文字の値は、表計算ソフトで数式として動くおそれがあるため、出力時に無害化するかをシステム設定で選べる（既定はそのまま出力）。
- 出力中に接続が切れたら、外部 DB への問い合わせも取り消す。

## 10. 認証

| 項目 | Windows 認証 | Entra ID |
|---|---|---|
| 方式 | IIS の Windows 認証（Negotiate） | OpenID Connect とサーバー側の Cookie |
| 元の ID | `DOMAIN\user` | `preferred_username` または `oid` |
| 設定 | ID の変換規則 | テナント ID、クライアント ID、秘密の値、ID の変換規則 |

変換規則は「ドメインを除く」「`@` より前を使う」「大文字・小文字に統一」の組み合わせとし、設定画面で変換結果を試せる。Entra ID の `preferred_username` は変更されることがあるため、変わらない ID が必要な場合は `oid` を使い、ユーザー属性の SQL で社内のユーザー ID に対応付ける。

### 10.1 配置

- **サブフォルダー**：画面の配信時に、アクセスされた URL から `<base href>` を書き込む。API、画像、画面遷移の URL はすべてこれを基準にする。
- **Cookie**：IIS の URL は大文字と小文字を区別しないが、Cookie のパスは区別する。そのためパスは `/` とし、名前にアプリの場所を含めて他のアプリと分ける。
- **データの置き場所**：`Storage:DataDirectory` で指定する。省略時は `%ProgramData%\DataViewer\{発行先のフォルダー名}` とする。その中の `appsettings.local.json` を、最も優先する設定として読む。
- **保存先の種類**：`Storage:Provider` で `Sqlite` / `SqlServer` を選ぶ。`SqlServer` の実装は段階 7 で行い、それまでは起動時に未対応と知らせる。
- **発行**：Web Deploy の発行設定を用意する。パスワードはファイルに保存しない。

## 11. エラーとログ

| 状況 | 画面の動き |
|---|---|
| 入力エラー | 該当セルに印を付け、理由を表示 |
| 競合 | 競合の確認ダイアログ |
| 問い合わせの時間切れ | 条件を絞るよう案内し、条件は残す |
| 外部 DB に接続できない | 接続名と問い合わせ番号を表示 |
| 認証の期限切れ | 未保存の変更を残したまま、再ログインを案内 |
| その他 | 問い合わせ番号だけを表示 |

ログは 1 日 1 ファイル、30 日分残す。SQL は記録し、パラメーターの値は既定で記録しない。

## 12. 段階ごとの完了条件

| 段階 | 完了条件 |
|---|---|
| 1. 土台 | レイアウトが表示され、認証方式を設定で切り替えられる。サブフォルダーで動く。全テストが通る |
| 2. 設定とメニュー | 7 章の判定がすべてテストされ、利用許可のない人が何も見られない |
| 3. 検索と一覧 | 全比較 × 全型 × 3 種類の DB のテストが通り、10 万行で性能目標を満たす |
| 4. 編集 | 自動判定、競合、全件取り消しが 3 種類の DB で通る |
| 5. ガント | 一覧とずれずにスクロールし、ドラッグの結果が保存できる |
| 6. 出力 | 10 万行の Excel と CSV を、サーバーのメモリを使い切らずに出力できる |
| 7. 移行と仕上げ | 設定を書き出して別環境に取り込める。Windows Server で SSO を確認済み |

## 13. 未決定のこと

| 項目 | 決める時期 | 影響 |
|---|---|---|
| 旧 XML の項目との対応 | XML の入手後 | 設定形式と変換処理 |
| ユーザー情報を持つ DB と SQL の例 | 段階 2 の開始前 | 設定例とテストデータ |
| 本番の Windows Server と IIS の版 | IIS への初回発行の前 | 配置手順 |
| ソース管理の置き場所（GitHub など） | 段階 2 の開始前 | 自動テストの仕組み |
| App Service での .NET 11 の対応状況 | 段階 7 の開始前 | 未対応なら実行環境を同梱して発行する |
