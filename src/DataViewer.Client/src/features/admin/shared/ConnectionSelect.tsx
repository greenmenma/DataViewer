import type { Connection } from '../connections/ConnectionsPage';
import { useAdminQuery, type Item } from './api';

interface ConnectionSelectProps {
  value: string;
  onChange: (connectionId: string) => void;
  id?: string;
  'aria-label'?: string;
  /** 選んでいないときの文字。 */
  emptyLabel?: string;
}

/** Field の中で使う、接続の選択欄。 */
export function ConnectionSelect({ value, onChange, emptyLabel = '選んでください', ...rest }: ConnectionSelectProps) {
  const { data = [] } = useAdminQuery<Item<Connection>[]>('connections');
  return (
    <select className="input" value={value} onChange={(e) => onChange(e.target.value)} {...rest}>
      <option value="">{emptyLabel}</option>
      {data.map((x) => (
        <option key={x.id} value={x.id}>
          {x.value.name}
        </option>
      ))}
    </select>
  );
}
