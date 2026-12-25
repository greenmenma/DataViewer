import { useQuery } from '@tanstack/react-query';
import { useEffectEvent, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { ApiError, apiSend } from '../../api/client';
import type { RowId } from '../../grid/edit/EditBuffer';
import { RowSource, type CellValue, type RowBlock } from '../../grid/RowSource';
import type { SortKey } from '../../grid/types';
import type { FilterGroup } from '../../ui/filter/types';
import { screenPath, type SearchScreen } from './types';

/** 一覧に出せる行数の上限。 */
export const MAX_ROWS = 300_000;

const BLOCK_SIZE = 200;

/** 開いている間に、画面の内容か権限が変わったことを示す理由コード。 */
const OUTDATED = ['screen_changed', 'cursor_invalid', 'permission_denied', 'not_found'];

/** 1 回の検索。同じ条件でも、検索し直すたびに run を増やす。 */
export interface SearchRequest {
  filter: FilterGroup;
  run: number;
  /** 保存の後に、同じ条件で読み直すたびに増やす。スクロールの位置は保つ。 */
  refresh?: number;
}

interface Options {
  screen: SearchScreen;
  /** 表示している列の名前。 */
  visible: string[];
  sort: SortKey[];
  request: SearchRequest;
  /** ページングの画面での、0 から始まるページ番号。 */
  page: number;
  /** 管理者が画面の内容を変えていたときに呼ぶ。 */
  onOutdated: () => void;
  /** まだ検索していない。DB に問い合わせず、行も持たない。 */
  isIdle?: boolean;
  /** ガントを出しているか。出しているなら、合計と一緒に表示期間を取る。 */
  withGantt?: boolean;
}

/** 合計の応答。ガントのある画面では、表示期間のもとになる最小日と最大日も返る。 */
export interface TotalsResponse {
  totals: Record<string, CellValue>;
  ganttRange?: { min: string; max: string } | null;
}

/** 行、件数、合計を別々に取得する。行は、件数と合計を待たずに出す。 */
export function useSearch({ screen, visible, sort, request, page, onOutdated, isIdle = false, withGantt = false }: Options) {
  const path = screenPath(screen.id);
  const isPaged = screen.paging.mode === 'page';
  const maxRows = isPaged ? screen.paging.pageSize : MAX_ROWS;
  const hasTotals = screen.showTotals && screen.columns.some((x) => x.aggregate);
  const reportOutdated = useEffectEvent(onOutdated);

  const sortKey = JSON.stringify(sort);
  const stableSort = useMemo(() => JSON.parse(sortKey) as SortKey[], [sortKey]);
  // 列の並びを変えただけなら取り直さないよう、画面の定義の順にそろえる
  const fieldsKey = JSON.stringify(screen.columns.filter((x) => visible.includes(x.name)).map((x) => x.name));
  const fields = useMemo(() => JSON.parse(fieldsKey) as string[], [fieldsKey]);

  const options = { staleTime: Infinity, gcTime: 0, refetchOnWindowFocus: false } as const;
  const count = useQuery({
    ...options,
    queryKey: ['search-count', screen.id, request],
    queryFn: ({ signal }) => apiSend<{ count: number }>('POST', `${path}/count`, { filter: request.filter }, { signal }),
    enabled: !isIdle,
  });
  const totals = useQuery({
    ...options,
    queryKey: ['search-totals', screen.id, request],
    queryFn: ({ signal }) => apiSend<TotalsResponse>('POST', `${path}/totals`, { filter: request.filter }, { signal }),
    enabled: !isIdle && (hasTotals || withGantt),
  });

  const [source, setSource] = useState<RowSource | null>(null);
  const previous = useRef<{ request: SearchRequest; page: number; source: RowSource } | null>(null);
  useLayoutEffect(() => {
    if (isIdle) return;
    const start = isPaged ? page * maxRows : 0;
    const created = new RowSource({
      fields,
      blockSize: Math.min(BLOCK_SIZE, maxRows),
      maxRows,
      load: async ({ offset, limit, after }, signal) => {
        const body = { filter: request.filter, sort: stableSort, columns: fields, offset: start + offset, limit, after };
        try {
          const block = await apiSend<RowBlock & { rowKeys?: string[] | null; rowIds?: string[] | null }>(
            'POST', `${path}/rows`, body, { signal },
          );
          // 行の番号（控えと結び付ける。読み直しても変わらない）と行の印（保存に使う。読むたびに変わる）を、列の値の後ろに置く
          const { rowKeys, rowIds } = block;
          return rowKeys
            ? { ...block, rows: block.rows.map((x, i) => [...x, rowIds?.[i] ?? rowKeys[i] ?? null, rowKeys[i] ?? null]) }
            : block;
        } catch (error) {
          if (error instanceof ApiError && OUTDATED.includes(error.code ?? '')) {
            reportOutdated();
          }
          throw error instanceof ApiError && error.errors.length > 0 ? new Error(error.errors[0]!.message) : error;
        }
      },
    });
    // 条件が同じなら行数も同じなので、引き継いでスクロールの位置を保つ
    const last = previous.current;
    if (last && last.request.run === request.run && last.request.filter === request.filter && last.page === page) {
      created.setTotal(last.source.rowCount);
    }
    previous.current = { request, page, source: created };
    setSource(created);
    return () => created.dispose();
  }, [path, fields, stableSort, request, isPaged, page, maxRows, isIdle]);

  const total = count.data?.count;
  useLayoutEffect(() => {
    if (total !== undefined) source?.setTotal(isPaged ? Math.max(0, Math.min(maxRows, total - page * maxRows)) : total);
  }, [source, total, isPaged, page, maxRows]);

  const rowIdOf = useMemo(
    () => (row: number) => (source?.getRow(row)?.[source.fields.length] ?? undefined) as RowId | undefined,
    [source],
  );

  const rowKeyOf = useMemo(
    () => (row: number) => (source?.getRow(row)?.[source.fields.length + 1] ?? undefined) as string | undefined,
    [source],
  );

  return { source, count, totals: hasTotals ? totals : null, ganttRange: withGantt ? totals : null, rowIdOf, rowKeyOf };
}
