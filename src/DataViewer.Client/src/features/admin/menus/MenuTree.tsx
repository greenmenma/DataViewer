import { useState, type DragEvent } from 'react';
import { NavLink } from 'react-router';
import { dropOn, flatten, MENUS, moveTo, type Direction, type MenuItem, type MenuPosition } from './hierarchy';

const DIRECTIONS: { direction: Direction; label: string }[] = [
  { direction: 'up', label: '上へ' },
  { direction: 'down', label: '下へ' },
  { direction: 'in', label: '中へ' },
  { direction: 'out', label: '外へ' },
];

interface MenuTreeProps {
  items: MenuItem[];
  selected?: MenuItem;
  /** 入力の途中では、版番号がずれないように移動を止める。 */
  canMove: boolean;
  onMove: (item: MenuItem, position: MenuPosition) => void;
}

/** メニューの階層。ドラッグとボタンのどちらでも並べ替えられる。 */
export function MenuTree({ items, selected, canMove, onMove }: MenuTreeProps) {
  const [dragging, setDragging] = useState<MenuItem>();
  const [drop, setDrop] = useState<{ id: string; place: 'before' | 'after' | 'inside'; position: MenuPosition }>();

  const dragOver = (e: DragEvent, target: MenuItem) => {
    if (!dragging) {
      return;
    }
    // 上と下の 3 割は前後に、真ん中は中に入れる
    const { top, height } = e.currentTarget.getBoundingClientRect();
    const ratio = (e.clientY - top) / height;
    const canContain = target.value.linkType === 'page';
    const place = canContain && ratio > 0.3 && ratio < 0.7 ? 'inside' : ratio < 0.5 ? 'before' : 'after';
    const position = dropOn(items, dragging, target, place);
    if (position) {
      e.preventDefault();
    }
    setDrop(position && { id: target.id, place, position });
  };

  const finish = () => {
    setDragging(undefined);
    setDrop(undefined);
  };

  return (
    <div className="item-list">
      <NavLink to={`${MENUS}/new`} className="btn item-add">
        メニューを追加
      </NavLink>
      <ul aria-label="メニューの一覧">
        {flatten(items).map((item) => (
          <li
            key={item.id}
            className={drop?.id === item.id ? `drop-${drop.place}` : undefined}
            draggable={canMove}
            onDragStart={(e) => {
              e.dataTransfer.effectAllowed = 'move';
              setDragging(item);
            }}
            onDragOver={(e) => dragOver(e, item)}
            onDrop={(e) => {
              e.preventDefault();
              if (dragging && drop) {
                onMove(dragging, drop.position);
              }
              finish();
            }}
            onDragEnd={finish}
          >
            <NavLink
              to={`${MENUS}/${item.id}`}
              className="item"
              style={{ paddingLeft: 10 + item.depth * 16 }}
              // リンク自体ではなく、行をドラッグする
              draggable={false}
            >
              <span title={item.value.name}>{item.value.name}</span>
            </NavLink>
          </li>
        ))}
      </ul>
      {selected?.id && (
        <div className="item-moves" role="group" aria-label={`「${selected.value.name}」の位置`}>
          {DIRECTIONS.map(({ direction, label }) => {
            const position = moveTo(items, selected, direction);
            return (
              <button
                key={direction}
                type="button"
                className="btn"
                disabled={!canMove || !position}
                onClick={() => position && onMove(selected, position)}
              >
                {label}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
