import { NavLink } from 'react-router';

interface ItemListProps {
  label: string;
  /** 例："/admin/connections" */
  base: string;
  addLabel: string;
  items: { id: string; name: string; note?: string }[];
}

/** 設定画面の左側に置く、選ぶための一覧。 */
export function ItemList({ label, base, addLabel, items }: ItemListProps) {
  return (
    <div className="item-list">
      <NavLink to={`${base}/new`} className="btn item-add">
        {addLabel}
      </NavLink>
      <ul aria-label={label}>
        {items.map(({ id, name, note }) => (
          <li key={id}>
            <NavLink to={`${base}/${id}`} className="item">
              <span title={name}>{name}</span>
              {note && <small>{note}</small>}
            </NavLink>
          </li>
        ))}
      </ul>
    </div>
  );
}

/** 1 件も選んでいないとき。 */
export function EmptyItems({ title, body }: { title: string; body: string }) {
  return (
    <div className="settings-empty">
      <h2>{title}</h2>
      <p>{body}</p>
    </div>
  );
}
