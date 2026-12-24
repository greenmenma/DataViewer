import { useLayoutEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { dateColumnsOfGantt } from '../../gantt/columns';
import { dayOf, rangeOf, type Day } from '../../gantt/dates';
import { GanttPane } from '../../gantt/GanttPane';
import type { GanttUnit } from '../../gantt/types';
import type { GanttEditProps } from '../../gantt/useGanttDrag';
import { Grid, type GridEditProps, type OptionLabels } from '../../grid/Grid';
import { TOTALS_HEIGHT } from '../../grid/layout';
import { useRowReader } from '../../grid/rowReader';
import type { RowSource } from '../../grid/RowSource';
import type { GridTotal } from '../../grid/TotalsRow';
import type { GridColumn } from '../../grid/types';
import { Loading } from '../../ui/Loading';
import { ColumnSplitter } from '../../ui/Splitter';
import { ColumnsMenu } from './ColumnsMenu';
import { ConflictDialog } from './ConflictDialog';
import { EditBar } from './EditBar';
import { moveColumn } from './mergeLayout';
import { OutputMenu } from './output/OutputMenu';
import type { FilterGroup } from '../../ui/filter/types';
import type { Aggregate, GanttInfo, GanttLayout, GridLayoutData, SearchScreen } from './types';
import type { EditSession } from './useEditSession';
import { MAX_ROWS, type useSearch } from './useSearch';

const AGGREGATES: Record<Aggregate, string> = { sum: '合計', avg: '平均', min: '最小', max: '最大', count: '件数' };

/** ガントと一覧の、いちばん狭い幅。 */
const MIN_PANE_WIDTH = 240;
/** ガントの幅の既定。全体に対する割合。 */
const GANTT_SHARE = 0.4;
const SPLITTER_WIDTH = 7;

const UNITS: [GanttUnit, string][] = [
  ['day', '日'],
  ['week', '週'],
  ['month', '月'],
];

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  onLayoutChange: (layout: GridLayoutData) => void;
  onLayoutReset: () => void;
  optionLabels: OptionLabels;
  search: ReturnType<typeof useSearch>;
  /** まだ一度も検索していない。 */
  isIdle: boolean;
  /** 検索し直したかを見分ける番号。 */
  run: number;
  page: number;
  onPageChange: (page: number) => void;
  session: EditSession;
  /** 一覧に出している検索の条件。出力と印刷に使う。 */
  filter: FilterGroup;
}

