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
import { CellEditor, type CommitMove } from './edit/CellEditor';
import type { EditBuffer, RowEdit, RowId } from './edit/EditBuffer';
import { normalizeInput, type ColumnValidation } from './edit/validation';
import { createRowReader } from './rowReader';
import { hrefOf } from './link';
import type { CellValue, RowSource } from './RowSource';
import { TotalsRow, type GridTotal } from './TotalsRow';
import type { GridColumn, SortKey } from './types';

/** 一覧で編集するときに渡すもの。なければ参照のみ。 */
export interface GridEditProps {
  buffer: EditBuffer;
  /** 既存の行で編集できる列。 */
  editableColumns: ReadonlySet<string>;
  /** 追加した行に入力できる列。 */
  insertColumns: ReadonlySet<string>;
  validation: Readonly<Record<string, ColumnValidation | null | undefined>>;
  /** 読み込んだ行の番号から、行の名前を引く。まだなければ undefined。 */
  rowIdOf: (row: number) => RowId | undefined;
  /** 読み込んだ行の番号から、保存に使う行の印を引く。 */
  rowKeyOf?: (row: number) => string | undefined;
  /** 保存中など、編集を止めているか。 */
  isLocked?: boolean;
  /** 選んで見える位置まで動かす行。serial が変わるたびに移る。column がなければ最初の入力できる列。 */
  target?: { id: RowId; column: string | null; serial: number };
  /** 選んでいる行が変わったときに呼ぶ。 */
  onActiveChange?: (id: RowId | undefined) => void;
  /** 変わったら行の選択を外す（行の位置がずれる保存の後など）。 */
  selectionKey?: number;
}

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
  edit?: GridEditProps;
  /** 縦にスクロールする要素を受け取る。ガントが位置を読む。 */
  onScroller?: (element: HTMLDivElement | null) => void;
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

const NO_ERRORS: Readonly<Record<string, string>> = {};
const subscribeNothing = () => () => {};
const zero = () => 0;

/** 行の状態とセルの状態を、読み上げの文にする。 */
function describe(kind: RowEdit['kind'] | undefined, isChanged: boolean, error: string | undefined): string | undefined {
  const parts = [
    kind === 'insert' ? '追加する行' : kind === 'delete' ? '削除する行' : '',
    isChanged ? '変更あり' : '',
    error ?? '',
  ].filter(Boolean);
  return parts.length > 0 ? parts.join('、') : undefined;
}

const cellId = (gridId: string, { row, column }: CellPosition) => `${gridId}-${row}-${column}`;

