import type { ColumnType } from '../../grid/types';
import type { OptionItem } from '../../ui/filter/types';
import type { GanttInfo } from '../search/types';
import type { Orientation } from './layout';

/** 印刷する列。DB から取る選択肢も中身がある。 */
export interface PrintColumn {
  name: string;
  label: string;
  type: ColumnType;
  format: string | null;
  width: number;
  pinned: boolean;
  options: OptionItem[] | null;
}

/** サーバーが預かった印刷の内容。 */
export interface PrintJob {
  screenName: string;
  systemName: string;
  /** 表示しない設定なら null。 */
  confidentialText: string | null;
  condition: string;
  printedAt: string;
  printedBy: string;
  columns: PrintColumn[];
  /** ガントだけが使う列。rows では columns の後ろに続く。 */
  ganttColumns: PrintColumn[];
  rows: (string | null)[][];
  paper: 'a4' | 'a3';
  orientation: Orientation;
  fitToPaper: boolean;
  gantt: GanttInfo | null;
}
