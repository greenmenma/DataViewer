// ガントの設定の型。サーバーの GanttConfig と名前と既定値を合わせる
export type GanttUnit = 'day' | 'week' | 'month';
export type GanttColor = 'green' | 'blue' | 'orange' | 'red' | 'gray' | 'purple';
export type GanttShape = 'diamond' | 'circle' | 'triangle';

/** 列の値が等しいときに使う色。上から順に調べる。value が null なら値がない行に合う。 */
export interface GanttColorRule {
  column: string;
  value: string | null;
  color: GanttColor;
}

/** 開始の列から終了の列までの線。終了の日を含む。 */
export interface GanttBar {
  start: string;
  end: string;
  label: string | null;
  color: GanttColor;
  colorRules: GanttColorRule[];
}

/** 日付の列の日に置く印。 */
export interface GanttMilestone {
  date: string;
  shape: GanttShape;
  color: GanttColor;
  colorRules: GanttColorRule[];
}
