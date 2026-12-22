import { cellError, normalizeInput } from './validation';

const rule = (patch = {}) => ({ required: false, maxLength: null, min: null, max: null, ...patch });

it('型に合わない値は、サーバーと同じ文言で示す', () => {
  expect(cellError('1.5', 'number')).toBeUndefined();
  expect(cellError('-12345678901234567890123456789012345678.1', 'number')).toBeUndefined();
  expect(cellError('1e3', 'number')).toBe('数値を入力してください。');
  expect(cellError('2026-02-30', 'date')).toBe('日付を入力してください。');
  expect(cellError('2026-02-28', 'date')).toBeUndefined();
  expect(cellError('2026-02-28T09:30', 'dateTime')).toBeUndefined();
  expect(cellError('2026-02-28T09:30:15.1234567', 'dateTime')).toBeUndefined();
  expect(cellError('2026-02-28 09:30', 'dateTime')).toBe('日時を入力してください。');
  expect(cellError('yes', 'boolean')).toBe('「はい」か「いいえ」を選んでください。');
});

it('必須と文字数と範囲を確かめる', () => {
  expect(cellError(null, 'text', rule({ required: true }))).toBe('入力してください。');
  expect(cellError(null, 'text', rule())).toBeUndefined();
  expect(cellError('𠮷野家', 'text', rule({ maxLength: 3 }))).toBeUndefined();
  expect(cellError('東京都港区', 'text', rule({ maxLength: 4 }))).toBe('4 文字以内で入力してください。');
  expect(cellError('-0.5', 'number', rule({ min: '0' }))).toBe('0 以上で入力してください。');
  expect(cellError('100.00', 'number', rule({ max: '100' }))).toBeUndefined();
  expect(cellError('99999999999999999999', 'number', rule({ max: '100' }))).toBe('100 以下で入力してください。');
  expect(cellError('2026-01-01', 'date', rule({ min: '2026-04-01' }))).toBe('2026-04-01 以上で入力してください。');
  expect(cellError('2026-01-01T10:00', 'dateTime', rule({ max: '2026-01-01T09:59:59' }))).toBe('2026-01-01T09:59:59 以下で入力してください。');
});

it('数値は全角とけた区切りを直して受け取る', () => {
  expect(normalizeInput('１，２３４．５', 'number')).toBe('1234.5');
  expect(normalizeInput(' ', 'text')).toBe(' ');
  expect(normalizeInput('', 'text')).toBeNull();
});
