import { useState } from 'react';
import { NavLink, useLocation } from 'react-router';
import { FILTER_THRESHOLD, ListFilter, matchesText } from '../../../ui/ListFilter';
import { useRevealCurrent } from './useRevealCurrent';

interface ItemListProps {
  label: string;
  /** 例："/admin/connections" */
  base: string;
  addLabel: string;
  items: { id: string; name: string; note?: string }[];
}

/** 設定画面の左側に置く、選ぶための一覧。 */
export function ItemList({ label, base, addLabel, items }: ItemListProps) {
  const [query, setQuery] = useState('');
  const list = useRevealCurrent<HTMLUListElement>(useLocation().pathname);
  const hasFilter = items.length > FILTER_THRESHOLD;
  const shown = hasFilter ? items.filter((x) => matchesText(query, x.name)) : items;
  return (
    <div className="item-list">
      <NavLink to={`${base}/new`} className="btn item-add">
        {addLabel}
      </NavLink>
      {hasFilter && <ListFilter label={`${label}を絞り込む`} placeholder="名前で探す" value={query} onChange={setQuery} />}
      <ul ref={list} aria-label={label}>
        {shown.length === 0 && items.length > 0 && <li className="list-none">見つかりません</li>}
        {shown.map(({ id, name, note }) => (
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
