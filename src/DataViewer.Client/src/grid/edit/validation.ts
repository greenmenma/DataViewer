import type { ColumnType } from '../types';

/** 列ごとの入力の検査。サーバーの ColumnValidation と同じ。 */
export interface ColumnValidation {
  required: boolean;
  maxLength: number | null;
  /** 数値は「.」区切り、日付は「2026-01-31」の形。 */
  min: string | null;
  max: string | null;
}

// サーバーの EditValue と同じ規則と文言にする（DataViewer.Core/Editing/EditValue.cs）
const NUMBER = /^-?[0-9]{1,38}(\.[0-9]{1,38})?$/;
const DATE = /^(\d{4})-(\d\d)-(\d\d)$/;
const DATE_TIME = /^(\d{4})-(\d\d)-(\d\d)T(\d\d):(\d\d)(?::(\d\d)(?:\.(\d{1,7}))?)?$/;

/** 入力した文字を、送る値にする。空なら NULL。 */
export function normalizeInput(text: string, type: ColumnType): string | null {
  const value = type === 'number' ? text.normalize('NFKC').replace(/[,\s]/g, '') : text;
  return value === '' ? null : value;
}

/** 値の問題。問題がなければ undefined。 */
export function cellError(value: string | null, type: ColumnType, rule?: ColumnValidation | null): string | undefined {
  if (value === null) {
    return rule?.required ? '入力してください。' : undefined;
  }
  const format = formatError(value, type);
  if (format || !rule) return format;
  if (type === 'text' && rule.maxLength !== null && [...value].length > rule.maxLength) {
    return `${rule.maxLength} 文字以内で入力してください。`;
  }
  if (type === 'number' || type === 'date' || type === 'dateTime') {
    if (rule.min !== null && !formatError(rule.min, type) && compare(type, value, rule.min) < 0) {
      return `${rule.min} 以上で入力してください。`;
    }
    if (rule.max !== null && !formatError(rule.max, type) && compare(type, value, rule.max) > 0) {
      return `${rule.max} 以下で入力してください。`;
    }
  }
  return undefined;
}

function formatError(value: string, type: ColumnType): string | undefined {
  switch (type) {
    case 'number':
      return NUMBER.test(value) ? undefined : '数値を入力してください。';
    case 'date':
      return isDate(DATE.exec(value)) ? undefined : '日付を入力してください。';
    case 'dateTime': {
      const match = DATE_TIME.exec(value);
      const isTime = match && Number(match[4]) < 24 && Number(match[5]) < 60 && Number(match[6] ?? 0) < 60;
      return isDate(match) && isTime ? undefined : '日時を入力してください。';
    }
    case 'boolean':
      return value === 'true' || value === 'false' ? undefined : '「はい」か「いいえ」を選んでください。';
    case 'text':
      return undefined;
  }
}

function isDate(match: RegExpExecArray | null): boolean {
  if (!match) return false;
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(Date.UTC(year, month - 1, day));
  return year >= 1 && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
}

function compare(type: ColumnType, left: string, right: string): number {
  if (type === 'number') return compareNumber(left, right);
  if (type === 'date') return left < right ? -1 : left > right ? 1 : 0;
  const a = timeOf(left);
  const b = timeOf(right);
  return a < b ? -1 : a > b ? 1 : 0;
}

/** 日時を、桁をそろえた文字にして比べられるようにする。 */
function timeOf(value: string): string {
  const [, y, mo, d, h, mi, s = '00', f = ''] = DATE_TIME.exec(value)!;
  return `${y}${mo}${d}${h}${mi}${s}${f.padEnd(7, '0')}`;
}

function compareNumber(left: string, right: string): number {
  const a = parts(left);
  const b = parts(right);
  if (a.negative !== b.negative) return a.negative ? -1 : 1;
  let order = a.integer.length !== b.integer.length ? a.integer.length - b.integer.length : a.integer.localeCompare(b.integer);
  if (order === 0) {
    const width = Math.max(a.fraction.length, b.fraction.length);
    order = a.fraction.padEnd(width, '0').localeCompare(b.fraction.padEnd(width, '0'));
  }
  return Math.sign(a.negative ? -order : order);
}

function parts(text: string) {
  const [integerPart = '', fractionPart = ''] = text.replace(/^-/, '').split('.');
  const integer = integerPart.replace(/^0+/, '');
  const fraction = fractionPart.replace(/0+$/, '');
  // 「-0」は 0 と同じ
  return { negative: text.startsWith('-') && (integer !== '' || fraction !== ''), integer, fraction };
}
