import { useCallback, useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent, type PointerEvent, type ReactNode } from 'react';
import type { GanttInfo, SearchColumn } from '../features/search/types';
import type { EditBuffer } from '../grid/edit/EditBuffer';
import { HEADER_HEIGHT, ROW_HEIGHT } from '../grid/layout';
import type { RowReader } from '../grid/rowReader';
import { DAY_WIDTH, isWeekend, shiftDate, textOfDay, ticksOf, type Day, type GanttRange } from './dates';
import './gantt.css';
import { itemId, Rows, type DragPreview } from './GanttRows';
import { columnsOf, daysOf, itemCountOf, nameOf, stateText, textOfMonthDay } from './items';
import type { GanttUnit } from './types';
import { blockedReason, dragged, type DragPart, type GanttEditProps } from './useGanttDrag';

export { textOfMonthDay } from './items';

export interface GanttProps {
  gantt: GanttInfo;
  /** 型とラベル。 */
  columns: SearchColumn[];
  reader: RowReader;
  /** 一覧の縦にスクロールする要素。 */
  scroller: HTMLDivElement | null;
  /** null の間は、期間を計算している。 */
  range: GanttRange | null;
  unit: GanttUnit;
  today: Day;
  /** 一覧の合計の行の高さ（なければ 0）。 */
  bottom: number;
  /** 変更した行に印を付けるための控え。 */
  buffer?: EditBuffer;
  /** 編集中だけある。なければ参照のみ。 */
  edit?: GanttEditProps;
  /** 編集を始められる人か。false なら、線を押しても編集の案内をしない。 */
  canStartEditing?: boolean;
  /** 変わるたびに、今日が中央に来るよう横に動かす。 */
  todayRequest?: number;
  /** 期間を計算できなかったときに、計算し直す。 */
  onRetry?: () => void;
  isFailed?: boolean;
}

/** 一覧の縦の位置。一覧のスクロールに合わせて読み直す。 */
interface Vertical {
  top: number;
  height: number;
}

/** ガントの横の位置。 */
interface Horizontal {
  left: number;
  width: number;
}

interface Position {
  row: number;
  item: number;
}

interface DragState extends DragPreview {
  x: number;
  left: number;
}

/** 見出しの上段のラベル（「2026年12月」）の幅。 */
const UPPER_LABEL_WIDTH = 76;

/** 参照のみのときに、左右キーで横に動かす量。 */
const SCROLL_STEP = 100;

/** 上下キーで、線のある行を探す数の上限。 */
const MAX_ROW_SEARCH = 500;

