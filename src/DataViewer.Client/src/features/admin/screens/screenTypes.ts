import type { GanttBar, GanttColor, GanttMilestone, GanttShape, GanttUnit } from '../../../gantt/types';

import type { Item } from '../shared/api';

export type ColumnType = 'text' | 'number' | 'date' | 'dateTime' | 'boolean';

export type Aggregate = 'sum' | 'avg' | 'min' | 'max' | 'count';

export interface OptionItem {
  value: string;
  label: string;
}

/** 固定の一覧か SQL のどちらか一方。 */
export interface ColumnOptions {
  items: OptionItem[];
  sql: string | null;
}

export interface ScreenColumn {
  name: string;
  label: string;
  type: ColumnType;
  /** 最後に確かめたときの、DB 上の型。 */
  dbType: string | null;
  format: string | null;
  width: number;
  visible: boolean;
  pinned: boolean;
  filterable: boolean;
  sortable: boolean;
  /** SQL の「{{filter}}」の位置で使う列名。 */
  filterExpression: string | null;
  options: ColumnOptions | null;
  aggregate: Aggregate | null;
  /** 一覧で編集できるか。編集を許可した画面だけで効く。 */
  editable: boolean;
  /** 編集した値の検査。サーバーでも同じ規則で確かめる。 */
  validation: ColumnValidation | null;
  /** 値の代わりに見せる文字。前の版で保存した定義にはない。 */
  display?: ColumnDisplay | null;
  link?: ColumnLink | null;
}

export type DisplaySource = 'sql' | 'directoryName' | 'directoryDepartment';

export interface ColumnDisplay {
  source: DisplaySource;
  /** SQL を実行する接続。null なら、画面と同じ接続。 */
  connectionId: string | null;
  sql: string | null;
}

export interface ColumnLink {
  /** 「{列名}」の部分は、行の値に置き換わる。 */
  url: string;
  newTab: boolean;
}

export interface ColumnValidation {
  required: boolean;
  maxLength: number | null;
  /** 数値は「.」区切り、日付は「2026-01-31」の形。 */
  min: string | null;
  max: string | null;
}

export interface TargetTable {
  schema: string | null;
  name: string;
}

/** サーバーが判定した更新方法。 */
export interface UpdatePlan {
  canEdit: boolean;
  table: TargetTable | null;
  columnMap: Record<string, string>;
  /** 自動で編集できないとした列（計算列、自動採番、長い文字、キー）。 */
  readOnlyColumns: string[];
  reasons: string[];
  /** DB が値を決める列（計算列、自動採番）。 */
  generatedColumns: string[];
}

export type UpdateMode = 'auto' | 'table' | 'sql';

export interface ScreenEdit {
  enabled: boolean;
  allowInsert: boolean;
  allowDelete: boolean;
  mode: UpdateMode;
  table: TargetTable | null;
  versionColumn: string | null;
  insertSql: string | null;
  updateSql: string | null;
  deleteSql: string | null;
  logValues: boolean;
  /** 最後に確かめて保存したときの判定。画面からは送らない（サーバーが捨てる）。 */
  plan: UpdatePlan | null;
}

export interface ScreenSource {
  mode: 'table' | 'sql';
  schema: string | null;
  table: string | null;
  withClause: string;
  sql: string;
  timeoutSeconds: number;
  keyColumns: string[];
}

export interface ScreenRestriction {
  groupId: string;
  hiddenColumns: string[];
  readOnlyColumns: string[];
  rowFilterSql: string | null;
}

export interface SortKey {
  column: string;
  direction: 'asc' | 'desc';
}

export interface ScreenConfig {
  name: string;
  path: string;
  connectionId: string;
  source: ScreenSource;
  columns: ScreenColumn[];
  initialSort: SortKey[];
  paging: { mode: 'infinite' | 'page'; pageSize: number };
  showTotals: boolean;
  restrictions: ScreenRestriction[];
  schemaVersion: number;
  edit: ScreenEdit;
  /** 段階 4 までに保存した定義にはない。 */
  gantt?: ScreenGantt | null;
  /** 開いたときに、条件なしで検索するか。前の版で保存した定義にはない。 */
  searchOnOpen?: boolean;
}

export type { GanttBar, GanttColor, GanttColorRule, GanttMilestone, GanttShape, GanttUnit } from '../../../gantt/types';

