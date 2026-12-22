import { mergeLayout, moveColumn } from './mergeLayout';
import type { GridLayoutData, SearchColumn } from './types';

const column = (name: string, options: Partial<SearchColumn> = {}): SearchColumn => ({
  name, label: name, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...options,
});
const names = (layout: GridLayoutData) => layout.columns.map((x) => x.name);
const saved = (...list: string[]): GridLayoutData => ({ columns: list.map((name) => ({ name, visible: true, width: 80 })), sort: [] });
const screen = (...columns: SearchColumn[]) => ({ columns, initialSort: [{ column: 'A', direction: 'asc' as const }] });

it('増えた列は隣の列の後ろに入り、なくなった列は消える', () => {
  const merged = mergeLayout(screen(column('A'), column('NEW'), column('B'), column('C', { visible: false })), saved('B', 'GONE', 'A'));
  expect(names(merged)).toEqual(['B', 'C', 'A', 'NEW']);
  expect(merged.columns[0]!.width).toBe(80);
  expect(merged.columns[1]).toEqual({ name: 'C', visible: false, width: 100 });
});

it('保存したものがなければ、管理者が決めた初期状態にする', () => {
  const merged = mergeLayout(screen(column('A'), column('P', { pinned: true })), null);
  expect(names(merged)).toEqual(['P', 'A']);
  expect(merged.sort).toEqual([{ column: 'A', direction: 'asc' }]);
});

it('並べ替えられなくなった列は並び順から除き、見える列がなければ1つ出す', () => {
  const merged = mergeLayout(screen(column('A', { sortable: false })), {
    columns: [{ name: 'A', visible: false, width: 80 }],
    sort: [{ column: 'A', direction: 'desc' }, { column: 'GONE', direction: 'asc' }],
  });
  expect(merged.sort).toEqual([]);
  expect(merged.columns[0]!.visible).toBe(true);
});

it('列を動かしても、固定した列は左に残る', () => {
  const columns = [column('P', { pinned: true }), column('A'), column('B')];
  const move = (name: string, before: string | null) =>
    names(mergeLayout(screen(...columns), moveColumn(saved('P', 'A', 'B'), name, before)));
  expect(move('B', 'A')).toEqual(['P', 'B', 'A']);
  expect(move('A', null)).toEqual(['P', 'B', 'A']);
  expect(move('B', 'P')).toEqual(['P', 'B', 'A']);
  expect(move('P', null)).toEqual(['P', 'A', 'B']);
});
