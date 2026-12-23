import { describeFilter } from './describe';
import type { FilterColumn, FilterGroup, FilterNode } from './types';

const columns: FilterColumn[] = [
  { name: 'DAY', label: '受注日', type: 'date' },
  { name: 'AT', label: '更新日時', type: 'dateTime' },
  { name: 'NAME', label: '顧客名' },
  { name: 'STATE', label: '状態', options: [{ value: '1', label: '未出荷' }, { value: '2', label: '出荷済み' }] },
  { name: 'AREA', label: '地域' },
  { name: 'PRICE', label: '金額', type: 'number' },
  { name: 'ON', label: '有効', type: 'boolean' },
];
const labels = { AREA: new Map([['13', '東京']]) };
const when = (column: string, operator: string, ...values: string[]): FilterNode => ({ kind: 'condition', column, operator, values });
const and = (...items: FilterNode[]): FilterGroup => ({ kind: 'group', op: 'and', items });
const or = (...items: FilterNode[]): FilterGroup => ({ kind: 'group', op: 'or', items });

it('条件を文にする', () => {
  const filter = and(when('DAY', 'gte', '2026-10-01'), or(when('NAME', 'contains', '田中'), when('STATE', 'eq', '1')));

  expect(describeFilter(filter, columns, labels)).toBe(
    '受注日 が 2026/10/01 以降、かつ（顧客名 が 田中 を含む、または 状態 が 未出荷 と等しい）',
  );
});

it('条件がなければ「条件なし」', () => {
  expect(describeFilter(and(), columns, labels)).toBe('条件なし');
  expect(describeFilter(and(or(), and()), columns, labels)).toBe('条件なし');
});

it('範囲と一覧と空と日数の条件を文にする', () => {
  expect(describeFilter(and(when('PRICE', 'between', '100', '200')), columns, labels)).toBe('金額 が 100〜200 の範囲');
  expect(describeFilter(and(when('AREA', 'in', '13', '99')), columns, labels)).toBe('地域 が 東京、99 のいずれか');
  expect(describeFilter(and(when('NAME', 'isNull')), columns, labels)).toBe('顧客名 が空');
  expect(describeFilter(and(when('DAY', 'today')), columns, labels)).toBe('受注日 が今日');
  expect(describeFilter(and(when('DAY', 'lastDays', '7')), columns, labels)).toBe('受注日 が直近 7 日（今日を含む）');
  expect(describeFilter(and(when('DAY', 'nextDays', '3')), columns, labels)).toBe('受注日 がこれから 3 日（今日を含む）');
  expect(describeFilter(and(when('AT', 'lt', '2026-12-01T10:30')), columns, labels)).toBe('更新日時 が 2026/12/01 10:30 より前');
  expect(describeFilter(and(when('ON', 'eq', 'true')), columns, labels)).toBe('有効 が はい');
});

it('長い一覧は 10 件までにして残りの件数を書き、文全体もサーバーの上限（2,000 文字）に収める', () => {
  const numbers = Array.from({ length: 300 }, (_, i) => `N${String(i + 1).padStart(6, '0')}`);
  const listed = describeFilter(and(when('NAME', 'in', ...numbers)), columns, labels);
  expect(listed).toBe(`顧客名 が ${numbers.slice(0, 10).join('、')}…ほか 290 件 のいずれか`);

  const long = 'あ'.repeat(1_500);
  const text = describeFilter(and(when('NAME', 'contains', long), when('NAME', 'contains', long)), columns, labels);
  expect(text).toHaveLength(2_000);
  expect(text.endsWith('…')).toBe(true);
});