/** 一覧の右側に出すガント。縦のスクロールバーは持たず、一覧の位置に合わせて同じ行を同じ高さに描く。 */
export function GanttPane(props: GanttProps) {
  const { gantt, columns, reader, scroller, range, unit, today, bottom, buffer, edit, canStartEditing = true, todayRequest, onRetry, isFailed } = props;
  const baseId = useId();
  const root = useRef<HTMLDivElement>(null);
  const [own, setOwn] = useState<HTMLDivElement | null>(null);
  const [vertical, setVertical] = useState<Vertical>({ top: 0, height: 0 });
  const [horizontal, setHorizontal] = useState<Horizontal>({ left: 0, width: 0 });
  const [active, setActive] = useState<Position | null>(null);
  const [drag, setDrag] = useState<DragState | null>(null);
  const dragRef = useRef<DragState | null>(null);
  const [notice, setNotice] = useState({ text: '', count: 0 });
  const dayWidth = DAY_WIDTH[unit];
  const announce = (text: string) => setNotice((x) => ({ text, count: x.count + 1 }));

  // 一覧の縦の位置を読む
  useLayoutEffect(() => {
    if (!scroller) return;
    const measure = () => {
      const next = { top: scroller.scrollTop, height: Math.max(0, scroller.clientHeight - HEADER_HEIGHT - bottom) };
      setVertical((current) => (current.top === next.top && current.height === next.height ? current : next));
    };
    measure();
    scroller.addEventListener('scroll', measure, { passive: true });
    const observer = new ResizeObserver(measure);
    observer.observe(scroller);
    return () => {
      scroller.removeEventListener('scroll', measure);
      observer.disconnect();
    };
  }, [scroller, bottom]);

  // ガントの横の位置を読む
  useLayoutEffect(() => {
    if (!own) return;
    const measure = () => {
      const next = { left: own.scrollLeft, width: own.clientWidth };
      setHorizontal((current) => (current.left === next.left && current.width === next.width ? current : next));
    };
    measure();
    own.addEventListener('scroll', measure, { passive: true });
    const observer = new ResizeObserver(measure);
    observer.observe(own);
    return () => {
      own.removeEventListener('scroll', measure);
      observer.disconnect();
    };
  }, [own]);

  // ホイールの縦の量は一覧へ渡す。横（Shift と横のホイール）はガントだけで動かす
  useEffect(() => {
    const element = root.current;
    if (!element || !scroller) return;
    const onWheel = (event: WheelEvent) => {
      if (event.shiftKey || Math.abs(event.deltaY) <= Math.abs(event.deltaX)) return;
      event.preventDefault();
      const scale = event.deltaMode === 1 ? ROW_HEIGHT : event.deltaMode === 2 ? scroller.clientHeight : 1;
      scroller.scrollTop += event.deltaY * scale;
    };
    element.addEventListener('wheel', onWheel, { passive: false });
    return () => element.removeEventListener('wheel', onWheel);
  }, [scroller]);

  const scrollLeftTo = (left: number) => {
    if (!own) return;
    own.scrollLeft = Math.max(0, left);
    setHorizontal({ left: own.scrollLeft, width: own.clientWidth });
  };

  // 単位を変えても、真ん中に見えていた日を真ん中に残す
  const center = useRef<Day | null>(null);
  const centerOn = (day: Day) => {
    if (own && range) scrollLeftTo((day - range.start + 0.5) * dayWidth - own.clientWidth / 2);
  };
  useLayoutEffect(() => {
    if (range) centerOn(center.current ?? today);
  }, [own, range === null, unit]); // eslint-disable-line react-hooks/exhaustive-deps
  useLayoutEffect(() => {
    if (todayRequest) centerOn(today);
  }, [todayRequest]); // eslint-disable-line react-hooks/exhaustive-deps
  // 表示期間が前に広がったら（線を前へ動かしたときなど）、見えている日が動かないよう横の位置を足す
  const previousStart = useRef<{ start: Day; dayWidth: number } | null>(null);
  useLayoutEffect(() => {
    const previous = previousStart.current;
    previousStart.current = range ? { start: range.start, dayWidth } : null;
    if (!own || !range || !previous || previous.dayWidth !== dayWidth || previous.start === range.start) return;
    scrollLeftTo(own.scrollLeft + (previous.start - range.start) * dayWidth);
  }, [range?.start, dayWidth]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (range && horizontal.width > 0) center.current = range.start + (horizontal.left + horizontal.width / 2) / dayWidth - 0.5;
  }, [horizontal, range, dayWidth]);

  const labelOf = useCallback((name: string) => columns.find((x) => x.name === name)?.label ?? name, [columns]);
  const valueOfRow = (row: number) => (name: string) => reader.valueOf(row, name) ?? null;
  const itemDays = (row: number, item: number) => (reader.isLoaded(row) ? daysOf(gantt, item, valueOfRow(row)) : null);
  const drawableItems = (row: number) =>
    Array.from({ length: itemCountOf(gantt) }, (_, item) => item).filter((item) => itemDays(row, item) !== null);

  /** 今の値での読み上げの名前。 */
  const nameAt = (row: number, item: number) => {
    const days = itemDays(row, item);
    if (!days) return '';
    const id = reader.idOf(row);
    const rowEdit = id === undefined ? undefined : buffer?.rowOf(id);
    const isChanged = rowEdit?.kind === 'insert' || columnsOf(gantt, item, 'move').some((x) => rowEdit?.cells[x]);
    return nameOf(gantt, item, days, valueOfRow(row), labelOf, today, stateText(isChanged, rowEdit?.kind === 'delete'));
  };

  /** 選んだ線が見えるように、一覧とガントを動かす。 */
  const reveal = ({ row, item }: Position) => {
    if (scroller) {
      const top = row * ROW_HEIGHT;
      if (top < scroller.scrollTop) scroller.scrollTop = top;
      else if (top + ROW_HEIGHT > scroller.scrollTop + vertical.height) scroller.scrollTop = top + ROW_HEIGHT - vertical.height;
    }
    const days = itemDays(row, item);
    if (own && range && days) {
      const left = (Math.min(days.start, days.end) - range.start) * dayWidth;
      const right = (Math.max(days.start, days.end) - range.start + 1) * dayWidth;
      if (left < own.scrollLeft) scrollLeftTo(left - 20);
      else if (right > own.scrollLeft + own.clientWidth) scrollLeftTo(right - own.clientWidth + 20);
    }
  };

  const select = (position: Position) => {
    setActive(position);
    reveal(position);
  };

  /** 日付を動かして控えに書く。動かせなければ理由を読み上げる。 */
  const move = ({ row, item }: Position, part: DragPart, delta: number) => {
    const reason = blockedReason(part, columnsOf(gantt, item, part), row, reader, edit, canStartEditing);
    if (reason) {
      announce(reason);
      return;
    }
    const days = itemDays(row, item);
    if (!days || delta === 0) return;
    const next = dragged(part, days.start, days.end, delta);
    const bar = gantt.bars[item];
    const targets: [string, Day, Day][] = bar
      ? [
          [bar.start, days.start, next.start],
          [bar.end, days.end, next.end],
        ]
      : [[gantt.milestones[item - gantt.bars.length]!.date, days.start, next.start]];
    for (const [name, before, after] of targets) {
      const current = reader.valueOf(row, name);
      if (after === before || !current) continue;
      // 日時の列は、時刻と時差を保ったまま日付だけを動かす。日付の列は、DB が時刻付きの文字で返しても（SQL Server の date）日付だけにする
      const type = columns.find((x) => x.name === name)?.type ?? 'date';
      const value = type === 'dateTime' ? shiftDate(current, after - before) : textOfDay(after);
      reader.write(row, name, type, value, edit!.validation[name]);
    }
    announce(nameAt(row, item));
    reveal({ row, item });
  };

  const handleKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && dragRef.current) {
      event.preventDefault();
      dragRef.current = null;
      setDrag(null);
      return;
    }
    if (!['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(event.key)) return;
    event.preventDefault();
    const step = event.key === 'ArrowUp' || event.key === 'ArrowLeft' ? -1 : 1;
    // 参照のみの左右キーは、線を選んでいなくても横に動かす
    if (!edit && !event.altKey && (event.key === 'ArrowLeft' || event.key === 'ArrowRight')) {
      if (own) scrollLeftTo(own.scrollLeft + step * SCROLL_STEP);
      return;
    }
    const current = active ?? firstVisible();
    if (!current) return;
    if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
      for (let row = current.row + step, n = 0; row >= 0 && row < reader.count && n < MAX_ROW_SEARCH; row += step, n++) {
        const items = drawableItems(row);
        if (items.length === 0) continue;
        select({ row, item: items.includes(current.item) ? current.item : items[0]! });
        return;
      }
      return;
    }
    if (event.altKey) {
      const items = drawableItems(current.row);
      const next = items[items.indexOf(current.item) + step];
      if (next !== undefined) select({ row: current.row, item: next });
      return;
    }
    if (!edit) return;
    setActive(current);
    move(current, event.shiftKey && current.item < gantt.bars.length ? 'end' : 'move', step);
  };

  /** 見えている行で、最初に線のあるところ。 */
  const firstVisible = (): Position | null => {
    const first = Math.floor(vertical.top / ROW_HEIGHT);
    const last = Math.min(reader.count, Math.ceil((vertical.top + vertical.height) / ROW_HEIGHT));
    for (let row = first; row < last; row++) {
      const items = drawableItems(row);
      if (items.length > 0) return { row, item: items[0]! };
    }
    return null;
  };

  const deltaOf = (state: DragState, clientX: number) =>
    Math.round((clientX - state.x + (own?.scrollLeft ?? 0) - state.left) / dayWidth);

  const handlePointerDown = (event: PointerEvent) => {
    if (event.button !== 0) return;
    const target = (event.target as Element).closest<HTMLElement>('[data-item]');
    if (!target) return;
    const position = { row: Number(target.dataset.row), item: Number(target.dataset.item) };
    const handle = (event.target as Element).closest('.gantt-handle-start, .gantt-handle-end');
    const part: DragPart = handle?.classList.contains('gantt-handle-start') ? 'start' : handle ? 'end' : 'move';
    setActive(position);
    const reason = blockedReason(part, columnsOf(gantt, position.item, part), position.row, reader, edit, canStartEditing);
    if (reason) {
      announce(reason);
      return;
    }
    event.preventDefault();
    root.current?.focus({ preventScroll: true });
    // 行が画面の外へ出ても、離すまで受け取る
    root.current?.setPointerCapture(event.pointerId);
    const state = { ...position, part, delta: 0, x: event.clientX, left: own?.scrollLeft ?? 0 };
    dragRef.current = state;
    setDrag(state);
  };

  const handlePointerMove = (event: PointerEvent) => {
    const state = dragRef.current;
    if (!state) return;
    const delta = deltaOf(state, event.clientX);
    if (delta === state.delta) return;
    dragRef.current = { ...state, delta };
    setDrag(dragRef.current);
  };

  const handlePointerUp = (event: PointerEvent) => {
    const state = dragRef.current;
    if (!state) return;
    dragRef.current = null;
    setDrag(null);
    if (root.current?.hasPointerCapture?.(event.pointerId)) root.current.releasePointerCapture(event.pointerId);
    const delta = deltaOf(state, event.clientX);
    if (delta !== 0) move(state, state.part, delta);
  };

  const from = range ? range.start + horizontal.left / dayWidth : 0;
  const to = range ? from + horizontal.width / dayWidth : 0;
  const activeExists = active && itemDays(active.row, active.item) !== null;

  return (
    <div
      ref={root}
      className={`gantt${drag ? ' gantt-is-dragging' : ''}`}
      role="group"
      aria-label="ガントチャート"
      aria-roledescription="ガントチャート"
      aria-activedescendant={activeExists ? itemId(baseId, active.row, active.item) : undefined}
      tabIndex={0}
      onFocus={(event) => {
        if (event.target === event.currentTarget && !active) {
          const first = firstVisible();
          if (first) setActive(first);
        }
      }}
      onKeyDown={handleKeyDown}
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={handlePointerUp}
      onPointerCancel={() => {
        dragRef.current = null;
        setDrag(null);
      }}
    >
      <div ref={setOwn} className="gantt-scroller">
        {range ? (
          <div className="gantt-canvas" style={{ width: (range.end - range.start + 1) * dayWidth }}>
            <Header range={range} unit={unit} from={from} to={to} dayWidth={dayWidth} />
            <div className="gantt-body" style={{ top: HEADER_HEIGHT, bottom }}>
              {unit !== 'month' && <Weekends range={range} from={from} to={to} dayWidth={dayWidth} />}
              <div className="gantt-rows" style={{ transform: `translateY(${-vertical.top}px)` }}>
                <Rows
                  baseId={baseId}
                  gantt={gantt}
                  reader={reader}
                  buffer={buffer}
                  edit={edit}
                  range={range}
                  dayWidth={dayWidth}
                  today={today}
                  top={vertical.top}
                  height={vertical.height}
                  columns={columns}
                  active={activeExists ? active : null}
                  preview={drag}
                />
              </div>
              {today >= range.start && today <= range.end && (
                <div
                  className="gantt-today"
                  role="img"
                  aria-label={`今日 ${textOfMonthDay(today, today)}`}
                  style={{ left: (today - range.start + 0.5) * dayWidth }}
                />
              )}
            </div>
            {bottom > 0 && <div className="gantt-footer" style={{ height: bottom }} />}
          </div>
        ) : (
          <div className="gantt-pending">
            {isFailed ? (
              <p>
                期間を計算できませんでした
                <button type="button" className="btn" onClick={onRetry}>
                  再計算
                </button>
              </p>
            ) : (
              <p>期間を計算しています…</p>
            )}
          </div>
        )}
      </div>
      {/* 同じ文を続けて読ませるため、数が変わるたびに作り直す */}
      <div className="visually-hidden" role="status" data-testid="gantt-status" key={notice.count}>
        {notice.text}
      </div>
    </div>
  );
}

