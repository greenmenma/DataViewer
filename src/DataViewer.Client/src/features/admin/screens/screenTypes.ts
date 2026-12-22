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
}

export type ScreenItem = Item<ScreenConfig>;

export interface PreviewColumn {
  name: string;
  dbType: string;
  type: ColumnType;
  isSupported: boolean;
  sortable: boolean;
  filterable: boolean;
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

export const newScreen = (): ScreenConfig => ({
  name: '',
  path: '/',
  connectionId: '',
  source: { mode: 'table', schema: null, table: null, withClause: '', sql: '', timeoutSeconds: 30, keyColumns: [] },
  columns: [],
  initialSort: [],
  paging: { mode: 'infinite', pageSize: 100 },
  showTotals: false,
  restrictions: [],
  schemaVersion: 1,
});
