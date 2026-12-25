import { useQueries, useQuery, type UseQueryResult } from '@tanstack/react-query';
import { useMemo, useRef, useState } from 'react';
import { ApiError, apiGet } from '../../api/client';
import { Layout } from '../../app/Layout';
import type { OptionLabels } from '../../grid/Grid';
import { columnsOfLink } from '../../grid/link';
import '../../styles/search.css';
import { useFeedback } from '../../ui/Feedback';
import { splitFilter } from '../../ui/filter/prepare';
import { emptyGroup, type FilterColumn, type FilterGroup, type OptionItem } from '../../ui/filter/types';
import { Loaded } from '../../ui/Loaded';
import { Loading } from '../../ui/Loading';
import { Splitter } from '../../ui/Splitter';
import { crumbsOf, type Page } from '../menu/MenuPage';
import { columnsOfGantt } from '../../gantt/columns';
import { FilterPane } from './FilterPane';
import { ResultPane } from './ResultPane';
import { screenPath, type GridLayoutData, type SavedLayouts, type SearchScreen } from './types';
import { useEditSession } from './useEditSession';
import { useLayout } from './useLayout';
import { useSearch, type SearchRequest } from './useSearch';

/** これより短い間隔では、自動で読み込み直さない。 */
const RELOAD_INTERVAL_MS = 10_000;

const FRESH = { gcTime: 0, refetchOnWindowFocus: false } as const;

/** 管理者が登録した検索画面。上に検索条件、下に結果を置く。 */
export default function SearchPage({ page }: { page: Page }) {
  const path = screenPath(page.id);
  const screen = useQuery({
    ...FRESH,
    queryKey: ['screen', page.id],
    queryFn: ({ signal }) => apiGet<SearchScreen>(path, signal),
  });
  const layouts = useQuery({
    ...FRESH,
    queryKey: ['current-layout', page.id],
    queryFn: ({ signal }) => apiGet<SavedLayouts>(`${path}/layouts`, signal),
  });
  const isGone = screen.error instanceof ApiError && [403, 404].includes(screen.error.status);
  return (
    <Layout screenName={page.name} crumbs={crumbsOf(page)}>
      {/* 見られなくなったら、前に読み込んだ内容も表示しない */}
      <Loaded query={isGone ? ({ ...screen, data: undefined } as UseQueryResult<SearchScreen>) : screen}>
        {(data) =>
          // 表示設定を読めなくても、検索はできるようにする
          layouts.isPending ? (
            <Loading />
          ) : (
            <Search
              screen={data}
              savedLayout={layouts.data?.current ?? null}
              reload={async () => {
                const { data: next, isSuccess } = await screen.refetch();
                return isSuccess ? next : undefined;
              }}
            />
          )
        }
      </Loaded>
    </Layout>
  );
}

const filterColumnsOf = (screen: SearchScreen, options: Record<string, OptionItem[]>): FilterColumn[] =>
  screen.columns.filter((x) => x.filterable).map(({ name, label, type }) => ({ name, label, type, options: options[name] }));

interface SearchProps {
  screen: SearchScreen;
  savedLayout: GridLayoutData | null;
  /** 画面の内容を読み込み直す。 */
  reload: () => Promise<SearchScreen | undefined>;
}

