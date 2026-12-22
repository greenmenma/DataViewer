import type { MenuLook } from '../../menu/MenuButton';
import type { Item } from '../shared/api';

export const MENUS = '/admin/menus';

export interface MenuConfig extends MenuLook {
  parentId: string | null;
  sortOrder: number;
  target: string;
}

export type MenuItem = Item<MenuConfig>;

export interface MenuPosition {
  parentId: string | null;
  /** 移動するものを除いた、兄弟の中での位置。 */
  index: number;
}

export type Direction = 'up' | 'down' | 'in' | 'out';

export const childrenOf = (items: MenuItem[], parentId: string | null) =>
  items.filter((x) => x.value.parentId === parentId).toSorted((a, b) => a.value.sortOrder - b.value.sortOrder);

/** 表示する順に、深さを付けて並べる。 */
export function flatten(items: MenuItem[], parentId: string | null = null, depth = 0): (MenuItem & { depth: number })[] {
  return childrenOf(items, parentId).flatMap((x) => [{ ...x, depth }, ...flatten(items, x.id, depth + 1)]);
}

/** ボタンで動かした先。動かせなければ undefined。 */
export function moveTo(items: MenuItem[], item: MenuItem, direction: Direction): MenuPosition | undefined {
  const { parentId } = item.value;
  const siblings = childrenOf(items, parentId);
  const index = siblings.findIndex((x) => x.id === item.id);
  switch (direction) {
    case 'up':
      return index > 0 ? { parentId, index: index - 1 } : undefined;
    case 'down':
      return index < siblings.length - 1 ? { parentId, index: index + 1 } : undefined;
    case 'in': {
      const previous = siblings[index - 1];
      return previous?.value.linkType === 'page'
        ? { parentId: previous.id, index: childrenOf(items, previous.id).length }
        : undefined;
    }
    case 'out': {
      const parent = items.find((x) => x.id === parentId);
      if (!parent) {
        return undefined;
      }
      return {
        parentId: parent.value.parentId,
        index: childrenOf(items, parent.value.parentId).findIndex((x) => x.id === parent.id) + 1,
      };
    }
  }
}

/** ドラッグで落とした先。自分自身や自分の下なら undefined。 */
export function dropOn(
  items: MenuItem[],
  moved: MenuItem,
  target: MenuItem,
  place: 'before' | 'after' | 'inside',
): MenuPosition | undefined {
  if (moved.id === target.id || flatten(items, moved.id).some((x) => x.id === target.id)) {
    return undefined;
  }
  if (place === 'inside') {
    return { parentId: target.id, index: childrenOf(items, target.id).filter((x) => x.id !== moved.id).length };
  }
  const { parentId } = target.value;
  const siblings = childrenOf(items, parentId).filter((x) => x.id !== moved.id);
  return { parentId, index: siblings.findIndex((x) => x.id === target.id) + (place === 'after' ? 1 : 0) };
}