export function ResultPane(props: Props) {
  const { screen, layout, onLayoutChange, onLayoutReset, optionLabels, search, isIdle, run, page, onPageChange, session, filter } = props;
  const { source, count, totals, ganttRange, rowIdOf, rowKeyOf } = search;
  const { edit } = screen;
  const { isEditing, isSaving, buffer, target, setSelectedId, rowsShifted } = session;
  const gridEdit = useMemo(
    (): GridEditProps | undefined =>
      isEditing && edit
        ? {
            buffer,
            editableColumns: new Set(edit.canEdit ? edit.editableColumns : []),
            insertColumns: new Set(edit.canInsert ? edit.insertColumns : []),
            validation: edit.validation,
            rowIdOf,
            rowKeyOf,
            isLocked: isSaving,
            target,
            onActiveChange: setSelectedId,
            selectionKey: rowsShifted,
          }
        : undefined,
    [isEditing, isSaving, edit, buffer, rowIdOf, rowKeyOf, target, setSelectedId, rowsShifted],
  );
  const isPaged = screen.paging.mode === 'page';
  const total = count.data?.count;

  // ガントの幅、表示単位、表示。まだ変えていない人は、管理者が決めた単位と全体の 40% の幅
  const [area, setArea] = useState<HTMLDivElement | null>(null);
  const areaWidth = useWidth(area);
  const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
  const [todayRequest, setTodayRequest] = useState(0);
  const maxGantt = Math.max(MIN_PANE_WIDTH, areaWidth - MIN_PANE_WIDTH - SPLITTER_WIDTH);
  const gantt: GanttLayout | null = screen.gantt
    ? {
        width: Math.min(maxGantt, Math.max(MIN_PANE_WIDTH, layout.gantt?.width ?? Math.round(areaWidth * GANTT_SHARE))),
        unit: layout.gantt?.unit ?? screen.gantt.unit,
        visible: layout.gantt?.visible ?? true,
      }
    : null;
  const setGantt = (patch: Partial<GanttLayout>) => onLayoutChange({ ...layout, gantt: { ...gantt!, ...patch } });

  const columns = useMemo((): GridColumn[] => {
    const byName = new Map(screen.columns.map((x) => [x.name, x]));
    return layout.columns.filter((x) => x.visible).map(({ name, width }) => ({ ...byName.get(name)!, width }));
  }, [screen, layout.columns]);

  const totalsRow = useMemo(() => {
    if (!totals) return undefined;
    return Object.fromEntries(
      screen.columns.flatMap(({ name, aggregate }): [string, GridTotal][] => {
        if (!aggregate) return [];
        const label = AGGREGATES[aggregate];
        if (totals.data) {
          return [[name, { label, state: 'ready', value: totals.data.totals[name] ?? null, isCount: aggregate === 'count' }]];
        }
        return [[name, { label, state: totals.error ? 'error' : 'loading' }]];
      }),
    );
  }, [screen, totals?.data, totals?.error, totals !== null]);

  return (
    <section className="search-result" aria-label="検索結果">
      <div className="search-bar">
        <p className="search-count" role="status">
          {isIdle ? null : total !== undefined ? (
            <span>{total.toLocaleString()} 件</span>
          ) : (
            <small>{count.error ? '件数を計算できませんでした' : '件数を計算中'}</small>
          )}
        </p>
        {count.error && total === undefined && (
          <button type="button" className="btn" onClick={() => void count.refetch()}>
            件数を再計算
          </button>
        )}
        {!isPaged && total !== undefined && total > MAX_ROWS && (
          <p className="search-notice">先頭の {MAX_ROWS.toLocaleString()} 行まで表示します。条件を絞ってください。</p>
        )}
        {totals?.error && (
          <p className="search-notice">
            <span>合計を計算できませんでした</span>
            <button type="button" className="btn" onClick={() => void totals.refetch()}>
              合計を再計算
            </button>
          </p>
        )}
        <span className="search-spacer" />
        {gantt && (
          <div className="gantt-tools" role="group" aria-label="ガントの表示">
            <button type="button" className="btn" aria-pressed={gantt.visible} onClick={() => setGantt({ visible: !gantt.visible })}>
              ガント
            </button>
            {gantt.visible && (
              <>
                <span className="gantt-units" role="group" aria-label="表示単位">
                  {UNITS.map(([unit, label]) => (
                    <button
                      key={unit}
                      type="button"
                      className="btn"
                      aria-pressed={gantt.unit === unit}
                      onClick={() => setGantt({ unit })}
                    >
                      {label}
                    </button>
                  ))}
                </span>
                <button type="button" className="btn" onClick={() => setTodayRequest((x) => x + 1)}>
                  今日へ
                </button>
              </>
            )}
          </div>
        )}
        {edit && !isEditing && !isIdle && (
          <button type="button" className="btn" onClick={session.start}>
            編集開始
          </button>
        )}
        {!isIdle && <OutputMenu screen={screen} layout={layout} filter={filter} total={total} hasUnsaved={session.size > 0} optionLabels={optionLabels} />}
        <ColumnsMenu screen={screen} layout={layout} onChange={onLayoutChange} onReset={onLayoutReset} />
      </div>
      {isEditing && edit && <EditBar session={session} edit={edit} hasTotals={!!totals} />}
      {session.conflicts && <ConflictDialog screen={screen} session={session} rows={session.conflicts} />}
      <div ref={setArea} className="search-grid">
        {isIdle && (
          <div className="search-placeholder">
            <p>条件を入れて「検索」を押してください。条件を入れずに押すと、すべての行を表示します。</p>
          </div>
        )}
        {source && (
          <>
            <div className={`search-list${screen.gantt && gantt?.visible ? ' search-list-with-gantt' : ''}`}>
              <Grid
                label={`${screen.name}の検索結果`}
                columns={columns}
                source={source}
                sort={layout.sort}
                onSortChange={(sort) => onLayoutChange({ ...layout, sort })}
                onColumnResize={(name, width) =>
                  onLayoutChange({ ...layout, columns: layout.columns.map((x) => (x.name === name ? { ...x, width } : x)) })
                }
                onColumnMove={(name, before) => onLayoutChange(moveColumn(layout, name, before))}
                optionLabels={optionLabels}
                totals={totalsRow}
                resetKey={JSON.stringify([run, page, layout.sort])}
                edit={gridEdit}
                onScroller={setScroller}
              />
              <Placeholder source={source} total={total} />
            </div>
            {screen.gantt && gantt?.visible && (
              <>
                <ColumnSplitter
                  label="一覧とガントの境界"
                  value={gantt.width}
                  min={MIN_PANE_WIDTH}
                  max={maxGantt}
                  onChange={(width) => setGantt({ width })}
                />
                <div className="search-gantt" style={{ width: gantt.width }}>
                  <GanttArea
                    info={screen.gantt}
                    screen={screen}
                    source={source}
                    edit={gridEdit}
                    scroller={scroller}
                    unit={gantt.unit}
                    range={ganttRange}
                    hasTotals={!!totals}
                    todayRequest={todayRequest}
                  />
                </div>
              </>
            )}
          </>
        )}
      </div>
      {isPaged && source && (
        <Pager key={page} source={source} page={page} pageSize={screen.paging.pageSize} total={total} onChange={onPageChange} />
      )}
    </section>
  );
}