export interface ScreenGantt {
  enabled: boolean;
  unit: GanttUnit;
  bars: GanttBar[];
  milestones: GanttMilestone[];
}

/** サーバーの GanttConfig.Colors と同じ並び。 */
export const GANTT_COLORS: { value: GanttColor; label: string }[] = [
  { value: 'green', label: '緑' },
  { value: 'blue', label: '青' },
  { value: 'orange', label: '橙' },
  { value: 'red', label: '赤' },
  { value: 'gray', label: '灰' },
  { value: 'purple', label: '紫' },
];

export const GANTT_SHAPES: { value: GanttShape; label: string }[] = [
  { value: 'diamond', label: 'ひし形' },
  { value: 'circle', label: '丸' },
  { value: 'triangle', label: '三角' },
];

export const GANTT_MAX_ITEMS = 5;
export const GANTT_MAX_RULES = 10;

/** ガントの設定。段階 4 までに保存した定義では既定値で補う。 */
export const ganttOf = (config: { gantt?: ScreenGantt | null }): ScreenGantt =>
  config.gantt ?? { enabled: false, unit: 'day', bars: [], milestones: [] };

export const isDateType = (type: ColumnType) => type === 'date' || type === 'dateTime';

export type ScreenItem = Item<ScreenConfig>;

export interface PreviewColumn {
  name: string;
  dbType: string;
  type: ColumnType;
  isSupported: boolean;
  sortable: boolean;
  filterable: boolean;
  /** DB の列に付けたコメント。 */
  comment?: string | null;
}

/** 試し実行の結果。 */
export interface ScreenPreview {
  columns: PreviewColumn[];
  rows: (string | null)[][];
  suggestedKeyColumns: string[];
  warnings: string[];
  sql: string;
  elapsedMilliseconds: number;
}

export const TYPE_NAMES: Record<ColumnType, string> = {
  text: '文字',
  number: '数値',
  date: '日付',
  dateTime: '日時',
  boolean: 'はい・いいえ',
};

export const AGGREGATE_NAMES: Record<Aggregate, string> = {
  sum: '合計',
  avg: '平均',
  min: '最小',
  max: '最大',
  count: '件数',
};

/** その型の列で使える集計。サーバーの検査と同じ。 */
export function aggregatesFor(type: ColumnType): Aggregate[] {
  switch (type) {
    case 'number':
      return ['sum', 'avg', 'min', 'max', 'count'];
    case 'date':
    case 'dateTime':
      return ['min', 'max', 'count'];
    default:
      return ['count'];
  }
}

export const canFormat = (type: ColumnType) => type === 'number' || type === 'date' || type === 'dateTime';

/** SQL の中で条件を入れる位置を決めているか。 */
export const hasFilterMarker = ({ mode, sql }: ScreenSource) => mode === 'sql' && sql.includes('{{filter}}');

export const newEdit = (): ScreenEdit => ({
  enabled: false,
  allowInsert: false,
  allowDelete: false,
  mode: 'auto',
  table: null,
  versionColumn: null,
  insertSql: null,
  updateSql: null,
  deleteSql: null,
  logValues: false,
  plan: null,
});

/** 編集の設定。段階 3 までに保存した定義にはないことがある。 */
export const editOf = (config: ScreenConfig): ScreenEdit => config.edit ?? newEdit();

/** 新しい検索画面の既定。システムの設定で変えられる。 */
export interface ScreenDefaults {
  defaultPagingMode: ScreenConfig['paging']['mode'];
  defaultPageSize: number;
  defaultTimeoutSeconds: number;
}

export const SCREEN_DEFAULTS: ScreenDefaults = { defaultPagingMode: 'infinite', defaultPageSize: 100, defaultTimeoutSeconds: 30 };

export const newScreen = (defaults: ScreenDefaults = SCREEN_DEFAULTS): ScreenConfig => ({
  name: '',
  path: '/',
  connectionId: '',
  source: {
    mode: 'table',
    schema: null,
    table: null,
    withClause: '',
    sql: '',
    timeoutSeconds: defaults.defaultTimeoutSeconds,
    keyColumns: [],
  },
  columns: [],
  initialSort: [],
  paging: { mode: defaults.defaultPagingMode, pageSize: defaults.defaultPageSize },
  showTotals: false,
  restrictions: [],
  schemaVersion: 1,
  edit: newEdit(),
  gantt: ganttOf({}),
  searchOnOpen: false,
});
