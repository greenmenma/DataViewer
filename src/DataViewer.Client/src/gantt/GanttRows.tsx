import { memo, useMemo, type ReactNode } from 'react';
import type { GanttInfo, SearchColumn } from '../features/search/types';
import { formatCell } from '../grid/cells';
import type { EditBuffer, RowEdit } from '../grid/edit/EditBuffer';
import { ROW_HEIGHT } from '../grid/layout';
import type { RowReader } from '../grid/rowReader';
import { colorOf } from './colors';
import { columnsOfGantt } from './columns';
import type { Day, GanttRange } from './dates';
import { columnsOf, daysOf, itemCountOf, nameOf, stateText } from './items';
import { blockedReason, dragged, type DragPart, type GanttEditProps } from './useGanttDrag';

/** 線の中にラベルを入れるのに必要な、線の高さ。 */
const MIN_LABEL_HEIGHT = 14;

/** 線のラベルの、おおよその幅。全角は 12px、半角は 7px として数える。 */
const textWidthOf = (text: string) => [...text].reduce((sum, x) => sum + (x.charCodeAt(0) > 0xff ? 12 : 7), 0);

const NO_ERRORS: Readonly<Record<string, string>> = {};

/** ドラッグ中の線。離すまでは、この線の位置だけを描き直す。 */
export interface DragPreview {
  row: number;
  item: number;
  part: DragPart;
  delta: number;
}

export const itemId = (baseId: string, row: number, item: number) => `${baseId}-${row}-${item}`;

interface RowsProps {
  baseId: string;
  gantt: GanttInfo;
  reader: RowReader;
  buffer: EditBuffer | undefined;
  edit: GanttEditProps | undefined;
  range: GanttRange;
  dayWidth: number;
  today: Day;
  top: number;
  height: number;
  /** 型、表示名、書式。参照が変わらなければ、行を描き直さない。 */
  columns: SearchColumn[];
  active: { row: number; item: number } | null;
  preview: DragPreview | null;
}

/** 見えている行だけを描く。選んでいる行は、見えていなくても残す（読み上げの対象をなくさない）。 */
export function Rows(props: RowsProps) {
  const { baseId, gantt, reader, buffer, edit, range, dayWidth, today, top, height, columns, active, preview } = props;
  const names = useMemo(() => columnsOfGantt(gantt), [gantt]);
  const first = Math.max(0, Math.floor(top / ROW_HEIGHT));
  const last = Math.min(reader.count, Math.ceil((top + height) / ROW_HEIGHT) + 1);
  const indexes = Array.from({ length: Math.max(0, last - first) }, (_, i) => first + i);
  if (active && (active.row < first || active.row >= last)) indexes.push(active.row);
  const rows: ReactNode[] = [];
  for (const row of indexes) {
    if (!reader.isLoaded(row)) continue;
    const id = reader.idOf(row);
    // 動かせる部分を、線ごとに「m（移動）s（開始）e（終了）」の文字で渡す
    const writable = Array.from({ length: itemCountOf(gantt) }, (_, item) =>
      (['move', 'start', 'end'] as const)
        .filter((part) => (item < gantt.bars.length || part === 'move') && !blockedReason(part, columnsOf(gantt, item, part), row, reader, edit))
        .map((x) => x[0])
        .join(''),
    ).join('|');
    rows.push(
      <GanttRow
        key={row}
        baseId={baseId}
        row={row}
        values={JSON.stringify(Object.fromEntries(names.map((x) => [x, reader.valueOf(row, x) ?? null])))}
        edit={id === undefined ? undefined : buffer?.rowOf(id)}
        errors={id === undefined || !buffer ? NO_ERRORS : buffer.rowErrors(id)}
        writable={writable}
        activeItem={active?.row === row ? active.item : null}
        preview={preview?.row === row ? preview : null}
        gantt={gantt}
        range={range}
        dayWidth={dayWidth}
        today={today}
        columns={columns}
      />,
    );
  }
  return <>{rows}</>;
}

interface GanttRowProps {
  baseId: string;
  row: number;
  /** 列の名前から値への対応を JSON にしたもの。同じ値なら描き直さない。 */
  values: string;
  edit: RowEdit | undefined;
  errors: Readonly<Record<string, string>>;
  writable: string;
  activeItem: number | null;
  preview: DragPreview | null;
  gantt: GanttInfo;
  range: GanttRange;
  dayWidth: number;
  today: Day;
  columns: SearchColumn[];
}

