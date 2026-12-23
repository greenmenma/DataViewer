import type { GanttUnit } from './types';

/** 1970-01-01 からの日数。PC の時差に影響されないよう、すべて UTC で数える。 */
export type Day = number;

const MS_PER_DAY = 86_400_000;

/** 1 日の幅（px）。 */
export const DAY_WIDTH: Record<GanttUnit, number> = { day: 28, week: 10, month: 4 };

/** 表示期間の前後に足す日数。 */
const MARGIN_DAYS = 7;

/** 表示期間は今日の前後この日数まで。「未定」の印の 9999-12-31 などで、描けない幅にならないようにする。 */
const LIMIT_DAYS = 3660;

const DATE_PATTERN = /^(\d{4})-(\d{2})-(\d{2})/;

/** 'YYYY-MM-DD…' の先頭 10 文字を日数にする。形が違うか、ない日なら null。 */
export function dayOf(text: string | null | undefined): Day | null {
  const match = text ? DATE_PATTERN.exec(text) : null;
  if (!match) return null;
  const [, y, m, d] = match.map(Number) as [number, number, number, number];
  const time = Date.UTC(y, m - 1, d);
  const date = new Date(time);
  // 2026-02-30 のように繰り上がった日は認めない
  if (date.getUTCFullYear() !== y || date.getUTCMonth() !== m - 1 || date.getUTCDate() !== d) return null;
  return time / MS_PER_DAY;
}

export function textOfDay(day: Day): string {
  return new Date(day * MS_PER_DAY).toISOString().slice(0, 10);
}

/** 日付の部分だけを動かし、後ろ（時刻・時差）はそのまま残す。 */
export function shiftDate(text: string, days: number): string {
  const day = dayOf(text);
  return day === null ? text : textOfDay(day + days) + text.slice(10);
}

/** 0 が日曜。1970-01-01 は木曜。 */
const weekdayOf = (day: Day) => (((day + 4) % 7) + 7) % 7;

export function isWeekend(day: Day): boolean {
  const weekday = weekdayOf(day);
  return weekday === 0 || weekday === 6;
}

/** 両端を含む。 */
export interface GanttRange {
  start: Day;
  end: Day;
}

/**
 * サーバーの最小・最大と、未保存の値を合わせ、前後 7 日を加える。どれもなければ今日の前 7 日から後 30 日。
 * 今日の前後 10 年（3,660 日）を超える部分は切る。その外の線は端で切って描く。
 */
export function rangeOf(server: { min: string; max: string } | null, extra: Day[], today: Day): GanttRange {
  const days = [dayOf(server?.min), dayOf(server?.max), ...extra].filter((x): x is Day => x !== null);
  if (days.length === 0) return { start: today - MARGIN_DAYS, end: today + 30 };
  const limit = (day: Day) => Math.min(Math.max(day, today - LIMIT_DAYS), today + LIMIT_DAYS);
  return { start: limit(Math.min(...days) - MARGIN_DAYS), end: limit(Math.max(...days) + MARGIN_DAYS) };
}

export interface Tick {
  day: Day;
  label: string;
}

const partsOf = (day: Day) => {
  const date = new Date(day * MS_PER_DAY);
  return { y: date.getUTCFullYear(), m: date.getUTCMonth(), d: date.getUTCDate() };
};

const firstOfMonth = (y: number, m: number): Day => Date.UTC(y, m, 1) / MS_PER_DAY;

/** lo から hi までにある、月の初め（lo を含む月は lo）を返す。 */
function monthStarts(lo: Day, hi: Day, label: (y: number, m: number) => string, onlyFirst = false): Tick[] {
  const ticks: Tick[] = [];
  let { y, m } = partsOf(lo);
  for (let day = lo; day <= hi; ) {
    if (!onlyFirst || partsOf(day).d === 1) ticks.push({ day, label: label(y, m) });
    m += 1;
    if (m === 12) [y, m] = [y + 1, 0];
    day = firstOfMonth(y, m);
  }
  return ticks;
}

/** 見出しの目盛り。上段（月・年）と下段（日・週の始まりの月曜・月）を、見えている範囲だけ返す。 */
export function ticksOf(range: GanttRange, unit: GanttUnit, from: Day, to: Day): { upper: Tick[]; lower: Tick[] } {
  const lo = Math.max(range.start, Math.floor(from));
  const hi = Math.min(range.end, Math.ceil(to));
  if (lo > hi) return { upper: [], lower: [] };

  if (unit === 'month') {
    const upper: Tick[] = [];
    for (let y = partsOf(lo).y; firstOfMonth(y, 0) <= hi; y++) {
      upper.push({ day: Math.max(lo, firstOfMonth(y, 0)), label: `${y}年` });
    }
    return { upper, lower: monthStarts(lo, hi, (_, m) => `${m + 1}月`, true) };
  }

  const upper = monthStarts(lo, hi, (y, m) => `${y}年${m + 1}月`);
  const lower: Tick[] = [];
  // 週の単位では月曜だけ
  const first = unit === 'week' ? lo + ((8 - weekdayOf(lo)) % 7) : lo;
  for (let day = first; day <= hi; day += unit === 'week' ? 7 : 1) {
    lower.push({ day, label: String(partsOf(day).d) });
  }
  return { upper, lower };
}