function Header({ range, unit, from, to, dayWidth }: { range: GanttRange; unit: GanttUnit; from: number; to: number; dayWidth: number }) {
  const ticks = ticksOf(range, unit, from, to);
  const leftOf = (day: Day) => (day - range.start) * dayWidth;
  // 見えている端の月（年）は、次の目盛りと重なるなら出さない
  const upper = ticks.upper.filter((x, i, all) => i > 0 || all.length === 1 || leftOf(all[1]!.day) - leftOf(x.day) >= UPPER_LABEL_WIDTH);
  return (
    <div className="gantt-header" aria-hidden="true">
      {upper.map((x) => (
        <span key={`u${x.day}`} className="gantt-tick-upper" style={{ left: leftOf(x.day) }}>
          {x.label}
        </span>
      ))}
      {ticks.lower.map((x) => (
        <span
          key={`l${x.day}`}
          className={`gantt-tick-lower${unit === 'day' && isWeekend(x.day) ? ' gantt-tick-weekend' : ''}`}
          style={{ left: leftOf(x.day), width: unit === 'day' ? dayWidth : undefined }}
        >
          {x.label}
        </span>
      ))}
    </div>
  );
}

/** 見えている範囲の土日の背景。土曜と日曜を 1 つにまとめる。 */
function Weekends({ range, from, to, dayWidth }: { range: GanttRange; from: number; to: number; dayWidth: number }) {
  const stripes: ReactNode[] = [];
  const lo = Math.max(range.start, Math.floor(from) - 1);
  const hi = Math.min(range.end, Math.ceil(to));
  for (let day = lo; day <= hi; day++) {
    if (!isWeekend(day) || (day > lo && isWeekend(day - 1))) continue;
    const length = isWeekend(day + 1) && day + 1 <= range.end ? 2 : 1;
    stripes.push(<div key={day} className="gantt-weekend" style={{ left: (day - range.start) * dayWidth, width: length * dayWidth }} />);
  }
  return <>{stripes}</>;
}
