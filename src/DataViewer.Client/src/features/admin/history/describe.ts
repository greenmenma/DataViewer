import { RULE_NAMES } from '../groups/RuleFields';
import { RIGHTS } from '../permissions/rights';
import { AGGREGATE_NAMES, TYPE_NAMES } from '../screens/screenTypes';
import { KNOWN_ATTRIBUTES } from '../shared/attributes';
import { TEXT_OPERATORS } from '../../../ui/filter/operators';
import { EFFECT_LABELS } from '../shared/subjects';

/** 設定の項目名を、画面の言葉に直す。 */
const NAMES: Record<string, string> = {
  name: '名前',
  description: '説明',
  systemName: 'システム名',
  showConfidential: '機密表示',
  confidentialText: '機密表示の文字',
  timeZone: '地域',
  provider: '種類',
  host: 'サーバー',
  port: 'ポート',
  database: 'データベース',
  integratedSecurity: 'Windows 認証',
  trustServerCertificate: '証明書を確かめない',
  read: '参照用',
  write: '更新用',
  userName: 'ユーザー名',
  parentId: '親のフォルダー',
  sortOrder: '並び順',
  backColor: '背景色',
  foreColor: '文字色',
  iconId: 'アイコン',
  linkType: '開くもの',
  target: 'URL',
  items: '内訳',
  connectionId: '接続',
  sql: 'SQL',
  mapping: '列',
  rules: '決め方',
  kind: '種類',
  userIds: 'ユーザー ID',
  groupIds: 'グループ',
  condition: '条件',
  op: 'つなぎ方',
  column: '項目',
  operator: '比較',
  values: '値',
  entries: '権限',
  subject: '相手',
  type: '種類',
  id: 'ID',
  effect: '結果',
  right: '操作',
  path: 'URL',
  source: '検索の定義',
  mode: '方式',
  schema: '所有者（スキーマ）',
  table: '表かビュー',
  withClause: 'WITH 句',
  timeoutSeconds: '制限時間（秒）',
  keyColumns: '行を一意にする列',
  columns: '列',
  label: '表示名',
  dbType: 'DB の型',
  format: '書式',
  width: '幅',
  visible: '表示',
  pinned: '左に固定',
  filterable: '検索条件に使う',
  sortable: '並べ替えに使う',
  filterExpression: '内側の列名',
  options: '選択肢',
  value: '値',
  aggregate: '集計',
  initialSort: '初期の並び順',
  direction: '向き',
  paging: '続きの表示',
  pageSize: '1 ページの行数',
  showTotals: '合計の行',
  restrictions: '列と行の制限',
  groupId: 'グループ',
  hiddenColumns: '見せない列',
  readOnlyColumns: '編集させない列',
  rowFilterSql: '見られる行の条件',
  schemaVersion: '設定の形式',
  inherits: '引き継ぐ',
  baseColor: 'ベースの色',
  searchOnOpen: '開いたときに検索',
  display: '表示の置き換え',
  link: 'リンク',
  url: 'URL',
  newTab: '別のタブで開く',
};

const YES_NO = { true: 'はい', false: 'いいえ' };

/** 決まった言葉だけが入る項目。名前や SQL の中身は書き換えない。 */
const WORDS: Record<string, Record<string, string>> = {
  showConfidential: YES_NO,
  integratedSecurity: YES_NO,
  trustServerCertificate: YES_NO,
  effect: EFFECT_LABELS,
  right: RIGHTS,
  visible: YES_NO,
  pinned: YES_NO,
  filterable: YES_NO,
  sortable: YES_NO,
  showTotals: YES_NO,
  inherits: YES_NO,
  searchOnOpen: YES_NO,
  newTab: YES_NO,
  source: { sql: 'マスタの名前', directoryName: 'Active Directory の表示名', directoryDepartment: 'Active Directory の所属名' },
  type: { user: 'ユーザー', group: 'グループ', ...TYPE_NAMES },
  aggregate: AGGREGATE_NAMES,
  direction: { asc: '昇順', desc: '降順' },
  mode: { table: '表かビューを選ぶ', sql: 'SQL を書く', infinite: 'スクロールで続きを読む', page: 'ページを切り替える' },
  kind: RULE_NAMES,
  op: { and: 'すべてに当てはまる', or: 'どれかに当てはまる' },
  operator: Object.fromEntries(TEXT_OPERATORS.map((x) => [x.key, x.label])),
  column: KNOWN_ATTRIBUTES,
  mapping: KNOWN_ATTRIBUTES,
  provider: { sqlServer: 'SQL Server', oracle: 'Oracle', postgreSql: 'PostgreSQL' },
  linkType: { page: 'フォルダー', screen: '検索画面', url: '外部の URL' },
};

/** 条件の入れ子を区別するためだけの種類。見せても役に立たない。 */
const FILTER_KINDS = new Set<unknown>(['group', 'condition']);

export interface DiffRow {
  path: string;
  before: string;
  after: string;
}

/**
 * 変更前後を、項目ごとの行に並べる。
 * @param nameOf 内部の ID を名前に直す。知らない ID なら undefined
 */
export function diffRows(before: unknown, after: unknown, nameOf: (id: string) => string | undefined): DiffRow[] {
  const show = (key: string, value: unknown) => {
    const text = value === null || value === undefined ? '' : String(value);
    return nameOf(text) ?? WORDS[key]?.[text] ?? text;
  };

  const flatten = (value: unknown, path: string, key: string): [string, string][] => {
    if (Array.isArray(value)) {
      return value.flatMap((x, i) => flatten(x, `${path} ${i + 1}`, key));
    }
    if (value !== null && typeof value === 'object') {
      return Object.entries(value)
        .filter(([k, v]) => !(k === 'kind' && FILTER_KINDS.has(v)))
        .flatMap(([k, v]) => {
          // 列の対応は、列名そのものが見出しになる
          const label = key === 'mapping' ? `「${k}」` : (NAMES[k] ?? k);
          return flatten(v, path ? `${path}・${label}` : label, key === 'mapping' ? key : k);
        });
    }
    return [[path, show(key, value)]];
  };

  const old = new Map(flatten(before ?? {}, '', ''));
  const now = new Map(flatten(after ?? {}, '', ''));
  return [...new Set([...now.keys(), ...old.keys()])]
    .map((path) => ({ path, before: old.get(path) ?? '', after: now.get(path) ?? '' }))
    .filter((x) => x.before || x.after);
}
