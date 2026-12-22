import {
  memo,
  useCallback,
  useId,
  useLayoutEffect,
  useMemo,
  useState,
  useSyncExternalStore,
  type ClipboardEvent,
  type KeyboardEvent,
  type MouseEvent,
} from 'react';
import { formatCell } from './cells';
import './grid.css';
import { HeaderCell, type DropSide } from './HeaderCell';
import { HEADER_ROW, moveCell, type CellPosition } from './keyboard';
import {
  clampWidth,
  HEADER_HEIGHT,
  placeOf,
  ROW_HEIGHT,
  TOTALS_HEIGHT,
  useColumnLayout,
  useColumnTable,
  viewportOf,
  widthsOf,
  type ColumnLayout,
  type PlacedColumn,
  type Viewport,
} from './layout';
import type { CellValue, RowSource } from './RowSource';
import { TotalsRow, type GridTotal } from './TotalsRow';
import type { GridColumn, SortKey } from './types';

/** 列の名前ごとの、値から表示名への対応。 */
export type OptionLabels = Record<string, ReadonlyMap<string, string>>;

export interface GridProps {
  /** 読み上げに使う名前。 */
  label: string;
  /** 表示する列だけを、表示する順に渡す。 */
  columns: GridColumn[];
  source: RowSource;
  sort: SortKey[];
  onSortChange: (sort: SortKey[]) => void;
  /** 幅を変え終わったときに呼ぶ。 */
  onColumnResize: (name: string, width: number) => void;
  /** @param before この列の前へ動かす。null なら最後へ。 */
  onColumnMove: (name: string, before: string | null) => void;
  optionLabels?: OptionLabels;
  /** 列の名前ごとの集計。なければ集計の行を出さない。 */
  totals?: Record<string, GridTotal>;
  /** 変わったら先頭の行へ戻る。 */
  resetKey?: string;
}

const EMPTY: Viewport = { firstRow: 0, lastRow: 0, firstColumn: 0, lastColumn: 0, slots: 1 };
const NO_LABELS: OptionLabels = {};

/** Alt と左右の矢印で、1 回に変える幅。 */
const RESIZE_STEP = 10;

/** 何も選んでいないときに、最初のセルを選ぶキー。 */
const START_KEYS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'PageUp', 'PageDown'];

const isSame = (a: Viewport, b: Viewport) =>
  a.firstRow === b.firstRow &&
  a.lastRow === b.lastRow &&
  a.firstColumn === b.firstColumn &&
  a.lastColumn === b.lastColumn &&
  a.slots === b.slots;

const cellId = (gridId: string, { row, column }: CellPosition) => `${gridId}-${row}-${column}`;

function textOf(value: CellValue | undefined, column: GridColumn, labels: OptionLabels): string {
  if (value === null || value === undefined) return '';
  return labels[column.name]?.get(value) ?? formatCell(value, column);
}

