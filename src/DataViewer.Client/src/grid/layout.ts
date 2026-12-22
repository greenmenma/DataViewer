import {
  columnOrderingFeature,
  columnPinningFeature,
  columnSizingFeature,
  rowSortingFeature,
  tableFeatures,
  useTable,
  type ColumnDef,
} from '@tanstack/react-table';
import { useMemo } from 'react';
import type { CellValue } from './RowSource';
import type { GridColumn, SortKey } from './types';

export const MIN_WIDTH = 40;
export const MAX_WIDTH = 1000;
export const ROW_HEIGHT = 30;
export const TOTALS_HEIGHT = 42;
export const HEADER_HEIGHT = 32;

/** ブラウザーの表示の外に、これだけ余分に描く。 */
const EXTRA_ROWS = 10;
const EXTRA_PIXELS = 240;

const features = tableFeatures({
  columnOrderingFeature,
  columnPinningFeature,
  columnSizingFeature,
  rowSortingFeature,
});

/** 画面上の位置が決まった列。 */
export interface PlacedColumn {
  column: GridColumn;
  /** 左から数えた順番。固定した列が先。 */
  index: number;
  /** 固定した列、または固定していない列の中での左端。 */
  left: number;
}

const NO_ROWS: CellValue[][] = [];

/** 列の並び、固定、幅、並べ替えの状態を TanStack Table で管理する。 */
export function useColumnTable(columns: GridColumn[], sort: SortKey[], onSortChange: (sort: SortKey[]) => void) {
  const definitions = useMemo(
    () =>
      columns.map((x): ColumnDef<typeof features, CellValue[]> => ({
        id: x.name,
        size: x.width,
        minSize: MIN_WIDTH,
        maxSize: MAX_WIDTH,
        enableSorting: x.sortable,
        sortDescFirst: false,
      })),
    [columns],
  );
  const state = useMemo(
    () => ({
      columnOrder: columns.map((x) => x.name),
      columnPinning: { start: columns.filter((x) => x.pinned).map((x) => x.name), end: [] },
      columnSizing: Object.fromEntries(columns.map((x) => [x.name, x.width])),
      sorting: sort.map((x) => ({ id: x.column, desc: x.direction === 'desc' })),
    }),
    [columns, sort],
  );
  return useTable({
    features,
    columns: definitions,
    data: NO_ROWS,
    state,
    manualSorting: true,
    enableMultiSort: true,
    maxMultiSortColCount: 5,
    onSortingChange: (update) => {
      const next = typeof update === 'function' ? update(state.sorting) : update;
      onSortChange(next.map((x) => ({ column: x.id, direction: x.desc ? 'desc' : 'asc' })));
    },
  });
}

export interface ColumnLayout {
  pinned: PlacedColumn[];
  scrolling: PlacedColumn[];
  pinnedWidth: number;
  scrollingWidth: number;
}

export function useColumnLayout(table: ReturnType<typeof useColumnTable>, columns: GridColumn[]): ColumnLayout {
  return useMemo(() => {
    const byName = new Map(columns.map((x) => [x.name, x]));
    const start = table.getStartLeafColumns();
    const pinned = start.map((x, index) => ({ column: byName.get(x.id)!, index, left: x.getStart('start') }));
    const scrolling = table
      .getCenterLeafColumns()
      .map((x, i) => ({ column: byName.get(x.id)!, index: start.length + i, left: x.getStart('center') }));
    return { pinned, scrolling, pinnedWidth: table.getStartTotalSize(), scrollingWidth: table.getCenterTotalSize() };
  }, [table, columns]);
}

/** 描く行と列の範囲。last は含まない。 */
export interface Viewport {
  firstRow: number;
  lastRow: number;
  firstColumn: number;
  lastColumn: number;
  /** 使い回す行の要素の数。スクロール中に変えない。 */
  slots: number;
}

export function viewportOf(
  layout: ColumnLayout,
  rowCount: number,
  scroll: { top: number; left: number; width: number; height: number },
): Viewport {
  const firstRow = Math.max(0, Math.floor(scroll.top / ROW_HEIGHT) - EXTRA_ROWS);
  const lastRow = Math.min(rowCount, Math.ceil((scroll.top + scroll.height) / ROW_HEIGHT) + EXTRA_ROWS);
  const left = scroll.left - EXTRA_PIXELS;
  const right = scroll.left + scroll.width - layout.pinnedWidth + EXTRA_PIXELS;
  const { scrolling } = layout;
  let firstColumn = scrolling.findIndex((x) => x.left + x.column.width > left);
  if (firstColumn < 0) firstColumn = scrolling.length;
  let lastColumn = firstColumn;
  while (lastColumn < scrolling.length && scrolling[lastColumn]!.left < right) lastColumn++;
  const slots = Math.ceil(scroll.height / ROW_HEIGHT) + 1 + EXTRA_ROWS * 2;
  return { firstRow: Math.min(firstRow, lastRow), lastRow, firstColumn, lastColumn, slots };
}

export const clampWidth = (width: number) => Math.round(Math.max(MIN_WIDTH, Math.min(width, MAX_WIDTH)));

/** 列の位置と幅は CSS の変数で渡し、幅を変えている間に行を描き直さずに済ませる。 */
export const placeOf = (index: number) => ({ left: `var(--x${index})`, width: `var(--w${index})` });

/** @param resized 幅を変えている途中の列。 */
export function widthsOf(layout: ColumnLayout, resized?: { index: number; width: number }): Record<string, string> {
  const style: Record<string, string> = {};
  const place = (columns: PlacedColumn[], total: number) => {
    let shift = 0;
    for (const { index, left, column } of columns) {
      const width = index === resized?.index ? resized.width : column.width;
      style[`--x${index}`] = `${left + shift}px`;
      style[`--w${index}`] = `${width}px`;
      shift += width - column.width;
    }
    return total + shift;
  };
  const pinnedWidth = place(layout.pinned, layout.pinnedWidth);
  style['--pinned-width'] = `${pinnedWidth}px`;
  style['--canvas-width'] = `${pinnedWidth + place(layout.scrolling, layout.scrollingWidth)}px`;
  return style;
}
