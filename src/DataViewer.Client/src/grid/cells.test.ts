import { formatCell } from './cells';
import type { ColumnType, GridColumn } from './types';

const column = (type: ColumnType, format: string | null): GridColumn => ({
  name: 'A', label: 'A', type, format, width: 100, pinned: false, sortable: true,
});

it.each([
  ['12345678901234567890123456789012345678', '#,##0', '12,345,678,901,234,567,890,123,456,789,012,345,678'],
  ['1234567.891', '#,##0.00', '1,234,567.89'],
  ['0.005', '0.00', '0.01'],
  ['-0.005', '0.00', '-0.01'],
  ['-0.001', '0.00', '0.00'],
  ['999.995', '#,##0.00', '1,000.00'],
  ['5', '0.000', '5.000'],
  ['.5', '0', '1'],
  ['0.1234', '0.0%', '12.3%'],
  ['1.5E-7', '0.00000000', '0.00000015'],
  ['1.2e+3', '#,##0', '1,200'],
  ['1234.50', null, '1234.50'],
  ['NaN', '#,##0', 'NaN'],
])('数値 %s を %s で %s と表示する', (value, format, expected) => {
  expect(formatCell(value, column('number', format))).toBe(expected);
});

it.each([
  ['date', '2026-12-01', null, '2026/12/01'],
  ['date', '2026-12-01T00:00:00', 'M/d', '12/1'],
  ['datetime', '2026-12-01T09:05:07.123', null, '2026/12/01 09:05'],
  ['datetime', '2026-12-01T09:05:07', 'yyyy年M月d日 HH:mm:ss', '2026年12月1日 09:05:07'],
  ['datetime', '不明', null, '不明'],
  ['boolean', 'true', null, 'はい'],
  ['boolean', 'false', null, 'いいえ'],
  ['text', '  そのまま ', null, '  そのまま '],
] as const)('%s の %s を表示する', (type, value, format, expected) => {
  expect(formatCell(value, column(type, format))).toBe(expected);
});

it('値がなければ何も出さない', () => {
  expect(formatCell(null, column('number', '#,##0'))).toBe('');
});