function Search({ screen, savedLayout, reload }: SearchProps) {
  const { toast } = useFeedback();
  const options = useOptions(screen);
  const { layout, change, reset } = useLayout(screen, savedLayout);
  const [filter, setFilter] = useState<FilterGroup>(emptyGroup);
  const [request, setRequest] = useState<SearchRequest>(() => ({ filter: emptyGroup(), run: 0 }));
  const [page, setPage] = useState(0);
  const [isOpen, setIsOpen] = useState(true);
  const [height, setHeight] = useState<number | null>(null);
  const reloadedAt = useRef(-Infinity);

  const run = (next: FilterGroup) => {
    setPage(0);
    setRequest(({ run }) => ({ filter: next, run: run + 1 }));
  };

  const withGantt = !!screen.gantt && (layout.gantt?.visible ?? true);
  // 「開いたときに検索する」でなければ、「検索」を押すまで問い合わせない
  const isIdle = !screen.searchOnOpen && request.run === 0;
  const visible = screen.columns.filter((x) => layout.columns.some((c) => c.name === x.name && c.visible));
  const search = useSearch({
    screen,
    isIdle,
    // リンクとガントが読む列は、一覧で見せていなくても取る
    visible: [...visible.flatMap((x) => [x.name, ...(x.link ? columnsOfLink(x.link.url) : [])]), ...(withGantt ? columnsOfGantt(screen.gantt!) : [])],
    withGantt,
    sort: layout.sort,
    request,
    page,
    onOutdated: () => {
      // 読み込み直しても直らないときに、繰り返し続けない
      if (performance.now() - reloadedAt.current < RELOAD_INTERVAL_MS) return;
      reloadedAt.current = performance.now();
      void reload().then((next) => {
        if (!next) return;
        const columns = filterColumnsOf(next, options);
        setFilter((current) => splitFilter(current, columns).filter);
        run(splitFilter(request.filter, columns).filter);
        toast('画面の内容が変わったため、読み込み直しました');
      });
    },
  });

  const session = useEditSession({
    screen,
    source: search.source,
    refresh: () => setRequest((x) => ({ ...x, refresh: (x.refresh ?? 0) + 1 })),
    refetchTotals: () => void search.totals?.refetch(),
  });

  const columns = useMemo(() => filterColumnsOf(screen, options), [screen, options]);
  const optionLabels = useMemo(
    (): OptionLabels =>
      Object.fromEntries(Object.entries(options).map(([name, items]) => [name, new Map(items.map((x) => [x.value, x.label]))])),
    [options],
  );

  return (
    <div className="search">
      <div className="search-top" style={isOpen && height !== null ? { height, maxHeight: 'none' } : undefined}>
        <FilterPane
          screen={screen}
          columns={columns}
          value={filter}
          onChange={setFilter}
          searched={request.filter}
          isIdle={isIdle}
          onSearch={(next) => {
            setFilter(next);
            // 未保存の変更があれば、消してよいか確かめる。編集中のままにする
            void session.confirmDiscard('検索').then((canRun) => canRun && run(next));
          }}
          isOpen={isOpen}
          onToggle={() => setIsOpen(!isOpen)}
        />
      </div>
      {isOpen && <Splitter label="検索条件と結果の境界" min={90} onChange={setHeight} />}
      <ResultPane
        screen={screen}
        layout={layout}
        onLayoutChange={(next) => {
          if (next.sort !== layout.sort) setPage(0);
          change(next);
        }}
        onLayoutReset={() => {
          setPage(0);
          reset();
        }}
        optionLabels={optionLabels}
        search={search}
        isIdle={isIdle}
        run={request.run}
        page={page}
        onPageChange={setPage}
        session={session}
        filter={request.filter}
      />
    </div>
  );
}

/** 選択肢のある列と、その一覧。取り寄せられなかった列は含めず、値をそのまま扱う。 */
function useOptions(screen: SearchScreen): Record<string, OptionItem[]> {
  const remote = screen.columns.filter((x) => x.options === 'remote').map((x) => x.name);
  const results = useQueries({
    queries: remote.map((name) => ({
      ...FRESH,
      queryKey: ['screen-options', screen.id, name],
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        apiGet<OptionItem[]>(`${screenPath(screen.id)}/options/${encodeURIComponent(name)}`, signal),
      staleTime: Infinity,
    })),
  });
  const loaded = results.map((x) => x.data);
  return useMemo(
    () =>
      Object.fromEntries(
        screen.columns.flatMap((x): [string, OptionItem[]][] => {
          const items = x.options === 'remote' ? loaded[remote.indexOf(x.name)] : x.options;
          return items && items.length > 0 ? [[x.name, items]] : [];
        }),
      ),
    // 一覧そのものが変わったときだけ作り直す
    [screen, ...loaded],
  );
}
