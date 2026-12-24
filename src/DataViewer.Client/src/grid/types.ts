export type ColumnType = 'text' | 'number' | 'date' | 'dateTime' | 'boolean';

/** セルの値から開く先。「{列名}」は行の値に置き換える。 */
export interface CellLink {
  url: string;
  newTab: boolean;
}

export interface GridColumn {
  name: string;
  label: string;
  type: ColumnType;
  /** 表示の書式。null なら型ごとの既定。 */
  format: string | null;
  width: number;
  pinned: boolean;
  sortable: boolean;
  link?: CellLink | null;
}

export interface SortKey {
  column: string;
  direction: 'asc' | 'desc';
}
