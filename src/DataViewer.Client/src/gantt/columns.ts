import type { GanttBar, GanttMilestone } from './types';

/** ガントが値を読む列。一覧で見せていなくても取得する。 */
export function columnsOfGantt(gantt: { bars: GanttBar[]; milestones: GanttMilestone[] }): string[] {
  const names = new Set<string>();
  for (const x of gantt.bars) {
    for (const name of [x.start, x.end, x.label, ...x.colorRules.map((r) => r.column)]) if (name) names.add(name);
  }
  for (const x of gantt.milestones) {
    for (const name of [x.date, ...x.colorRules.map((r) => r.column)]) names.add(name);
  }
  return [...names];
}

/** 日付を読む列。未保存の値から表示期間を広げるのに使う。 */
export function dateColumnsOfGantt(gantt: { bars: GanttBar[]; milestones: GanttMilestone[] }): string[] {
  return [...new Set([...gantt.bars.flatMap((x) => [x.start, x.end]), ...gantt.milestones.map((x) => x.date)])];
}
