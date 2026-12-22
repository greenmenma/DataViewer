import { operatorsFor } from './operators';
import { checkFilter, normalizeValue, prepareFilter, splitFilter } from './prepare';
import type { FilterColumn, FilterCondition, FilterGroup } from './types';

const COLUMNS: FilterColumn[] = [
  { name: 'NAME', label: '名前' },
  { name: 'PRICE', label: '金額', type: 'number' },
  { name: 'DAY', label: '受注日', type: 'date' },
];
const condition = (column: string, operator: string, ...values: string[]): FilterCondition => ({
  kind: 'condition', column, operator, values,
});
const all = (...items: FilterGroup['items']): FilterGroup => ({ kind: 'group', op: 'and', items });

it('型と選択肢に合う比較だけを出す', () => {
  const keys = (column: FilterColumn) => operatorsFor(column).map((x) => x.key);
  expect(keys(COLUMNS[0]!)).toContain('contains');
  expect(keys(COLUMNS[1]!)).toEqual(['eq', 'ne', 'gte', 'lte', 'gt', 'lt', 'between', 'in', 'isNull', 'isNotNull']);
  expect(keys(COLUMNS[2]!)).toEqual(expect.arrayContaining(['today', 'thisWeek', 'thisMonth', 'lastDays', 'nextDays']));
  expect(keys({ name: 'F', label: 'F', type: 'boolean' })).toEqual(['eq', 'isNull', 'isNotNull']);
  expect(keys({ name: 'O', label: 'O', options: [{ value: '1', label: '東京' }] })).toEqual(['eq', 'ne', 'in', 'isNull', 'isNotNull']);
});

it.each([
  ['number', '１，２３４．５', '1234.5'],
  ['number', '−.5', '-0.5'],
  ['number', '+5.', '5'],
  ['date', '2026/1/5', '2026-01-05'],
  ['date', '２０２６年１２月１日', '2026-12-01'],
  ['date', '2026/12/01 0:00:00', '2026-12-01'],
  ['dateTime', '2026/12/1 9:05', '2026-12-01T09:05'],
  ['text', '  そのまま ', '  そのまま '],
  ['number', '不明', '不明'],
] as const)('%s の %s を %s に直す', (type, text, expected) => {
  expect(normalizeValue(type, text)).toBe(expected);
});

it('値を入れていない条件と空のまとまりを除く', () => {
  const filter = all(condition('NAME', 'eq'), condition('NAME', 'isNull'), all(condition('PRICE', 'gte', '')), condition('PRICE', 'in', '１', '2'));
  expect(prepareFilter(filter, COLUMNS)).toEqual(all(condition('NAME', 'isNull'), condition('PRICE', 'in', '1', '2')));
});

it.each([
  [condition('PRICE', 'between', '1', ''), '「金額」の範囲は、両方の値を入力してください。'],
  [condition('PRICE', 'eq', 'abc'), '「金額」には数値を入力してください。'],
  [condition('DAY', 'eq', '12月'), '「受注日」には正しい日付を入力してください。'],
  [condition('DAY', 'lastDays', '0'), '「受注日」の日数は 1〜3650 で入力してください。'],
  [condition('DAY', 'lastDays', '7'), null],
])('%o の誤りを示す', (item, expected) => {
  expect(checkFilter(all(all(item)), COLUMNS)).toBe(expected);
});

it('今は使えない条件を分ける', () => {
  const [gone, wrong] = [condition('GONE', 'eq', '1'), condition('PRICE', 'contains', '1')];
  const result = splitFilter(all(condition('NAME', 'eq', 'a'), gone, all(wrong)), COLUMNS);
  expect(result).toEqual({ filter: all(condition('NAME', 'eq', 'a')), missing: [gone, wrong] });
});
