import { useState, type DragEvent, type ReactNode } from 'react';
import { Link } from 'react-router';
import { MenuIcon } from '../../menu/icons';
import type { ScreenItem } from '../screens/screenTypes';
import { useRemove } from '../shared/useRemove';
import { dropOn, flatten, moveTo, type Direction, type MenuItem, type MenuPosition } from './hierarchy';
import { lostScreens, NEW_KINDS, newPath, nodePath, OVERALL, parentFor, placeOf, unplacedId, type TreeNode } from './nodes';

const DIRECTIONS: { direction: Direction; label: string }[] = [
  { direction: 'up', label: '上へ' },
  { direction: 'down', label: '下へ' },
  { direction: 'in', label: '中へ' },
  { direction: 'out', label: '外へ' },
];

const KINDS = {
  page: { icon: 'folder', name: 'フォルダー' },
  screen: { icon: 'table', name: '検索画面' },
  url: { icon: 'link', name: '外部の URL' },
} as const;

interface MenuTreeProps {
  items: MenuItem[];
  screens: ScreenItem[];
  selected?: TreeNode;
  /** 権限を個別に設定してある対象。「Menu:…」「Screen:…」の形。 */
  configured: string[];
  /** 入力の途中では、版番号がずれないように、移動と削除を止める。 */
  canChange: boolean;
  onMove: (item: MenuItem, position: MenuPosition) => void;
  /** 消した後に移る。 */
  onRemoved: (parentId: string | null) => void;
}

/** メニューの階層。フォルダー、検索画面、外部の URL を並べ、追加、削除、並べ替えをする。 */
export function MenuTree({ items, screens, selected, configured, canChange, onMove, onRemoved }: MenuTreeProps) {
  const [dragging, setDragging] = useState<MenuItem>();
  const [drop, setDrop] = useState<{ id: string; place: 'before' | 'after' | 'inside'; position: MenuPosition }>();
  const remove = useRemove();
  const unplaced = screens.filter((x) => !placeOf(items, x.id));
  const parentId = parentFor(selected);
  const parentName = items.find((x) => x.id === parentId)?.value.name;
  const item = selected?.kind === 'menu' ? selected.item : undefined;
  const hasPermission = (x: MenuItem) =>
    configured.includes(`Menu:${x.id}`) || (x.value.linkType === 'screen' && configured.includes(`Screen:${x.value.target}`));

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

  const removeSelected = () => {
    if (item) {
      const count = flatten(items, item.id).length;
      const lost = lostScreens(items, screens, item);
      void remove({
        path: `api/admin/menus/${item.id}?version=${item.version}`,
        name: item.value.name,
        note: (
          <>
            {count > 0 && <p>下にある {count} 個も一緒に消えます。</p>}
            {lost.length > 0 && <p>検索画面の定義も消えます：{lost.map((x) => x.value.name).join('、')}</p>}
            <p>それぞれの権限の設定も消えます。消した設定は「履歴と記録」から戻せます。</p>
          </>
        ),
        onRemoved: () => onRemoved(item.value.parentId),
      });
    } else if (selected?.kind === 'unplaced') {
      const { id, version, value } = selected.screen;
      void remove({
        path: `api/admin/screens/${id}?version=${version}`,
        name: value.name,
        note: <p>この検索画面の権限の設定も一緒に消えます。消した設定は「履歴と記録」から戻せます。</p>,
        onRemoved: () => onRemoved(null),
      });
    }
  };

  return (
    <div className="item-list menu-tree">
      <div className="tree-tools" role="group" aria-label={parentName ? `「${parentName}」の下に追加` : '最上位に追加'}>
        <span className="tree-tools-label">{parentName ? `「${parentName}」の下に追加` : '最上位に追加'}</span>
        {NEW_KINDS.map(({ kind, label }) => (
          <Link key={kind} to={newPath(kind, parentId)} className="btn">
            ＋ {label}
          </Link>
        ))}
      </div>
      <ul aria-label="メニューの一覧">
        <li>
          <Node to={nodePath(OVERALL)} isSelected={selected?.kind === 'overall'} icon="globe" kind="" name="全体" note="利用許可と権限" />
        </li>
        {flatten(items).map((x) => (
          <li
            key={x.id}
            className={drop?.id === x.id ? `drop-${drop.place}` : undefined}
            draggable={canChange}
            onDragStart={(e) => {
              e.dataTransfer.effectAllowed = 'move';
              setDragging(x);
            }}
            onDragOver={(e) => dragOver(e, x)}
            onDrop={(e) => {
              e.preventDefault();
              if (dragging && drop) {
                onMove(dragging, drop.position);
              }
              finish();
            }}
            onDragEnd={finish}
          >
            <Node
              to={nodePath(x.id)}
              isSelected={item?.id === x.id}
              icon={KINDS[x.value.linkType].icon}
              kind={KINDS[x.value.linkType].name}
              name={x.value.name}
              depth={x.depth}
              note={hasPermission(x) ? '権限あり' : undefined}
            />
          </li>
        ))}
        {unplaced.length > 0 && (
          <li className="tree-group">
            <span id="unplaced-screens">メニューにない検索画面</span>
            <ul aria-labelledby="unplaced-screens">
              {unplaced.map((x) => (
                <li key={x.id}>
                  <Node
                    to={nodePath(unplacedId(x.id))}
                    isSelected={selected?.kind === 'unplaced' && selected.screen.id === x.id}
                    icon="table"
                    kind="検索画面"
                    name={x.value.name}
                    note={configured.includes(`Screen:${x.id}`) ? '権限あり' : undefined}
                  />
                </li>
              ))}
            </ul>
          </li>
        )}
      </ul>
      {selected && selected.kind !== 'overall' && (
        <div className="item-moves" role="group" aria-label={`「${(item ?? (selected as { screen: ScreenItem }).screen).value.name}」の操作`}>
          {item &&
            DIRECTIONS.map(({ direction, label }) => {
              const position = moveTo(items, item, direction);
              return (
                <button
                  key={direction}
                  type="button"
                  className="btn"
                  disabled={!canChange || !position}
                  onClick={() => position && onMove(item, position)}
                >
                  {label}
                </button>
              );
            })}
          <button
            type="button"
            className="btn tree-remove"
            disabled={!canChange}
            title={canChange ? undefined : '先に、変更を保存してください'}
            onClick={removeSelected}
          >
            削除
          </button>
        </div>
      )}
    </div>
  );
}

interface NodeProps {
  to: string;
  isSelected: boolean;
  icon: string;
  kind: string;
  name: ReactNode & string;
  depth?: number;
  note?: string;
}

function Node({ to, isSelected, icon, kind, name, depth = 0, note }: NodeProps) {
  return (
    <Link
      to={to}
      className="item item-marked"
      aria-current={isSelected ? 'page' : undefined}
      style={{ paddingLeft: 8 + depth * 16 }}
      // リンク自体ではなく、行をドラッグする
      draggable={false}
    >
      <MenuIcon id={`builtin:${icon}`} />
      <span title={kind ? `${name}（${kind}）` : name}>{name}</span>
      {note && <small>{note}</small>}
    </Link>
  );
}