/** 要素の幅。大きさが変わるたびに測り直す。 */
function useWidth(element: HTMLElement | null): number {
  const [width, setWidth] = useState(0);
  useLayoutEffect(() => {
    if (!element) return;
    const measure = () => setWidth(element.clientWidth);
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return () => observer.disconnect();
  }, [element]);
  return width;
}

interface GanttAreaProps {
  info: GanttInfo;
  screen: SearchScreen;
  source: RowSource;
  edit: GridEditProps | undefined;
  scroller: HTMLDivElement | null;
  unit: GanttUnit;
  range: ReturnType<typeof useSearch>['ganttRange'];
  hasTotals: boolean;
  todayRequest: number;
}

/** 行の読み込みと控えの変化を受け取り、ガントを描き直す。一覧の部分は描き直さない。 */
function GanttArea({ info, screen, source, edit, scroller, unit, range, hasTotals, todayRequest }: GanttAreaProps) {
  const reader = useRowReader(source, edit);
  const today = useMemo((): Day => dayOf(screen.today) ?? Math.floor(Date.now() / 86_400_000), [screen.today]);
  const dates = useMemo(() => dateColumnsOfGantt(info), [info]);
  // 未保存の日付でも、表示期間からはみ出さないようにする
  const buffer = edit?.buffer;
  const extraKey = buffer
    ? JSON.stringify(buffer.edits().flatMap((x) => dates.map((name) => dayOf(x.cells[name]?.value)).filter((d) => d !== null)))
    : '[]';
  const server = range?.data ? (range.data.ganttRange ?? null) : undefined;
  // 一覧と同じ控えに書く
  const ganttEdit = useMemo(
    (): GanttEditProps | undefined =>
      edit && {
        buffer: edit.buffer,
        editableColumns: edit.editableColumns,
        insertColumns: edit.insertColumns,
        validation: edit.validation,
        isLocked: !!edit.isLocked,
      },
    [edit],
  );
  const resolved = useMemo(
    () => (server === undefined ? null : rangeOf(server, JSON.parse(extraKey) as Day[], today)),
    [server?.min, server?.max, server === undefined, extraKey, today], // eslint-disable-line react-hooks/exhaustive-deps
  );
  return (
    <GanttPane
      gantt={info}
      columns={screen.columns}
      reader={reader}
      scroller={scroller}
      range={resolved}
      unit={unit}
      today={today}
      bottom={hasTotals ? TOTALS_HEIGHT : 0}
      buffer={buffer}
      edit={ganttEdit}
      canStartEditing={!!screen.edit}
      todayRequest={todayRequest}
      isFailed={!!range?.error}
      onRetry={() => void range?.refetch()}
    />
  );
}

/** 行が 1 つもない間の表示。 */
function Placeholder({ source, total }: { source: RowSource; total: number | undefined }) {
  useSyncExternalStore(source.subscribe, source.getVersion);
  if (source.rowCount > 0 || source.failures.length > 0) return null;
  return (
    <div className="search-placeholder">
      {total === 0 || source.isLoaded ? <p>当てはまるデータがありません。条件を変えて検索してください。</p> : <Loading />}
    </div>
  );
}

function Pager({ source, page, pageSize, total, onChange }: {
  source: RowSource;
  page: number;
  pageSize: number;
  total: number | undefined;
  onChange: (page: number) => void;
}) {
  const rowCount = useSyncExternalStore(source.subscribe, () => source.rowCount);
  const [text, setText] = useState(String(page + 1));
  const pageCount = total === undefined ? undefined : Math.max(1, Math.ceil(total / pageSize));
  // 件数が分かるまでは、今のページが埋まっていれば次へ進めるようにする
  const hasNext = pageCount === undefined ? rowCount >= pageSize : page + 1 < pageCount;
  return (
    <form
      className="search-pager"
      aria-label="ページの移動"
      onSubmit={(e) => {
        e.preventDefault();
        const next = Math.min(Math.max(1, Number.parseInt(text.normalize('NFKC'), 10) || page + 1), pageCount ?? Infinity);
        setText(String(next));
        if (next - 1 !== page) onChange(next - 1);
      }}
    >
      <button type="button" className="btn" disabled={page === 0} onClick={() => onChange(page - 1)}>
        前へ
      </button>
      <label>
        ページ
        <input className="input" inputMode="numeric" value={text} onChange={(e) => setText(e.target.value)} />
      </label>
      <span>/ {pageCount?.toLocaleString() ?? '…'}</span>
      <button type="button" className="btn" disabled={!hasNext} onClick={() => onChange(page + 1)}>
        次へ
      </button>
    </form>
  );
}
