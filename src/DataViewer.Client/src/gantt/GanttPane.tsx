import { memo, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import type { GanttInfo, SearchColumn } from '../features/search/types';
import type { EditBuffer, RowEdit } from '../grid/edit/EditBuffer';
import { HEADER_HEIGHT, ROW_HEIGHT } from '../grid/layout';
import type { RowReader } from '../grid/rowReader';
import { colorOf } from './colors';
import { columnsOfGantt } from './columns';
import { DAY_WIDTH, dayOf, isWeekend, textOfDay, ticksOf, type Day, type GanttRange } from './dates';
import './gantt.css';
import type { GanttBar, GanttColor, GanttMilestone, GanttUnit } from './types';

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

/** 線のラベルの、おおよその幅。全角は 12px、半角は 7px として数える。 */
const textWidthOf = (text: string) => [...text].reduce((sum, x) => sum + (x.charCodeAt(0) > 0xff ? 12 : 7), 0);

/** 見出しの上段のラベル（「2026年12月」）の幅。 */
const UPPER_LABEL_WIDTH = 76;

/** 線の中にラベルを入れるのに必要な、線の高さ。 */
const MIN_LABEL_HEIGHT = 14;

/** 一覧の右側に出すガント。縦のスクロールバーは持たず、一覧の位置に合わせて同じ行を同じ高さに描く。 */
export function GanttPane(props: GanttProps) {
  const { gantt, columns, reader, scroller, range, unit, today, bottom, buffer, todayRequest, onRetry, isFailed } = props;
  const root = useRef<HTMLDivElement>(null);
  const [own, setOwn] = useState<HTMLDivElement | null>(null);
  const [vertical, setVertical] = useState<Vertical>({ top: 0, height: 0 });
  const [horizontal, setHorizontal] = useState<Horizontal>({ left: 0, width: 0 });
  const dayWidth = DAY_WIDTH[unit];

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

  // 単位を変えても、真ん中に見えていた日を真ん中に残す
  const center = useRef<Day | null>(null);
  const centerOn = (day: Day) => {
    if (!own || !range) return;
    own.scrollLeft = Math.max(0, (day - range.start + 0.5) * dayWidth - own.clientWidth / 2);
    setHorizontal({ left: own.scrollLeft, width: own.clientWidth });
  };
  useLayoutEffect(() => {
    if (range) centerOn(center.current ?? today);
  }, [own, range === null, unit]); // eslint-disable-line react-hooks/exhaustive-deps
  useLayoutEffect(() => {
    if (todayRequest) centerOn(today);
  }, [todayRequest]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (range && horizontal.width > 0) center.current = range.start + (horizontal.left + horizontal.width / 2) / dayWidth - 0.5;
  }, [horizontal, range, dayWidth]);

  const from = range ? range.start + horizontal.left / dayWidth : 0;
  const to = range ? from + horizontal.width / dayWidth : 0;
  const labelOf = (name: string) => columns.find((x) => x.name === name)?.label ?? name;

  return (
    <div ref={root} className="gantt" role="group" aria-label="ガントチャート">
      <div ref={setOwn} className="gantt-scroller">
        {range ? (
          <div className="gantt-canvas" style={{ width: (range.end - range.start + 1) * dayWidth }}>
            <Header range={range} unit={unit} from={from} to={to} dayWidth={dayWidth} />
            <div className="gantt-body" style={{ top: HEADER_HEIGHT, bottom }}>
              {unit !== 'month' && <Weekends range={range} from={from} to={to} dayWidth={dayWidth} />}
              <div className="gantt-rows" style={{ transform: `translateY(${-vertical.top}px)` }}>
                <Rows
                  gantt={gantt}
                  reader={reader}
                  buffer={buffer}
                  range={range}
                  dayWidth={dayWidth}
                  today={today}
                  top={vertical.top}
                  height={vertical.height}
                  labelOf={labelOf}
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
    </div>
  );
}

/** 「12月7日」。今日と年が違えば年も付ける。 */
export function textOfMonthDay(day: Day, today: Day): string {
  const [y, m, d] = textOfDay(day).split('-').map(Number) as [number, number, number];
  const prefix = textOfDay(today).slice(0, 4) === String(y) ? '' : `${y}年`;
  return `${prefix}${m}月${d}日`;
}

function Header({ range, unit, from, to, dayWidth }: { range: GanttRange; unit: GanttUnit; from: number; to: number; dayWidth: number }) {
  const ticks = ticksOf(range, unit, from, to);
  const leftOf = (day: Day) => (day - range.start) * dayWidth;
  // 見えている端の月（年）は、次の目盛りと重なるなら出さない
  const upper = ticks.upper.filter((x, i, all) => i > 0 || all.length === 1 || leftOf(all[1]!.day) - leftOf(x.day) >= UPPER_LABEL_WIDTH);
  const { lower } = ticks;
  return (
    <div className="gantt-header" aria-hidden="true">
      {upper.map((x) => (
        <span key={`u${x.day}`} className="gantt-tick-upper" style={{ left: leftOf(x.day) }}>
          {x.label}
        </span>
      ))}
      {lower.map((x) => (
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

interface RowsProps {
  gantt: GanttInfo;
  reader: RowReader;
  buffer: EditBuffer | undefined;
  range: GanttRange;
  dayWidth: number;
  today: Day;
  top: number;
  height: number;
  labelOf: (name: string) => string;
}

/** 見えている行だけを描く。 */
function Rows({ gantt, reader, buffer, range, dayWidth, today, top, height, labelOf }: RowsProps) {
  const first = Math.max(0, Math.floor(top / ROW_HEIGHT));
  const last = Math.min(reader.count, Math.ceil((top + height) / ROW_HEIGHT) + 1);
  const names = useMemo(() => columnsOfGantt(gantt), [gantt]);
  const rows: ReactNode[] = [];
  for (let row = first; row < last; row++) {
    if (!reader.isLoaded(row)) continue;
    const id = reader.idOf(row);
    const edit = id === undefined ? undefined : buffer?.rowOf(id);
    rows.push(
      <GanttRow
        key={row}
        row={row}
        values={valuesOf(reader, row, names)}
        edit={edit}
        gantt={gantt}
        range={range}
        dayWidth={dayWidth}
        today={today}
        labelOf={labelOf}
      />,
    );
  }
  return <>{rows}</>;
}

/** 行の描画に使う列の値。同じ値なら描き直さないよう、文字にまとめて比べる。 */
function valuesOf(reader: RowReader, row: number, names: string[]): string {
  return JSON.stringify(Object.fromEntries(names.map((x) => [x, reader.valueOf(row, x) ?? null])));
}

interface GanttRowProps {
  row: number;
  /** 列の名前から値への対応を JSON にしたもの。 */
  values: string;
  edit: RowEdit | undefined;
  gantt: GanttInfo;
  range: GanttRange;
  dayWidth: number;
  today: Day;
  labelOf: (name: string) => string;
}

const GanttRow = memo(function GanttRow({ row, values, edit, gantt, range, dayWidth, today, labelOf }: GanttRowProps) {
  const parsed = JSON.parse(values) as Record<string, string | null>;
  const valueOf = (name: string) => parsed[name] ?? null;
  const lanes = Math.max(1, gantt.bars.length);
  const laneHeight = (ROW_HEIGHT - 6) / lanes;
  const isChanged = (names: string[]) => edit?.kind === 'insert' || names.some((x) => edit?.cells[x]);
  const isDeleted = edit?.kind === 'delete';
  const text = (day: Day) => textOfMonthDay(day, today);
  return (
    <div className="gantt-row" style={{ transform: `translateY(${row * ROW_HEIGHT}px)` }}>
      {gantt.bars.map((bar, lane) => (
        <Bar
          key={`b${lane}`}
          bar={bar}
          index={lane}
          top={3 + lane * laneHeight}
          height={laneHeight - (lanes > 1 ? 1 : 0)}
          range={range}
          dayWidth={dayWidth}
          valueOf={valueOf}
          labelOf={labelOf}
          text={text}
          isChanged={isChanged([bar.start, bar.end])}
          isDeleted={isDeleted}
        />
      ))}
      {gantt.milestones.map((milestone, i) => (
        <Milestone
          key={`m${i}`}
          milestone={milestone}
          range={range}
          dayWidth={dayWidth}
          valueOf={valueOf}
          labelOf={labelOf}
          text={text}
          isChanged={isChanged([milestone.date])}
          isDeleted={isDeleted}
        />
      ))}
    </div>
  );
});

interface ItemProps {
  range: GanttRange;
  dayWidth: number;
  valueOf: (name: string) => string | null;
  labelOf: (name: string) => string;
  text: (day: Day) => string;
  isChanged: boolean;
  isDeleted: boolean;
}

const stateText = (isChanged: boolean, isDeleted: boolean) => (isDeleted ? '（削除する）' : isChanged ? '（変更あり）' : '');

function Bar({ bar, index, top, height, range, dayWidth, valueOf, labelOf, text, isChanged, isDeleted }: ItemProps & {
  bar: GanttBar;
  index: number;
  top: number;
  height: number;
}) {
  const start = dayOf(valueOf(bar.start));
  const end = dayOf(valueOf(bar.end));
  if (start === null || end === null) return null;
  const isReversed = end < start;
  const [lo, hi] = isReversed ? [end, start] : [start, end];
  const left = (lo - range.start) * dayWidth;
  const width = (hi - lo + 1) * dayWidth;
  const label = bar.label ? (valueOf(bar.label) ?? '') : '';
  const name = [
    bar.label ? `${labelOf(bar.label)} ${label}` : `線 ${index + 1}`,
    `${text(start)}から${text(end)}${isReversed ? '（終了が開始より前）' : ''}${stateText(isChanged, isDeleted)}`,
  ].join(' ');
  const color: GanttColor = colorOf(bar.color, bar.colorRules, valueOf);
  const showsLabel = label !== '' && height >= MIN_LABEL_HEIGHT;
  const isInside = textWidthOf(label) <= width - 8;
  return (
    <>
      <div
        className={`gantt-bar${isReversed ? ' gantt-reversed' : ''}${isChanged ? ' gantt-changed' : ''}${isDeleted ? ' gantt-deleted' : ''}`}
        role="img"
        aria-label={name}
        data-color={color}
        style={{ left, width, top, height }}
      >
        {showsLabel && isInside && <span className="gantt-label">{label}</span>}
      </div>
      {showsLabel && !isInside && (
        <span className="gantt-label gantt-label-outside" aria-hidden="true" style={{ left: left + width + 4, top, height, lineHeight: `${height}px` }}>
          {label}
        </span>
      )}
    </>
  );
}

function Milestone({ milestone, range, dayWidth, valueOf, labelOf, text, isChanged, isDeleted }: ItemProps & { milestone: GanttMilestone }) {
  const day = dayOf(valueOf(milestone.date));
  if (day === null) return null;
  const color = colorOf(milestone.color, milestone.colorRules, valueOf);
  return (
    <div
      className={`gantt-milestone gantt-${milestone.shape}${isChanged ? ' gantt-changed' : ''}${isDeleted ? ' gantt-deleted' : ''}`}
      role="img"
      aria-label={`${labelOf(milestone.date)} ${text(day)}${stateText(isChanged, isDeleted)}`}
      data-color={color}
      style={{ left: (day - range.start + 0.5) * dayWidth }}
    />
  );
}
