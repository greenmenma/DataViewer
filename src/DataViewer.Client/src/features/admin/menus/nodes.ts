import type { ScreenItem } from '../screens/screenTypes';
import { flatten, MENUS, type MenuItem } from './hierarchy';

/** ツリーの先頭に置く「全体」。 */
export const OVERALL = 'all';

/** ツリーで選ぶもの。 */
export type TreeNode =
  | { kind: 'overall' }
  | { kind: 'menu'; item: MenuItem; screen?: ScreenItem }
  /** メニューに置いていない検索画面。 */
  | { kind: 'unplaced'; screen: ScreenItem };

/** 追加するものの種類。link は、すでにある検索画面を開くボタン。 */
export type NewKind = 'page' | 'screen' | 'url' | 'link';

export const NEW_KINDS: { kind: NewKind; label: string }[] = [
  { kind: 'page', label: 'フォルダー' },
  { kind: 'screen', label: '検索画面' },
  { kind: 'url', label: '外部の URL' },
  { kind: 'link', label: '既存の検索画面' },
];

export const unplacedId = (screenId: string) => `screen:${screenId}`;

export const nodePath = (id: string, section?: string) => `${MENUS}/${encodeURIComponent(id)}${section ? `/${section}` : ''}`;

export const newPath = (kind: NewKind, parentId: string | null) =>
  `${MENUS}/new?${new URLSearchParams({ kind, ...(parentId && { parent: parentId }) })}`;

/** 検索画面を最初に置いてあるボタン。権限と URL は、この場所のものを使う。サーバーの MenuTree.Places と同じ順で探す。 */
export const placeOf = (items: MenuItem[], screenId: string): MenuItem | undefined =>
  flatten(items).find((x) => x.value.linkType === 'screen' && x.value.target === screenId);

/** 親の URL。最上位なら空。 */
export const pathOfParent = (items: MenuItem[], parentId: string | null | undefined) =>
  items.find((x) => x.id === parentId)?.value.target ?? '';

export function findNode(items: MenuItem[], screens: ScreenItem[], id: string | undefined): TreeNode | undefined {
  if (id === OVERALL) {
    return { kind: 'overall' };
  }
  const item = items.find((x) => x.id === id);
  if (item) {
    const screen = item.value.linkType === 'screen' ? screens.find((x) => x.id === item.value.target) : undefined;
    return { kind: 'menu', item, screen };
  }
  const screen = screens.find((x) => unplacedId(x.id) === id);
  if (!screen) {
    return undefined;
  }
  const place = placeOf(items, screen.id);
  return place ? { kind: 'menu', item: place, screen } : { kind: 'unplaced', screen };
}

/** 追加するときの親。フォルダーを選んでいればその下、ほかなら同じ場所。 */
export const parentFor = (node: TreeNode | undefined): string | null =>
  node?.kind === 'menu' ? (node.item.value.linkType === 'page' ? node.item.id : node.item.value.parentId) : null;

/** 項目を消すと、定義も消える検索画面。ほかの場所からも開けるものは残る。 */
export function lostScreens(items: MenuItem[], screens: ScreenItem[], item: MenuItem): ScreenItem[] {
  const removed = new Set([item.id, ...flatten(items, item.id).map((x) => x.id)]);
  const isLinked = (screenId: string, isRemoved: boolean) =>
    items.some((x) => x.value.linkType === 'screen' && x.value.target === screenId && removed.has(x.id) === isRemoved);
  return screens.filter((x) => isLinked(x.id, true) && !isLinked(x.id, false));
}
