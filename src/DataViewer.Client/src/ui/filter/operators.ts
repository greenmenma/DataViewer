import type { FilterColumn } from './types';

export interface FilterOperator {
  key: string;
  label: string;
  /** 値の入れ方。 */
  input: 'none' | 'one' | 'range' | 'list' | 'days';
}

const op = (key: string, label: string, input: FilterOperator['input'] = 'one'): FilterOperator => ({ key, label, input });

const EMPTY = [op('isNull', 'が空', 'none'), op('isNotNull', 'が空でない', 'none')];
const EQUAL = [op('eq', 'と等しい'), op('ne', 'と等しくない')];
const LIST = op('in', 'のいずれか', 'list');

export const TEXT_OPERATORS: FilterOperator[] = [
  ...EQUAL,
  op('contains', 'を含む'),
  op('notContains', 'を含まない'),
  op('startsWith', 'で始まる'),
  op('notStartsWith', 'で始まらない'),
  op('endsWith', 'で終わる'),
  op('notEndsWith', 'で終わらない'),
  LIST,
  ...EMPTY,
];

const NUMBER_OPERATORS: FilterOperator[] = [
  ...EQUAL,
  op('gte', '以上'),
  op('lte', '以下'),
  op('gt', 'より大きい'),
  op('lt', 'より小さい'),
  op('between', 'の範囲', 'range'),
  LIST,
  ...EMPTY,
];

const DATE_OPERATORS: FilterOperator[] = [
  ...EQUAL,
  op('gte', '以降'),
  op('lte', '以前'),
  op('gt', 'より後'),
  op('lt', 'より前'),
  op('between', 'の範囲', 'range'),
  op('today', 'が今日', 'none'),
  op('thisWeek', 'が今週（月曜から）', 'none'),
  op('thisMonth', 'が今月', 'none'),
  op('lastDays', 'が直近の日数（今日を含む）', 'days'),
  op('nextDays', 'がこれからの日数（今日を含む）', 'days'),
  LIST,
  ...EMPTY,
];

const BOOLEAN_OPERATORS = [op('eq', 'が'), ...EMPTY];
const OPTION_OPERATORS = [...EQUAL, LIST, ...EMPTY];

/** その項目の型と選択肢に合う比較。先頭が既定。 */
export function operatorsFor({ type = 'text', options }: Pick<FilterColumn, 'type' | 'options'>): FilterOperator[] {
  if (type === 'boolean') return BOOLEAN_OPERATORS;
  if (options) return OPTION_OPERATORS;
  switch (type) {
    case 'number':
      return NUMBER_OPERATORS;
    case 'date':
    case 'dateTime':
      return DATE_OPERATORS;
    default:
      return TEXT_OPERATORS;
  }
}
