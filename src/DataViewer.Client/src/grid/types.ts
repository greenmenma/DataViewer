export type ColumnType = 'text' | 'number' | 'date' | 'dateTime' | 'boolean';

export interface GridColumn {
  name: string;
  label: string;
  type: ColumnType;
  /** 表示の書式。null なら型ごとの既定。 */
  format: string | null;
  width: number;
  pinned: boolean;
  sortable: boolean;
}

export interface SortKey {
  column: string;
  direction: 'asc' | 'desc';
}
