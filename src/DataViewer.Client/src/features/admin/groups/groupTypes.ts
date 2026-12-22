import type { FilterGroup } from '../../../ui/filter/types';

export type GroupRule =
  | { kind: 'sqlPerUser' | 'sqlList'; connectionId: string; sql: string }
  | { kind: 'attribute'; condition: FilterGroup }
  | { kind: 'users'; userIds: string[] }
  | { kind: 'groups'; groupIds: string[] };

export interface GroupConfig {
  name: string;
  description: string;
  rules: GroupRule[];
}
