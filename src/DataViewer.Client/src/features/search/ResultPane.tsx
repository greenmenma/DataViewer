import { useMemo, useState, useSyncExternalStore } from 'react';
import { Grid, type GridEditProps, type OptionLabels } from '../../grid/Grid';
import type { RowSource } from '../../grid/RowSource';
import type { GridTotal } from '../../grid/TotalsRow';
import type { GridColumn } from '../../grid/types';
import { Loading } from '../../ui/Loading';
import { ColumnsMenu } from './ColumnsMenu';
import { ConflictDialog } from './ConflictDialog';
import { EditBar } from './EditBar';
import { moveColumn } from './mergeLayout';
import type { Aggregate, GridLayoutData, SearchScreen } from './types';
import type { EditSession } from './useEditSession';
import { MAX_ROWS, type useSearch } from './useSearch';

const AGGREGATES: Record<Aggregate, string> = { sum: '合計', avg: '平均', min: '最小', max: '最大', count: '件数' };

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  onLayoutChange: (layout: GridLayoutData) => void;
  onLayoutReset: () => void;
  optionLabels: OptionLabels;
  search: ReturnType<typeof useSearch>;
  /** 検索し直したかを見分ける番号。 */
  run: number;
  page: number;
  onPageChange: (page: number) => void;
  session: EditSession;
}

export function ResultPane(props: Props) {
  const { screen, layout, onLayoutChange, onLayoutReset, optionLabels, search, run, page, onPageChange, session } = props;
  const { source, count, totals, rowIdOf, rowKeyOf } = search;
  const { edit } = screen;
  const { isEditing, isSaving, buffer, target, setSelectedId } = session;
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
          }
        : undefined,
    [isEditing, isSaving, edit, buffer, rowIdOf, rowKeyOf, target, setSelectedId],
  );
  const isPaged = screen.paging.mode === 'page';
  const total = count.data?.count;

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
          {total !== undefined ? (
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
        {edit && !isEditing && (
          <button type="button" className="btn" onClick={session.start}>
            編集開始
          </button>
        )}
        <ColumnsMenu screen={screen} layout={layout} onChange={onLayoutChange} onReset={onLayoutReset} />
      </div>
      {isEditing && edit && <EditBar session={session} edit={edit} hasTotals={!!totals} />}
      {session.conflicts && <ConflictDialog screen={screen} session={session} rows={session.conflicts} />}
      <div className="search-grid">
        {source && (
          <>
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
            />
            <Placeholder source={source} total={total} />
          </>
        )}
      </div>
      {isPaged && source && (
        <Pager key={page} source={source} page={page} pageSize={screen.paging.pageSize} total={total} onChange={onPageChange} />
      )}
    </section>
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