const GanttRow = memo(function GanttRow(props: GanttRowProps) {
  const { baseId, row, values, edit, errors, writable, activeItem, preview, gantt, range, dayWidth, today, columns } = props;
  const columnOf = (name: string) => columns.find((x) => x.name === name);
  const labelOf = (name: string) => columnOf(name)?.label ?? name;
  const isNumber = (name: string) => columnOf(name)?.type === 'number';
  const textOf = (name: string) => {
    const value = valueOf(name);
    const column = columnOf(name);
    return column ? formatCell(value, column) : (value ?? '');
  };
  const parsed = JSON.parse(values) as Record<string, string | null>;
  const valueOf = (name: string) => parsed[name] ?? null;
  const lanes = Math.max(1, gantt.bars.length);
  const laneHeight = (ROW_HEIGHT - 6) / lanes;
  const flags = writable.split('|');
  const isDeleted = edit?.kind === 'delete';
  const items: ReactNode[] = [];
  for (let item = 0; item < itemCountOf(gantt); item++) {
    const base = daysOf(gantt, item, valueOf);
    if (!base) continue;
    const days = preview?.item === item ? { ...base, ...dragged(preview.part, base.start, base.end, preview.delta) } : base;
    const columns = columnsOf(gantt, item, 'move');
    const isChanged = edit?.kind === 'insert' || columns.some((x) => edit?.cells[x]);
    const isInvalid = columns.some((x) => errors[x]);
    const name = nameOf(gantt, item, days, valueOf, labelOf, today, stateText(isChanged, isDeleted));
    const className = [
      isChanged && 'gantt-changed',
      isDeleted && 'gantt-deleted',
      isInvalid && 'gantt-invalid',
      activeItem === item && 'gantt-active',
      preview?.item === item && 'gantt-dragging',
      flags[item]!.includes('m') && 'gantt-movable',
    ]
      .filter(Boolean)
      .join(' ');
    const common = { id: itemId(baseId, row, item), name, className, item, row };
    const bar = gantt.bars[item];
    // 表示期間の外は端で切る
    const clip = (day: Day) => Math.min(Math.max(day, range.start), range.end);
    if (bar) {
      const lane = item;
      // 終了日が開始日より前なら、開始日の 1 日分を描く
      const isReversed = days.end < days.start;
      const from = clip(days.start);
      const to = clip(isReversed ? days.start : days.end);
      items.push(
        <Bar
          key={item}
          {...common}
          top={3 + lane * laneHeight}
          height={laneHeight - (lanes > 1 ? 1 : 0)}
          left={(from - range.start) * dayWidth}
          width={(to - from + 1) * dayWidth}
          isReversed={isReversed}
          color={colorOf(bar.color, bar.colorRules, valueOf, isNumber)}
          label={bar.label ? textOf(bar.label) : ''}
          canStart={flags[item]!.includes('s') && !isReversed}
          canEnd={flags[item]!.includes('e')}
        />,
      );
    } else {
      const milestone = gantt.milestones[item - gantt.bars.length]!;
      items.push(
        <div
          key={item}
          id={common.id}
          className={`gantt-milestone gantt-${milestone.shape} ${className}`}
          role="img"
          aria-label={name}
          data-row={row}
          data-item={item}
          data-color={colorOf(milestone.color, milestone.colorRules, valueOf, isNumber)}
          style={{ left: (clip(days.start) - range.start + 0.5) * dayWidth }}
        />,
      );
    }
  }
  return (
    <div className="gantt-row" style={{ transform: `translateY(${row * ROW_HEIGHT}px)` }}>
      {items}
    </div>
  );
});

interface BarProps {
  id: string;
  row: number;
  item: number;
  name: string;
  className: string;
  top: number;
  height: number;
  left: number;
  width: number;
  isReversed: boolean;
  color: string;
  label: string;
  canStart: boolean;
  canEnd: boolean;
}

function Bar({ id, row, item, name, className, top, height, left, width, isReversed, color, label, canStart, canEnd }: BarProps) {
  const showsLabel = label !== '' && height >= MIN_LABEL_HEIGHT;
  const isInside = textWidthOf(label) <= width - 8;
  return (
    <>
      <div
        id={id}
        className={`gantt-bar${isReversed ? ' gantt-reversed' : ''} ${className}`}
        role="img"
        aria-label={name}
        data-row={row}
        data-item={item}
        data-color={color}
        style={{ left, width, top, height }}
      >
        {showsLabel && isInside && <span className="gantt-label">{label}</span>}
        {canStart && <span className="gantt-handle-start" />}
        {canEnd && <span className="gantt-handle-end" />}
      </div>
      {showsLabel && !isInside && (
        <span className="gantt-label gantt-label-outside" aria-hidden="true" style={{ left: left + width + 4, top, height, lineHeight: `${height}px` }}>
          {label}
        </span>
      )}
    </>
  );
}
