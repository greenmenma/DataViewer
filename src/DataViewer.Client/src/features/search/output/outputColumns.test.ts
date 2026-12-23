import type { GridLayoutData, SearchScreen } from '../types';
import { outputColumns } from './outputColumns';

const column = (name: string) => ({
  name, label: name, type: 'text' as const, format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null,
});
const screen = { columns: ['A', 'B', 'C', 'D'].map(column) } as unknown as SearchScreen;
const layout: GridLayoutData = {
  columns: [
    { name: 'C', width: 100, visible: true },
    { name: 'A', width: 100, visible: false },
    { name: 'B', width: 100, visible: true },
  ],
  sort: [],
};

it('表示中の列とすべての列を表示設定の順に並べる', () => {
  expect(outputColumns(screen, layout, 'visible')).toEqual(['C', 'B']);
  // 表示設定にない列は、画面の定義の順で後ろに付ける
  expect(outputColumns(screen, layout, 'all')).toEqual(['C', 'A', 'B', 'D']);
});
