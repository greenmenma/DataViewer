import type { CellValue } from './RowSource';
import type { GridColumn } from './types';

const DEFAULT_FORMATS = { date: 'yyyy/MM/dd', dateTime: 'yyyy/MM/dd HH:mm' };

/** 値を画面に出す文字にする。桁落ちを防ぐため、JavaScript の数値には変換しない。 */
export function formatCell(value: CellValue, { type, format }: GridColumn): string {
  if (value === null) return '';
  switch (type) {
    case 'number':
      return format ? formatNumber(value, format) : value;
    case 'date':
    case 'dateTime':
      return formatDate(value, format ?? DEFAULT_FORMATS[type]);
    case 'boolean':
      return value === 'true' ? 'はい' : value === 'false' ? 'いいえ' : value;
    case 'text':
      return value;
  }
}

function formatNumber(value: string, format: string): string {
  const match = /^([+-]?)(\d*)(?:\.(\d*))?(?:[eE]([+-]?\d+))?$/.exec(value);
  if (!match || !(match[2] || match[3])) return value;
  const [, sign, integer = '', fraction = '', exponent = '0'] = match;
  const isPercent = format.endsWith('%');
  const decimals = /\.(0+)/.exec(format)?.[1]?.length ?? 0;

  // 小数点を右へ動かして整数にし、1 桁余分に残して四捨五入する
  const shift = Number(exponent) + (isPercent ? 2 : 0) + decimals - fraction.length;
  let digits = BigInt((integer + fraction || '0') + '0'.repeat(Math.max(0, shift)));
  if (shift < 0) {
    const unit = 10n ** BigInt(-shift);
    digits = (digits * 2n + unit) / (unit * 2n);
  }

  const text = digits.toString().padStart(decimals + 1, '0');
  const whole = text.slice(0, text.length - decimals);
  const grouped = format.startsWith('#,') ? whole.replace(/\B(?=(\d{3})+$)/g, ',') : whole;
  const isNegative = sign === '-' && digits !== 0n;
  return `${isNegative ? '-' : ''}${grouped}${decimals ? `.${text.slice(-decimals)}` : ''}${isPercent ? '%' : ''}`;
}

function formatDate(value: string, format: string): string {
  const match = /^(\d{4})-(\d\d)-(\d\d)(?:[T ](\d\d):(\d\d)(?::(\d\d))?)?/.exec(value);
  if (!match) return value;
  const [, yyyy, MM, dd, HH = '00', mm = '00', ss = '00'] = match as unknown as string[];
  const parts: Record<string, string> = { yyyy: yyyy!, MM: MM!, M: String(Number(MM)), dd: dd!, d: String(Number(dd)), HH, mm, ss };
  return format.replace(/yyyy|MM?|dd?|HH|mm|ss/g, (x) => parts[x]!);
}
