import type { OptionLabels } from '../../grid/Grid';
import { operatorsFor } from './operators';
import type { FilterColumn, FilterGroup, FilterNode } from './types';

/** 何もないときの文。印刷の見出しに入れる。 */
export const NO_CONDITION = '条件なし';

/** サーバーが受け取る条件の文の長さの上限（PrintJobsApi と同じ）。 */
export const MAX_CONDITION_LENGTH = 2_000;

/** 一覧の値を書く数。残りは件数だけにする。 */
const MAX_LISTED = 10;

/**
 * 条件を文にする。比較の言葉は operators.ts と同じ。印刷の見出しに入れる。
 * 例：「受注日 が 2026/10/01 以降、かつ（顧客名 が 田中 を含む、または 状態 が 未出荷 と等しい）」
 */
export function describeFilter(filter: FilterGroup, columns: FilterColumn[], optionLabels: OptionLabels): string {
  const byName = new Map(columns.map((x) => [x.name, x]));
  const text = describeGroup(filter, byName, optionLabels, true) || NO_CONDITION;
  // 利用者が書いた文ではないため、長すぎて印刷できないことがないよう末尾を切る
  return text.length > MAX_CONDITION_LENGTH ? `${text.slice(0, MAX_CONDITION_LENGTH - 1)}…` : text;
}

function describeGroup(group: FilterGroup, columns: Map<string, FilterColumn>, labels: OptionLabels, isTop: boolean): string {
  const parts = group.items.map((x) => describeNode(x, columns, labels)).filter((x) => x !== '');
  if (parts.length === 0) return '';
  // つなぎの言葉の後には空白を入れる（括弧の前は入れない）
  const joiner = group.op === 'and' ? '、かつ' : '、または';
  const text = parts.reduce((all, x) => `${all}${joiner}${x.startsWith('（') ? '' : ' '}${x}`);
  return isTop || parts.length === 1 ? text : `（${text}）`;
}

function describeNode(node: FilterNode, columns: Map<string, FilterColumn>, labels: OptionLabels): string {
  if (node.kind === 'group') return describeGroup(node, columns, labels, false);
  const column = columns.get(node.column) ?? { name: node.column, label: node.column };
  const operator = operatorsFor(column).find((x) => x.key === node.operator);
  const value = (text: string | undefined) => valueText(text ?? '', column, labels[column.name]);
  const [first, second] = node.values;
  if (column.type === 'boolean' && node.operator === 'eq') return `${column.label} が ${value(first)}`;
  switch (node.operator) {
    case 'lastDays':
      return `${column.label} が直近 ${first ?? ''} 日（今日を含む）`;
    case 'nextDays':
      return `${column.label} がこれから ${first ?? ''} 日（今日を含む）`;
  }
  const label = operator?.label ?? node.operator;
  switch (operator?.input) {
    case 'none':
      return `${column.label} ${label}`;
    case 'range':
      return `${column.label} が ${value(first)}〜${value(second)} ${label}`;
    case 'list': {
      const shown = node.values.slice(0, MAX_LISTED).map(value).join('、');
      const rest = node.values.length - MAX_LISTED;
      return `${column.label} が ${shown}${rest > 0 ? `…ほか ${rest} 件` : ''} ${label}`;
    }
    default:
      return `${column.label} が ${value(first)} ${label}`;
  }
}

/** 選択肢は表示名、日付は「2026/10/01」、日時は「2026/10/01 10:30」、真偽は「はい」「いいえ」。 */
function valueText(text: string, column: FilterColumn, labels: ReadonlyMap<string, string> | undefined): string {
  const option = column.options?.find((x) => x.value === text)?.label ?? labels?.get(text);
  if (option !== undefined) return option;
  switch (column.type) {
    case 'boolean':
      return text === 'true' ? 'はい' : text === 'false' ? 'いいえ' : text;
    case 'date':
    case 'dateTime': {
      const match = /^(\d{4})-(\d\d)-(\d\d)(?:[T ](\d\d:\d\d))?/.exec(text);
      return match ? `${match[1]}/${match[2]}/${match[3]}${match[4] ? ` ${match[4]}` : ''}` : text;
    }
    default:
      return text;
  }
}