/** 大量の行を、見えている範囲だけ描く一覧。 */
export function Grid({
  label,
  columns,
  source,
  sort,
  onSortChange,
  onColumnResize,
  onColumnMove,
  optionLabels = NO_LABELS,
  totals,
  resetKey,
}: GridProps) {
  const gridId = useId();
  const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
  const [selected, setSelected] = useState<{ source: RowSource; row: number; name: string } | null>(null);
  const table = useColumnTable(columns, sort, onSortChange);
  const layout = useColumnLayout(table, columns);
  const rowCount = useSyncExternalStore(source.subscribe, () => source.rowCount);
  const placed = useMemo(() => [...layout.pinned, ...layout.scrolling], [layout]);
  const widths = useMemo(() => widthsOf(layout), [layout]);
  const bottom = totals ? TOTALS_HEIGHT : 0;

  useLayoutEffect(() => {
    if (scroller) scroller.scrollTop = 0;
  }, [scroller, resetKey]);

  // 検索し直したら行の選択は外す。列は並べ替えても同じ列を選び続ける
  const active = useMemo((): CellPosition | null => {
    if (!selected || selected.row >= rowCount) return null;
    if (selected.row !== HEADER_ROW && selected.source !== source) return null;
    const column = placed.findIndex((x) => x.column.name === selected.name);
    return column < 0 ? null : { row: selected.row, column };
  }, [selected, source, placed, rowCount]);

  const select = (position: CellPosition | null) =>
    setSelected(position && { source, row: position.row, name: placed[position.column]!.column.name });

  const bodyHeight = () => Math.max(0, scroller!.clientHeight - HEADER_HEIGHT - bottom);

  /** セルが隠れていれば、見える位置まで動かす。 */
  const reveal = ({ row, column }: CellPosition) => {
    if (!scroller) return;
    if (row !== HEADER_ROW) {
      const top = row * ROW_HEIGHT;
      const height = bodyHeight();
      if (top < scroller.scrollTop) scroller.scrollTop = top;
      else if (top + ROW_HEIGHT > scroller.scrollTop + height) scroller.scrollTop = top + ROW_HEIGHT - height;
    }
    const target = placed[column]!;
    if (target.column.pinned) return;
    const width = scroller.clientWidth - layout.pinnedWidth;
    if (target.left < scroller.scrollLeft) scroller.scrollLeft = target.left;
    else if (target.left + target.column.width > scroller.scrollLeft + width) {
      scroller.scrollLeft = Math.min(target.left, target.left + target.column.width - width);
    }
  };

  const sortBy = (column: GridColumn, isMultiple: boolean) => {
    if (column.sortable) table.getColumn(column.name)?.toggleSorting(undefined, isMultiple);
  };

  const handleKeyDown = (event: KeyboardEvent) => {
    if (event.nativeEvent.isComposing || placed.length === 0) return;
    const column = active && placed[active.column]!.column;
    if (event.altKey) {
      if (active?.row !== HEADER_ROW || !['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
      event.preventDefault();
      onColumnResize(column!.name, clampWidth(column!.width + (event.key === 'ArrowRight' ? RESIZE_STEP : -RESIZE_STEP)));
      return;
    }
    if (!active) {
      const first = { row: rowCount > 0 ? 0 : HEADER_ROW, column: 0 };
      // Ctrl+Home と Ctrl+End は、どこから押しても行き先が同じなので、そのまま移る
      const jump = (event.ctrlKey || event.metaKey) && ['Home', 'End'].includes(event.key);
      if (!jump && (event.ctrlKey || event.metaKey || !START_KEYS.includes(event.key))) return;
      event.preventDefault();
      const next = jump ? moveCell(first, event, { rowCount, columnCount: placed.length, pageRows: 1 })! : first;
      select(next);
      reveal(next);
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      select(null);
      return;
    }
    if (active.row === HEADER_ROW && (event.key === 'Enter' || event.key === ' ')) {
      event.preventDefault();
      sortBy(column!, event.shiftKey);
      return;
    }
    const pageRows = Math.max(1, Math.floor(bodyHeight() / ROW_HEIGHT) - 1);
    const next = moveCell(active, event, { rowCount, columnCount: placed.length, pageRows });
    if (next === undefined) return;
    select(next);
    // 端から Tab で出るときは、ブラウザーの動きに任せる
    if (next) {
      event.preventDefault();
      reveal(next);
    }
  };

  const handleCopy = (event: ClipboardEvent) => {
    if (!active) return;
    const { column } = placed[active.column]!;
    const values = source.getRow(active.row);
    if (active.row !== HEADER_ROW && !values) return;
    event.preventDefault();
    event.clipboardData.setData(
      'text/plain',
      values ? textOf(values[source.fields.indexOf(column.name)], column, optionLabels) : column.label,
    );
  };

  return (
    <div className="grid-frame">
      <div
        ref={setScroller}
        className="grid"
        role="grid"
        tabIndex={0}
        aria-label={label}
        aria-rowcount={rowCount + (totals ? 2 : 1)}
        aria-colcount={columns.length}
        aria-activedescendant={active ? cellId(gridId, active) : undefined}
        style={widths}
        onKeyDown={handleKeyDown}
        onCopy={handleCopy}
      >
        <div className="grid-canvas">
          <HeaderRow
            layout={layout}
            placed={placed}
            sort={sort}
            activeId={active?.row === HEADER_ROW ? cellId(gridId, active) : undefined}
            activeColumn={active?.row === HEADER_ROW ? active.column : null}
            onSort={sortBy}
            onResizing={(resized) => {
              for (const [name, value] of Object.entries(widthsOf(layout, resized))) {
                scroller?.style.setProperty(name, value);
              }
            }}
            onColumnResize={onColumnResize}
            onColumnMove={onColumnMove}
          />
          <Body
            gridId={gridId}
            scroller={scroller}
            bottom={bottom}
            layout={layout}
            columns={columns}
            source={source}
            rowCount={rowCount}
            optionLabels={optionLabels}
            active={active}
            onSelect={select}
          />
          {totals && <TotalsRow layout={layout} totals={totals} rowIndex={rowCount + 2} />}
        </div>
      </div>
      <Failure source={source} />
    </div>
  );
}

/** 取得できなかった範囲と、再試行のボタン。 */
function Failure({ source }: { source: RowSource }) {
  useSyncExternalStore(source.subscribe, source.getVersion);
  const [failure] = source.failures;
  if (!failure) return null;
  const { offset, limit, error } = failure;
  return (
    <div className="grid-failure" role="alert">
      <p>
        {offset === 0 ? '' : `${(offset + 1).toLocaleString()}〜${(offset + limit).toLocaleString()} 行目を取得できませんでした。`}
        {error instanceof Error ? error.message : '取得できませんでした。'}
      </p>
      <button type="button" className="btn" onClick={() => source.retry()}>
        再試行
      </button>
    </div>
  );
}

interface BodyProps {
  gridId: string;
  scroller: HTMLDivElement | null;
  /** 下に固定した行の高さ。 */
  bottom: number;
  layout: ColumnLayout;
  columns: GridColumn[];
  source: RowSource;
  rowCount: number;
  optionLabels: OptionLabels;
  active: CellPosition | null;
  onSelect: (position: CellPosition) => void;
}

/** スクロールで描き直すのはここだけにする。 */
function Body({ gridId, scroller, bottom, layout, columns, source, rowCount, optionLabels, active, onSelect }: BodyProps) {
  useSyncExternalStore(source.subscribe, source.getVersion);
  const [viewport, setViewport] = useState(EMPTY);

  useLayoutEffect(() => {
    if (!scroller) return;
    const measure = () => {
      const { scrollTop, scrollLeft, clientWidth, clientHeight } = scroller;
      const height = Math.max(0, clientHeight - HEADER_HEIGHT - bottom);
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
  }, [scroller, bottom, layout, rowCount, source]);

  const valueIndexes = useMemo(
    () => new Map(columns.map((x) => [x.name, source.fields.indexOf(x.name)])),
    [columns, source],
  );
  const handleClick = useCallback(
    (event: MouseEvent) => {
      const cell = (event.target as Element).closest('[role="gridcell"]');
      const row = cell?.closest('[role="row"]');
      if (!cell || !row) return;
      onSelect({ row: Number(row.getAttribute('aria-rowindex')) - 2, column: Number(cell.getAttribute('aria-colindex')) - 1 });
    },
    [onSelect],
  );

  const { firstRow, lastRow, firstColumn, lastColumn, slots } = viewport;
  const row = (rowIndex: number, key: React.Key) => (
    <Row
      key={key}
      gridId={gridId}
      rowIndex={rowIndex}
      values={source.getRow(rowIndex)}
      layout={layout}
      firstColumn={firstColumn}
      lastColumn={lastColumn}
      valueIndexes={valueIndexes}
      optionLabels={optionLabels}
      activeColumn={active?.row === rowIndex ? active.column : null}
    />
  );
  const isActiveHidden = active && active.row !== HEADER_ROW && (active.row < firstRow || active.row >= lastRow);
  return (
    <div className="grid-body" style={{ height: rowCount * ROW_HEIGHT }} onClick={handleClick}>
      {/* 画面から出た行の要素を、入ってきた行に使い回す */}
      {Array.from({ length: lastRow - firstRow }, (_, i) => row(firstRow + i, (firstRow + i) % slots))}
      {/* 読み上げの対象がなくならないように、選んだセルの行は残す */}
      {isActiveHidden && row(active.row, 'active')}
    </div>
  );
}

interface HeaderRowProps {
  layout: ColumnLayout;
  placed: PlacedColumn[];
  sort: SortKey[];
  activeId: string | undefined;
  activeColumn: number | null;
  onSort: (column: GridColumn, isMultiple: boolean) => void;
  onResizing: (resized: { index: number; width: number } | undefined) => void;
  onColumnResize: GridProps['onColumnResize'];
  onColumnMove: GridProps['onColumnMove'];
}

function HeaderRow(props: HeaderRowProps) {
  const { layout, placed, sort, activeId, activeColumn, onSort, onResizing, onColumnResize, onColumnMove } = props;
  const [dragged, setDragged] = useState<string | null>(null);
  const [target, setTarget] = useState<{ index: number; side: DropSide } | null>(null);
  const stop = () => {
    setDragged(null);
    setTarget(null);
  };
  const drop = () => {
    if (dragged && target) {
      const before = placed[target.side === 'before' ? target.index : target.index + 1]?.column.name ?? null;
      const next = placed[placed.findIndex((x) => x.column.name === dragged) + 1]?.column.name ?? null;
      // 同じ位置なら何もしない
      if (before !== dragged && before !== next) onColumnMove(dragged, before);
    }
    stop();
  };

  const cell = (x: PlacedColumn) => (
    <HeaderCell
      key={x.column.name}
      placed={x}
      id={x.index === activeColumn ? activeId : undefined}
      sort={sort}
      dropSide={dragged && target?.index === x.index ? target.side : null}
      onSort={(isMultiple) => onSort(x.column, isMultiple)}
      onResizing={(width) => onResizing(width === null ? undefined : { index: x.index, width })}
      onResize={(width) => onColumnResize(x.column.name, width)}
      onDragStart={() => setDragged(x.column.name)}
      onDragOver={(side) => {
        if (target?.index !== x.index || target.side !== side) setTarget({ index: x.index, side });
      }}
      onDragEnd={stop}
      onDrop={drop}
    />
  );
  return (
    <div className="grid-header" role="row" aria-rowindex={1}>
      <div className="grid-pinned">{layout.pinned.map(cell)}</div>
      {layout.scrolling.map(cell)}
    </div>
  );
}

interface RowProps {
  gridId: string;
  rowIndex: number;
  values: CellValue[] | undefined;
  layout: ColumnLayout;
  firstColumn: number;
  lastColumn: number;
  valueIndexes: Map<string, number>;
  optionLabels: OptionLabels;
  /** この行で選んでいる列。 */
  activeColumn: number | null;
}

const Row = memo(function Row(props: RowProps) {
  const { gridId, rowIndex, values, layout, firstColumn, lastColumn, valueIndexes, optionLabels, activeColumn } = props;
  const isActive = (x: PlacedColumn) => x.index === activeColumn;
  const cell = (x: PlacedColumn) => {
    const { column, index } = x;
    const text = textOf(values?.[valueIndexes.get(column.name)!], column, optionLabels);
    const isNumber = column.type === 'number' && !optionLabels[column.name];
    return (
      <div
        key={column.name}
        id={isActive(x) ? cellId(gridId, { row: rowIndex, column: index }) : undefined}
        className={`grid-cell${isNumber ? ' grid-number' : ''}${isActive(x) ? ' grid-active' : ''}`}
        role="gridcell"
        aria-colindex={index + 1}
        aria-selected={isActive(x) || undefined}
        // 幅に収まらない値も、選べば全体を読める
        title={isActive(x) ? text : undefined}
        style={placeOf(index)}
      >
        {text}
      </div>
    );
  };
  // 読み込み中の行と、横に隠れた列でも、選んだセルだけは描く
  const pinned = values ? layout.pinned : layout.pinned.filter(isActive);
  const scrolling = layout.scrolling.filter((x, i) => isActive(x) || (values && i >= firstColumn && i < lastColumn));
  return (
    <div
      className={`grid-row${rowIndex % 2 === 1 ? ' grid-row-odd' : ''}${values ? '' : ' grid-loading'}${activeColumn === null ? '' : ' grid-row-active'}`}
      role="row"
      aria-rowindex={rowIndex + 2}
      aria-busy={!values || undefined}
      style={{ transform: `translateY(${rowIndex * ROW_HEIGHT}px)` }}
    >
      {pinned.length > 0 && <div className="grid-pinned">{pinned.map(cell)}</div>}
      {scrolling.map(cell)}
    </div>
  );
});
