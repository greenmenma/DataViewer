import { RULE_NAMES } from '../groups/RuleFields';
import { RIGHTS } from '../permissions/rights';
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
  parentId: '親のメニュー',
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
};

const YES_NO = { true: 'はい', false: 'いいえ' };

/** 決まった言葉だけが入る項目。名前や SQL の中身は書き換えない。 */
const WORDS: Record<string, Record<string, string>> = {
  showConfidential: YES_NO,
  integratedSecurity: YES_NO,
  trustServerCertificate: YES_NO,
  effect: EFFECT_LABELS,
  right: RIGHTS,
  type: { user: 'ユーザー', group: 'グループ' },
  kind: RULE_NAMES,
  op: { and: 'すべてに当てはまる', or: 'どれかに当てはまる' },
  operator: Object.fromEntries(TEXT_OPERATORS.map((x) => [x.key, x.label])),
  column: KNOWN_ATTRIBUTES,
  mapping: KNOWN_ATTRIBUTES,
  provider: { sqlServer: 'SQL Server', oracle: 'Oracle', postgreSql: 'PostgreSQL' },
  linkType: { page: '下位メニューのページ', url: '外部の URL' },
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
