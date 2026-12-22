import { moveCell, type CellPosition } from './keyboard';

const size = { rowCount: 100, columnCount: 5, pageRows: 10 };
const key = (name: string, options: { shiftKey?: boolean; ctrlKey?: boolean; metaKey?: boolean } = {}) => ({
  key: name, shiftKey: false, ctrlKey: false, metaKey: false, ...options,
});
const at = (row: number, column: number): CellPosition => ({ row, column });

it.each([
  ['ArrowDown', {}, at(3, 2), at(4, 2)],
  ['ArrowUp', {}, at(0, 2), at(-1, 2)],
  ['ArrowUp', {}, at(-1, 2), at(-1, 2)],
  ['ArrowDown', {}, at(99, 2), at(99, 2)],
  ['ArrowLeft', {}, at(3, 0), at(3, 0)],
  ['ArrowRight', {}, at(3, 4), at(3, 4)],
  ['Enter', {}, at(3, 2), at(4, 2)],
  ['Tab', {}, at(3, 2), at(3, 3)],
  ['Tab', {}, at(3, 4), at(4, 0)],
  ['Tab', { shiftKey: true }, at(3, 0), at(2, 4)],
  ['Tab', {}, at(99, 4), null],
  ['Tab', { shiftKey: true }, at(-1, 0), null],
  ['Home', {}, at(3, 2), at(3, 0)],
  ['End', {}, at(3, 2), at(3, 4)],
  ['Home', { ctrlKey: true }, at(3, 2), at(0, 0)],
  ['End', { metaKey: true }, at(3, 2), at(99, 4)],
  ['PageDown', {}, at(3, 2), at(13, 2)],
  ['PageDown', {}, at(95, 2), at(99, 2)],
  ['PageUp', {}, at(3, 2), at(0, 2)],
])('%s %o で %o から %o へ動く', (name, options, from, to) => {
  expect(moveCell(from, key(name, options), size)).toEqual(to);
});

it('移動に使わないキーは扱わない', () => {
  expect(moveCell(at(3, 2), key('a'), size)).toBeUndefined();
  expect(moveCell(at(3, 2), key('ArrowDown', { ctrlKey: true }), size)).toBeUndefined();
});

it('行がなければ見出しに留まる', () => {
  expect(moveCell(at(-1, 2), key('ArrowDown'), { ...size, rowCount: 0 })).toEqual(at(-1, 2));
  expect(moveCell(at(-1, 4), key('Tab'), { ...size, rowCount: 0 })).toBeNull();
});
