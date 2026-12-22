import { memo, useLayoutEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { formatCell } from './cells';
import './grid.css';
import {
  HEADER_HEIGHT,
  ROW_HEIGHT,
  useColumnLayout,
  useColumnTable,
  viewportOf,
  type ColumnLayout,
  type PlacedColumn,
  type Viewport,
} from './layout';
import type { CellValue, RowSource } from './RowSource';
import type { GridColumn, SortKey } from './types';

export interface GridProps {
  /** 読み上げに使う名前。 */
  label: string;
  /** 表示する列だけを、表示する順に渡す。 */
  columns: GridColumn[];
  source: RowSource;
  sort: SortKey[];
  onSortChange: (sort: SortKey[]) => void;
}

const EMPTY: Viewport = { firstRow: 0, lastRow: 0, firstColumn: 0, lastColumn: 0, slots: 1 };

const isSame = (a: Viewport, b: Viewport) =>
  a.firstRow === b.firstRow &&
  a.lastRow === b.lastRow &&
  a.firstColumn === b.firstColumn &&
  a.lastColumn === b.lastColumn &&
  a.slots === b.slots;

/** 大量の行を、見えている範囲だけ描く一覧。 */
export function Grid({ label, columns, source, sort, onSortChange }: GridProps) {
  const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
  const table = useColumnTable(columns, sort, onSortChange);
  const layout = useColumnLayout(table, columns);
  const rowCount = useSyncExternalStore(source.subscribe, () => source.rowCount);

  const widths = useMemo(() => {
    const style: Record<string, string> = { '--pinned-width': `${layout.pinnedWidth}px` };
    for (const { index, left, column } of [...layout.pinned, ...layout.scrolling]) {
      style[`--x${index}`] = `${left}px`;
      style[`--w${index}`] = `${column.width}px`;
    }
    return style;
  }, [layout]);

  return (
    <div
      ref={setScroller}
      className="grid"
      role="grid"
      tabIndex={0}
      aria-label={label}
      aria-rowcount={rowCount + 1}
      aria-colcount={columns.length}
      style={widths}
    >
      <div className="grid-canvas" style={{ width: layout.pinnedWidth + layout.scrollingWidth }}>
        <HeaderRow layout={layout} />
        <Body scroller={scroller} layout={layout} columns={columns} source={source} rowCount={rowCount} />
      </div>
    </div>
  );
}

interface BodyProps {
  scroller: HTMLDivElement | null;
  layout: ColumnLayout;
  columns: GridColumn[];
  source: RowSource;
  rowCount: number;
}

/** スクロールで描き直すのはここだけにする。 */
function Body({ scroller, layout, columns, source, rowCount }: BodyProps) {
  useSyncExternalStore(source.subscribe, source.getVersion);
  const [viewport, setViewport] = useState(EMPTY);

  useLayoutEffect(() => {
    if (!scroller) return;
    const measure = () => {
      const { scrollTop, scrollLeft, clientWidth, clientHeight } = scroller;
      const height = Math.max(0, clientHeight - HEADER_HEIGHT);
      const next = viewportOf(layout, rowCount, { top: scrollTop, left: scrollLeft, width: clientWidth, height });
      setViewport((current) => (isSame(current, next) ? current : next));
      source.setRange(Math.floor(scrollTop / ROW_HEIGHT), Math.floor((scrollTop + height) / ROW_HEIGHT));
    };
    measure();
    scroller.addEventListener('scroll', measure, { passive: true });
    const observer = new ResizeObserver(measure);
    observer.observe(scroller);
    return () => {
      scroller.removeEventListener('scroll', measure);
      observer.disconnect();
    };
  }, [scroller, layout, rowCount, source]);

  const valueIndexes = useMemo(
    () => new Map(columns.map((x) => [x.name, source.fields.indexOf(x.name)])),
    [columns, source],
  );
  const { firstRow, lastRow, firstColumn, lastColumn, slots } = viewport;
  return (
    <div className="grid-body" style={{ height: rowCount * ROW_HEIGHT }}>
      {Array.from({ length: lastRow - firstRow }, (_, i) => {
        const rowIndex = firstRow + i;
        return (
          <Row
            // 画面から出た行の要素を、入ってきた行に使い回す
            key={rowIndex % slots}
            rowIndex={rowIndex}
            values={source.getRow(rowIndex)}
            layout={layout}
            firstColumn={firstColumn}
            lastColumn={lastColumn}
            valueIndexes={valueIndexes}
          />
        );
      })}
    </div>
  );
}

function HeaderRow({ layout }: { layout: ColumnLayout }) {
  const cell = ({ column, index }: PlacedColumn) => (
    <div key={column.name} className="grid-head" role="columnheader" aria-colindex={index + 1} style={placeOf(index)}>
      {column.label}
    </div>
  );
  return (
    <div className="grid-header" role="row" aria-rowindex={1}>
      <div className="grid-pinned">{layout.pinned.map(cell)}</div>
      {layout.scrolling.map(cell)}
    </div>
  );
}

const placeOf = (index: number) => ({ left: `var(--x${index})`, width: `var(--w${index})` });

interface RowProps {
  rowIndex: number;
  values: CellValue[] | undefined;
  layout: ColumnLayout;
  firstColumn: number;
  lastColumn: number;
  valueIndexes: Map<string, number>;
}

const Row = memo(function Row({ rowIndex, values, layout, firstColumn, lastColumn, valueIndexes }: RowProps) {
  const cell = ({ column, index }: PlacedColumn) => (
    <div
      key={column.name}
      className={column.type === 'number' ? 'grid-cell grid-number' : 'grid-cell'}
      role="gridcell"
      aria-colindex={index + 1}
      style={placeOf(index)}
    >
      {values && formatCell(values[valueIndexes.get(column.name)!] ?? null, column)}
    </div>
  );
  return (
    <div
      className={values ? 'grid-row' : 'grid-row grid-loading'}
      role="row"
      aria-rowindex={rowIndex + 2}
      aria-busy={!values || undefined}
      style={{ transform: `translateY(${rowIndex * ROW_HEIGHT}px)` }}
    >
      {values && (
        <>
          {layout.pinned.length > 0 && <div className="grid-pinned">{layout.pinned.map(cell)}</div>}
          {layout.scrolling.slice(firstColumn, lastColumn).map(cell)}
        </>
      )}
    </div>
  );
});
