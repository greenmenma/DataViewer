import type { ColumnType } from '../../grid/types';

export interface FilterGroup {
  kind: 'group';
  op: 'and' | 'or';
  items: FilterNode[];
}

export interface FilterCondition {
  kind: 'condition';
  column: string;
  operator: string;
  values: string[];
}

export type FilterNode = FilterGroup | FilterCondition;

export interface OptionItem {
  value: string;
  label: string;
}

/** 条件に使える項目。 */
export interface FilterColumn {
  name: string;
  label: string;
  /** 省くと文字。 */
  type?: ColumnType;
  /** 決まった値から選ぶ項目なら、その一覧。 */
  options?: OptionItem[];
}

export const emptyGroup = (): FilterGroup => ({ kind: 'group', op: 'and', items: [] });
