import type { ColumnType } from '../../grid/types';
import { operatorsFor } from './operators';
import type { FilterColumn, FilterCondition, FilterGroup, FilterNode } from './types';

const DATE = /^(\d{4})[-/.年](\d{1,2})[-/.月](\d{1,2})日?(?:[T ]+(\d{1,2}):(\d{2})(?::(\d{2}))?)?$/;
const ISO_DATE = /^\d{4}-\d\d-\d\d(T\d\d:\d\d(:\d\d)?)?$/;

const findColumn = (columns: FilterColumn[], name: string) =>
  columns.find((x) => x.name === name) ?? columns.find((x) => x.name.toLowerCase() === name.toLowerCase());

const inputOf = (condition: FilterCondition, column: FilterColumn | undefined) =>
  column && operatorsFor(column).find((x) => x.key === condition.operator)?.input;

/** 全角の数字や、Excel から貼り付けた日付を、検索に使える形に直す。直せなければそのまま返す。 */
export function normalizeValue(type: ColumnType, text: string): string {
  if (type === 'number') {
    const match = /^([+-]?)(\d*)(?:\.(\d*))?$/.exec(text.normalize('NFKC').replace(/[\s,¥]/g, '').replace(/[−ー―]/, '-'));
    if (!match || !(match[2] || match[3])) return text.trim();
    return `${match[1] === '-' ? '-' : ''}${match[2] || '0'}${match[3] ? `.${match[3]}` : ''}`;
  }
  if (type === 'date' || type === 'dateTime') {
    const match = DATE.exec(text.normalize('NFKC').trim());
    if (!match) return text.trim();
    const [, year, month, day, hour, minute, second] = match;
    const date = `${year}-${month!.padStart(2, '0')}-${day!.padStart(2, '0')}`;
    const isMidnight = Number(hour) === 0 && Number(minute) === 0 && Number(second ?? 0) === 0;
    if (hour === undefined || (type === 'date' && isMidnight)) return date;
    return `${date}T${hour.padStart(2, '0')}:${minute}${second ? `:${second}` : ''}`;
  }
  return text;
}

/** 条件ごとに直し、null を返したものは除く。中身がなくなったまとまりも除く。 */
function mapConditions(group: FilterGroup, change: (condition: FilterCondition) => FilterCondition | null): FilterGroup {
  const items = group.items.flatMap((x): FilterNode[] => {
    if (x.kind === 'condition') {
      const changed = change(x);
      return changed ? [changed] : [];
    }
    const inner = mapConditions(x, change);
    return inner.items.length > 0 ? [inner] : [];
  });
  return { ...group, items };
}

/** 検索や保存に使う形にする。値を入れていない条件は除く。 */
export function prepareFilter(filter: FilterGroup, columns: FilterColumn[]): FilterGroup {
  return mapConditions(filter, (condition) => {
    const column = findColumn(columns, condition.column);
    const input = inputOf(condition, column);
    if (input === 'none') return condition;
    if (condition.values.every((x) => !x)) return null;
    const type = input === 'days' ? 'number' : (column?.type ?? 'text');
    return { ...condition, values: condition.values.map((x) => normalizeValue(type, x)) };
  });
}

/** 検索する前に分かる誤り。なければ null。 */
export function checkFilter(filter: FilterGroup, columns: FilterColumn[]): string | null {
  for (const item of filter.items) {
    const error = item.kind === 'group' ? checkFilter(item, columns) : checkCondition(item, findColumn(columns, item.column));
    if (error) return error;
  }
  return null;
}

function checkCondition(condition: FilterCondition, column: FilterColumn | undefined): string | null {
  if (!column) return `「${condition.column}」という項目はありません。`;
  const { values } = condition;
  switch (inputOf(condition, column)) {
    case undefined:
      return `「${column.label}」では使えない比較です。`;
    case 'none':
      return null;
    case 'days':
      return /^\d{1,4}$/.test(values[0] ?? '') && Number(values[0]) >= 1 && Number(values[0]) <= 3650
        ? null
        : `「${column.label}」の日数は 1〜3650 で入力してください。`;
    case 'range':
      if (values.length < 2 || values.some((x) => !x)) return `「${column.label}」の範囲は、両方の値を入力してください。`;
  }
  if (column.type === 'number' && !values.every((x) => /^-?\d+(\.\d+)?$/.test(x))) {
    return `「${column.label}」には数値を入力してください。`;
  }
  if ((column.type === 'date' || column.type === 'dateTime') && !values.every((x) => ISO_DATE.test(x))) {
    return `「${column.label}」には正しい日付を入力してください。`;
  }
  return null;
}

/** 今の画面で使える条件と、使えない条件に分ける。 */
export function splitFilter(filter: FilterGroup, columns: FilterColumn[]): { filter: FilterGroup; missing: FilterCondition[] } {
  const missing: FilterCondition[] = [];
  const usable = mapConditions(filter, (condition) => {
    if (inputOf(condition, columns.find((x) => x.name === condition.column))) return condition;
    missing.push(condition);
    return null;
  });
  return { filter: usable, missing };
}