/** 選択肢の表示名の上に、行と一緒に届いた文字を重ねる。まだ行にない値を選んだときは、選択肢の表示名が出る。 */
function mergeLabels(options: OptionLabels, rows: OptionLabels): OptionLabels {
  const merged = Object.entries(rows).map(([name, labels]) => [name, new Map([...(options[name] ?? []), ...labels])] as const);
  return { ...options, ...Object.fromEntries(merged) };
}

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
  edit,
  onScroller,
}: GridProps) {
  const gridId = useId();
  const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
  // 選択は「同じ条件で読んだ一覧」に結び付ける。保存の後に同じ条件で読み直しても（行の入れ物は作り直される）外さない
  // 行の追加・削除を保存した後は、同じ位置が別の行になるため外す
  const scope: unknown = resetKey === undefined ? source : `${resetKey}|${edit?.selectionKey ?? 0}`;
  const [selected, setSelected] = useState<{ scope: unknown; row: number; name: string } | null>(null);
  const table = useColumnTable(columns, sort, onSortChange);
  const layout = useColumnLayout(table, columns);
  const sourceRows = useSyncExternalStore(source.subscribe, () => source.rowCount);
  const buffer = edit?.buffer;
  const editVersion = useSyncExternalStore(buffer?.subscribe ?? subscribeNothing, buffer?.getVersion ?? zero);
  // 追加した行は先頭に並べる
  const reader = useMemo(() => createRowReader(source, edit), [source, edit, editVersion, sourceRows]); // eslint-disable-line react-hooks/exhaustive-deps
  const { extra, idOf } = reader;
  const rowCount = reader.count;
  // 見せる文字は、読んだ行と一緒に届く。編集の欄は、置き換える前の値と選択肢（optionLabels）のまま
  const rowLabels = useSyncExternalStore(source.subscribe, () => source.labels);
  const labels = useMemo((): OptionLabels => mergeLabels(optionLabels, rowLabels), [optionLabels, rowLabels]);
  const emptyRow = useMemo(() => source.fields.map(() => null), [source]);
  const valuesOf = (row: number) => (row < extra ? emptyRow : source.getRow(row - extra));
  const [editing, setEditing] = useState<{ row: number; name: string; text: string } | null>(null);
  const [notice, setNotice] = useState({ text: '', count: 0 });
  const placed = useMemo(() => [...layout.pinned, ...layout.scrolling], [layout]);
  const widths = useMemo(() => widthsOf(layout), [layout]);
  const bottom = totals ? TOTALS_HEIGHT : 0;

  useLayoutEffect(() => {
    if (scroller) scroller.scrollTop = 0;
  }, [scroller, resetKey]);

  useLayoutEffect(() => {
    onScroller?.(scroller);
  }, [scroller, onScroller]);

  // 指定された行へ移る（追加した行、保存できなかった行）
  const target = edit?.target;
  useLayoutEffect(() => {
    if (!target || !scroller || placed.length === 0) return;
    let row = -1;
    for (let i = 0; i < extra; i++) {
      if (idOf(i) === target.id) row = i;
    }
    if (row < 0) {
      for (let i = 0; i < sourceRows; i++) {
        if (edit!.rowIdOf(i) === target.id) {
          row = i + extra;
          break;
        }
      }
    }
    if (row < 0) return;
    let column = placed.findIndex((x) => x.column.name === target.column);
    if (column < 0) column = Math.max(0, placed.findIndex((x) => !blockedReason(row, x.column.name)));
    scroller.focus({ preventScroll: true });
    select({ row, column });
    reveal({ row, column });
  }, [target?.serial, scroller]); // eslint-disable-line react-hooks/exhaustive-deps

  // 条件を変えて検索し直したら行の選択は外す。列は並べ替えても同じ列を選び続ける
  const active = useMemo((): CellPosition | null => {
    if (!selected || selected.row >= rowCount) return null;
    if (selected.row !== HEADER_ROW && selected.scope !== scope) return null;
    const column = placed.findIndex((x) => x.column.name === selected.name);
    return column < 0 ? null : { row: selected.row, column };
  }, [selected, scope, placed, rowCount]);

  const select = (position: CellPosition | null) => {
    setEditing(null);
    setSelected(position && { scope, row: position.row, name: placed[position.column]!.column.name });
  };
  // 選んだ行がまだ読み込まれていなくても、届いたら行の番号を知らせる（一覧全体は描き直さず、番号が変わったときだけ）
  const activeRow = active && active.row !== HEADER_ROW ? active.row : null;
  const activeId = useSyncExternalStore(source.subscribe, () => (activeRow === null ? undefined : idOf(activeRow)));
  const onActiveChange = edit?.onActiveChange;
  useLayoutEffect(() => {
    onActiveChange?.(activeId);
  }, [activeId, onActiveChange]);
  const isEditing = !!(editing && active && editing.row === active.row && editing.name === placed[active.column]?.column.name);

  /** 画面に出す値。控えにあればそれ。 */
  const currentOf = (row: number, name: string): CellValue => reader.valueOf(row, name) ?? null;
  /** 編集できない理由。編集できるなら undefined。 */
  const blockedReason = (row: number, name: string): string | undefined => {
    const id = idOf(row);
    if (edit?.isLocked) return '保存しています。';
    if (!edit || !valuesOf(row)) return 'この行はまだ読み込んでいません。';
    // 追加だけを許された人には、既存の行の印が返らない
    if (id === undefined) return 'この行は編集できません。';
    const kind = edit.buffer.rowOf(id)?.kind;
    if (kind === 'delete') return '削除する行は編集できません。';
    if (kind === 'insert') return edit.insertColumns.has(name) ? undefined : 'この列は、追加する行には入力できません。';
    return edit.editableColumns.has(name) ? undefined : 'この列は編集できません。';
  };
  const announce = (text: string) => setNotice((x) => ({ text, count: x.count + 1 }));

  /** 値を控えに書き、入力の検査の印を付ける。 */
  const write = (row: number, column: GridColumn, value: string | null) =>
    reader.write(row, column.name, column.type, value, edit!.validation[column.name]);

  /** 選んだセルの編集を始める。始められなければ理由を読み上げて false を返す。 */
  const startEdit = (position: CellPosition, typed?: string): boolean => {
    if (!edit || position.row === HEADER_ROW) return false;
    const { column } = placed[position.column]!;
    const reason = blockedReason(position.row, column.name);
    if (reason) {
      announce(reason);
      return false;
    }
    if (column.type === 'boolean') {
      // 文字を打っても変えない。Space と F2 で切り替える
      if (typed !== undefined) return false;
      write(position.row, column, currentOf(position.row, column.name) === 'true' ? 'false' : 'true');
      return false;
    }
    const current = currentOf(position.row, column.name) ?? '';
    const isText = column.type === 'text' || column.type === 'number';
    setEditing({ row: position.row, name: column.name, text: typed !== undefined && isText && !optionLabels[column.name] ? typed : current });
    return true;
  };

  const commit = (text: string, move: CommitMove) => {
    if (!active || !editing) return;
    const { column } = placed[active.column]!;
    setEditing(null);
    const value = optionLabels[column.name] ? (text === '' ? null : text) : normalizeInput(text, column.type);
    if (value !== currentOf(active.row, column.name)) write(active.row, column, value);
    if (move === 'down') {
      const next = moveCell(active, { key: 'Enter', shiftKey: false, ctrlKey: false, metaKey: false }, { rowCount, columnCount: placed.length, pageRows: 1 });
      if (next) {
        select(next);
        reveal(next);
      }
    } else if (move) {
      const next = nextEditable(active, move === 'previous');
      if (next) {
        select(next);
        reveal(next);
      }
    }
  };

  /** Tab で移る先の、編集できるセル。 */
  const nextEditable = (from: CellPosition, isBackward: boolean): CellPosition | null => {
    let position: CellPosition | null | undefined = from;
    const key = { key: 'Tab', shiftKey: isBackward, ctrlKey: false, metaKey: false };
    for (let i = 0; i < placed.length * 2; i++) {
      position = moveCell(position, key, { rowCount, columnCount: placed.length, pageRows: 1 });
      if (!position || position.row === HEADER_ROW) return null;
      if (!blockedReason(position.row, placed[position.column]!.column.name)) return position;
    }
    return null;
  };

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
    if (edit && active.row !== HEADER_ROW && !event.ctrlKey && !event.metaKey) {
      const isBoolean = column!.type === 'boolean';
      if (event.key === 'F2' || (event.key === ' ' && isBoolean)) {
        event.preventDefault();
        startEdit(active);
        return;
      }
      if (event.key === 'Delete') {
        event.preventDefault();
        const reason = blockedReason(active.row, column!.name);
        if (reason) announce(reason);
        else if (currentOf(active.row, column!.name) !== null) write(active.row, column!, null);
        return;
      }
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      select(null);
      return;
    }
    if (!edit && event.key === 'Enter' && active.row !== HEADER_ROW) {
      // リンクのあるセルでは、下へ移らずにリンクを開く
      const link = document.getElementById(cellId(gridId, active))?.querySelector('a');
      if (link) {
        event.preventDefault();
        link.click();
        return;
      }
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
    // 編集中は、入力欄で選んだ文字をコピーする
    if (!active || isEditing) return;
    const { column } = placed[active.column]!;
    const id = active.row === HEADER_ROW ? undefined : idOf(active.row);
    const change = id === undefined ? undefined : buffer?.rowOf(id)?.cells[column.name];
    const values = active.row === HEADER_ROW ? undefined : valuesOf(active.row);
    if (active.row !== HEADER_ROW && !values) return;
    event.preventDefault();
    event.clipboardData.setData(
      'text/plain',
      values ? textOf(change ? change.value : values[source.fields.indexOf(column.name)], column, labels) : column.label,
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
            extra={extra}
            valuesOf={valuesOf}
            idOf={idOf}
            buffer={buffer}
            editVersion={editVersion}
            optionLabels={labels}
            active={active}
            onSelect={(position) => {
              const isSame = active && active.row === position.row && active.column === position.column;
              // 選んだセルをもう一度押すと編集を始める
              if (isSame && edit && !isEditing) startEdit(position);
              else if (!isSame) select(position);
            }}
            editor={
              edit && active && active.row !== HEADER_ROW ? (
                <CellEditor
                  key={`${active.row}-${active.column}`}
                  column={placed[active.column]!.column}
                  editing={isEditing ? editing!.text : null}
                  description={(() => {
                    const { column } = placed[active.column]!;
                    const id = idOf(active.row);
                    const row = id === undefined ? undefined : buffer!.rowOf(id);
                    const text = textOf(currentOf(active.row, column.name), column, labels);
                    const state = describe(row?.kind, !!row?.cells[column.name], id === undefined ? undefined : buffer!.errorOf(id, column.name) ?? buffer!.errorOf(id));
                    return [text || '空', state].filter(Boolean).join('、');
                  })()}
                  options={optionLabels[placed[active.column]!.column.name]}
                  scroller={scroller}
                  onStart={(text) => startEdit(active, text)}
                  onCommit={commit}
                  onCancel={() => setEditing(null)}
                />
              ) : null
            }
          />
          {totals && <TotalsRow layout={layout} totals={totals} rowIndex={rowCount + 2} />}
        </div>
      </div>
      <Failure source={source} />
      {edit && (
        <div key={notice.count} role="status" className="visually-hidden">
          {notice.text}
        </div>
      )}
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
  /** 先頭に並べた、追加した行の数。 */
  extra: number;
  valuesOf: (row: number) => CellValue[] | undefined;
  idOf: (row: number) => RowId | undefined;
  buffer: EditBuffer | undefined;
  /** 控えが変わったら描き直す。 */
  editVersion: number;
  optionLabels: OptionLabels;
  active: CellPosition | null;
  onSelect: (position: CellPosition) => void;
  /** 選んだセルに重ねる入力欄。 */
  editor: React.ReactNode;
}

/** スクロールで描き直すのはここだけにする。 */
function Body(props: BodyProps) {
  const { gridId, scroller, bottom, layout, columns, source, rowCount, extra, valuesOf, idOf, buffer, optionLabels, active, onSelect, editor } = props;
  useSyncExternalStore(source.subscribe, source.getVersion);
  const [viewport, setViewport] = useState(EMPTY);

  useLayoutEffect(() => {
    if (!scroller) return;
    const measure = () => {
      const { scrollTop, scrollLeft, clientWidth, clientHeight } = scroller;
      const height = Math.max(0, clientHeight - HEADER_HEIGHT - bottom);
      const next = viewportOf(layout, rowCount, { top: scrollTop, left: scrollLeft, width: clientWidth, height });
      setViewport((current) => (isSame(current, next) ? current : next));
      source.setRange(
        Math.max(0, Math.floor(scrollTop / ROW_HEIGHT) - extra),
        Math.max(0, Math.floor((scrollTop + height) / ROW_HEIGHT) - extra),
      );
    };
    measure();
    scroller.addEventListener('scroll', measure, { passive: true });
    const observer = new ResizeObserver(measure);
    observer.observe(scroller);
    return () => {
      scroller.removeEventListener('scroll', measure);
      observer.disconnect();
    };
  }, [scroller, bottom, layout, rowCount, extra, source]);

  const valueIndexes = useMemo(
    () => new Map(columns.map((x) => [x.name, source.fields.indexOf(x.name)])),
    [columns, source],
  );
  const indexOfField = useCallback((name: string) => source.fields.indexOf(name), [source]);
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
  const row = (rowIndex: number, key: React.Key) => {
    const id = buffer ? idOf(rowIndex) : undefined;
    const isActiveRow = active?.row === rowIndex;
    return (
    <Row
      key={key}
      gridId={gridId}
      rowIndex={rowIndex}
      values={valuesOf(rowIndex)}
      edit={id === undefined ? undefined : buffer!.rowOf(id)}
      errors={id === undefined ? NO_ERRORS : buffer!.rowErrors(id)}
      editor={isActiveRow ? editor : null}
      layout={layout}
      firstColumn={firstColumn}
      lastColumn={lastColumn}
      valueIndexes={valueIndexes}
      indexOfField={indexOfField}
      optionLabels={optionLabels}
      activeColumn={isActiveRow ? active.column : null}
    />
    );
  };
  const isActiveHidden = active && active.row !== HEADER_ROW && (active.row < firstRow || active.row >= lastRow);
  return (
    <div
      className="grid-body"
      style={{ height: rowCount * ROW_HEIGHT }}
      onClick={handleClick}
      onMouseDown={(event) => {
        // 選んだセルを押しても、重ねた入力欄からフォーカスを外さない
        const target = event.target as Element;
        if (editor && target.closest('.grid-active') && !target.closest('.grid-editor')) event.preventDefault();
      }}
    >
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
  /** 列の名前から、行の値の番号。見せていない列も引ける。 */
  indexOfField: (name: string) => number;
  optionLabels: OptionLabels;
  /** この行で選んでいる列。 */
  activeColumn: number | null;
  /** 保存していない変更。 */
  edit: RowEdit | undefined;
  /** 列の名前ごとの問題。'' は行全体。 */
  errors: Readonly<Record<string, string>>;
  /** 選んだセルに重ねる入力欄。 */
  editor: React.ReactNode;
}

const Row = memo(function Row(props: RowProps) {
  const { gridId, rowIndex, values, layout, firstColumn, lastColumn, valueIndexes, optionLabels, activeColumn, edit, errors, editor, indexOfField } = props;
  const isActive = (x: PlacedColumn) => x.index === activeColumn;
  const cell = (x: PlacedColumn) => {
    const { column, index } = x;
    const change = edit?.cells[column.name];
    const text = textOf(change ? change.value : values?.[valueIndexes.get(column.name)!], column, optionLabels);
    const isNumber = column.type === 'number' && !optionLabels[column.name];
    const error = errors[column.name] ?? errors[''];
    const cellError = errors[column.name];
    // 変更の途中の値では開かない
    const href = column.link && values && !change ? hrefOf(column.link.url, (name) => values[indexOfField(name)]) : undefined;
    return (
      <div
        key={column.name}
        id={isActive(x) ? cellId(gridId, { row: rowIndex, column: index }) : undefined}
        className={`grid-cell${index === 0 ? ' grid-lead' : ''}${isNumber ? ' grid-number' : ''}${isActive(x) ? ' grid-active' : ''}${change && edit?.kind !== 'delete' ? ' grid-changed' : ''}${cellError ? ' grid-invalid' : ''}`}
        role="gridcell"
        aria-colindex={index + 1}
        aria-selected={isActive(x) || undefined}
        aria-description={describe(edit?.kind, !!change, error)}
        // 幅に収まらない値も、選べば全体を読める。問題があれば理由を出す
        title={error ?? (isActive(x) ? text : undefined)}
        style={placeOf(index)}
      >
        {href && text ? (
          // 一覧の中は矢印キーで動くため、Tab では止まらない。Enter で開く
          <a href={href} tabIndex={-1} draggable={false} {...(column.link!.newTab && { target: '_blank', rel: 'noopener noreferrer' })}>
            {text}
          </a>
        ) : (
          text
        )}
        {isActive(x) && editor}
      </div>
    );
  };
  // 読み込み中の行と、横に隠れた列でも、選んだセルだけは描く
  const pinned = values ? layout.pinned : layout.pinned.filter(isActive);
  const scrolling = layout.scrolling.filter((x, i) => isActive(x) || (values && i >= firstColumn && i < lastColumn));
  return (
    <div
      className={`grid-row${rowIndex % 2 === 1 ? ' grid-row-odd' : ''}${values ? '' : ' grid-loading'}${activeColumn === null ? '' : ' grid-row-active'}${edit ? ` grid-row-${edit.kind}` : ''}${errors[''] ? ' grid-row-invalid' : ''}`}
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
