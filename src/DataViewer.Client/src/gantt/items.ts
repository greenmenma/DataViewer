import type { GanttInfo } from '../features/search/types';
import { dayOf, textOfDay, type Day } from './dates';
import type { DragPart } from './useGanttDrag';

/** 行の中の線とマイルストーンの番号。線が先、マイルストーンが後。 */
export const itemCountOf = (gantt: GanttInfo) => gantt.bars.length + gantt.milestones.length;

/** 描く位置のもとになる日。開始か終了がなければ描かない（null）。マイルストーンは start と end が同じ。 */
export interface ItemDays {
  isBar: boolean;
  start: Day;
  end: Day;
}

export function daysOf(gantt: GanttInfo, item: number, valueOf: (name: string) => string | null): ItemDays | null {
  const bar = gantt.bars[item];
  if (bar) {
    const start = dayOf(valueOf(bar.start));
    const end = dayOf(valueOf(bar.end));
    return start === null || end === null ? null : { isBar: true, start, end };
  }
  const milestone = gantt.milestones[item - gantt.bars.length];
  const day = milestone ? dayOf(valueOf(milestone.date)) : null;
  return day === null ? null : { isBar: false, start: day, end: day };
}

/** その部分を動かすと書く列。 */
export function columnsOf(gantt: GanttInfo, item: number, part: DragPart): string[] {
  const bar = gantt.bars[item];
  if (!bar) return [gantt.milestones[item - gantt.bars.length]!.date];
  return part === 'start' ? [bar.start] : part === 'end' ? [bar.end] : [bar.start, bar.end];
}

/** 「12月7日」。今日と年が違えば年も付ける。 */
export function textOfMonthDay(day: Day, today: Day): string {
  const [y, m, d] = textOfDay(day).split('-').map(Number) as [number, number, number];
  const prefix = textOfDay(today).slice(0, 4) === String(y) ? '' : `${y}年`;
  return `${prefix}${m}月${d}日`;
}

export const stateText = (isChanged: boolean, isDeleted: boolean) => (isDeleted ? '（削除する）' : isChanged ? '（変更あり）' : '');

/** 読み上げの名前。例：「工程 組立 12月7日から12月9日」「納期 12月11日」。 */
export function nameOf(
  gantt: GanttInfo,
  item: number,
  days: ItemDays,
  valueOf: (name: string) => string | null,
  labelOf: (name: string) => string,
  today: Day,
  state: string,
): string {
  const text = (day: Day) => textOfMonthDay(day, today);
  const bar = gantt.bars[item];
  if (!bar) return `${labelOf(gantt.milestones[item - gantt.bars.length]!.date)} ${text(days.start)}${state}`;
  const head = bar.label ? `${labelOf(bar.label)} ${valueOf(bar.label) ?? ''}` : `線 ${item + 1}`;
  const reversed = days.end < days.start ? '（終了が開始より前）' : '';
  return `${head} ${text(days.start)}から${text(days.end)}${reversed}${state}`;
}
