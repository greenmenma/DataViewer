import type { GanttColor, GanttColorRule } from './types';

const NUMBER = /^\s*[-+]?(\d+\.?\d*|\.\d+)\s*$/;

/**
 * 値が等しいか。数の列は「100」と「100.00」も同じとみなす（DB によって小数の書き方が違うため）。
 * 値がない決まり（null）は、検索条件の「空」と同じく空文字にも合う（Oracle では空文字が NULL になるため、DB でそろえる）。
 */
function isSame(value: string | null, expected: string | null, isNumber: boolean): boolean {
  if (expected === null) return value === null || value === '';
  if (value === null) return false;
  if (value === expected) return true;
  return isNumber && NUMBER.test(value) && NUMBER.test(expected) && Number(value) === Number(expected);
}

/**
 * 色の決まりを上から調べ、最初に合った色を返す。合わなければ既定の色。
 * @param isNumber 数の列か。文字の列のコード（「007」と「7」）は、書いたとおりに比べる
 */
export function colorOf(
  base: GanttColor,
  rules: GanttColorRule[],
  valueOf: (column: string) => string | null,
  isNumber: (column: string) => boolean = () => false,
): GanttColor {
  return rules.find((x) => isSame(valueOf(x.column), x.value, isNumber(x.column)))?.color ?? base;
}
