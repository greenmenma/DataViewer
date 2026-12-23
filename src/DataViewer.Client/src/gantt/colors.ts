import type { GanttColor, GanttColorRule } from './types';

const NUMBER = /^\s*[-+]?(\d+\.?\d*|\.\d+)\s*$/;

/** 値が等しいか。数は「100」と「100.00」も同じとみなす（DB によって小数の書き方が違うため）。 */
function isSame(value: string | null, expected: string | null): boolean {
  if (value === null || expected === null) return value === expected;
  if (value === expected) return true;
  return NUMBER.test(value) && NUMBER.test(expected) && Number(value) === Number(expected);
}

/** 色の決まりを上から調べ、最初に合った色を返す。合わなければ既定の色。 */
export function colorOf(base: GanttColor, rules: GanttColorRule[], valueOf: (column: string) => string | null): GanttColor {
  return rules.find((x) => isSame(valueOf(x.column), x.value))?.color ?? base;
}
