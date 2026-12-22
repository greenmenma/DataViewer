import { dropOn, type MenuItem } from './hierarchy';

const menu = (id: string, parentId: string | null, sortOrder: number) =>
  ({ id, version: 1, value: { parentId, sortOrder, linkType: 'page' } }) as MenuItem;

const a = menu('a', null, 0);
const a1 = menu('a1', 'a', 0);
const b = menu('b', null, 1);
const c = menu('c', null, 2);
const items = [a, a1, b, c];

it('ドラッグで落とした先を、自分を除いた位置で返す', () => {
  expect(dropOn(items, a, c, 'before')).toEqual({ parentId: null, index: 1 });
  expect(dropOn(items, a, c, 'after')).toEqual({ parentId: null, index: 2 });
  expect(dropOn(items, c, a, 'before')).toEqual({ parentId: null, index: 0 });
  expect(dropOn(items, b, a, 'inside')).toEqual({ parentId: 'a', index: 1 });
  expect(dropOn(items, b, a1, 'before')).toEqual({ parentId: 'a', index: 0 });
});

it('自分自身や自分の下には落とせない', () => {
  expect(dropOn(items, a, a, 'after')).toBeUndefined();
  expect(dropOn(items, a, a1, 'before')).toBeUndefined();
});
