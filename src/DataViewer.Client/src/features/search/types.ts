import type { ColumnValidation } from '../../grid/edit/validation';
import type { ColumnType, SortKey } from '../../grid/types';
import type { FilterGroup, OptionItem } from '../../ui/filter/types';

export type Aggregate = 'sum' | 'avg' | 'min' | 'max' | 'count';

export interface SearchColumn {
  name: string;
  label: string;
  type: ColumnType;
  format: string | null;
  width: number;
  visible: boolean;
  pinned: boolean;
  filterable: boolean;
  sortable: boolean;
  aggregate: Aggregate | null;
  /** 'remote' なら別に取り寄せる。 */
  options: OptionItem[] | 'remote' | null;
}

export interface SearchScreen {
  id: string;
  name: string;
  columns: SearchColumn[];
  initialSort: SortKey[];
  paging: { mode: 'infinite' | 'page'; pageSize: number };
  showTotals: boolean;
  hasKey: boolean;
  rights: string[];
  /** 本人が編集・追加・削除のどれかをできるときだけある。 */
  edit: EditInfo | null;
}

/** 本人がこの画面でできる編集。保存のたびにサーバーでも確かめる。 */
export interface EditInfo {
  canEdit: boolean;
  canInsert: boolean;
  canDelete: boolean;
  /** 既存の行で編集できる列。 */
  editableColumns: string[];
  /** 追加する行に入力できる列。 */
  insertColumns: string[];
  validation: Record<string, ColumnValidation>;
  mode: 'auto' | 'table' | 'sql';
}

export interface LayoutColumn {
  name: string;
  visible: boolean;
  width: number;
}

/** 一覧の表示設定。columns の並びが表示順。 */
export interface GridLayoutData {
  columns: LayoutColumn[];
  sort: SortKey[];
}

export interface SavedFilter {
  id: string;
  name: string;
  filter: FilterGroup;
}

export interface SavedLayout {
  id: string;
  name: string;
  layout: GridLayoutData;
}

export interface SavedLayouts {
  current: GridLayoutData | null;
  saved: SavedLayout[];
}

export const screenPath = (id: string) => `api/screens/${encodeURIComponent(id)}`;
