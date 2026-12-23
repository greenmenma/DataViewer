import { useInfiniteQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { apiGet } from '../../../api/client';
import { Loaded } from '../../../ui/Loaded';
import { HistoryDialog } from './HistoryDialog';
import { actionOf, formatTime, TYPES, type HistoryEntry } from './historyTypes';

interface Page<T> {
  items: T[];
  hasMore: boolean;
}

export function HistoryPage() {
  const [search] = useSearchParams();
  const tab = search.get('tab');
  return (
    <div className="settings-form">
      <header className="settings-head">
        <h2>履歴と記録</h2>
        <nav className="tabs" aria-label="記録の種類">
          <Link to="/admin/history" aria-current={tab === null ? 'page' : undefined}>
            設定の変更
          </Link>
          <Link to="/admin/history?tab=data" aria-current={tab === 'data' ? 'page' : undefined}>
            データの変更
          </Link>
          <Link to="/admin/history?tab=access" aria-current={tab === 'access' ? 'page' : undefined}>
            拒否したアクセス
          </Link>
        </nav>
      </header>
      {tab === 'access' ? <AccessLog /> : tab === 'data' ? <DataChanges /> : <Changes />}
    </div>
  );
}

/** 50 件ずつ読み込む一覧。 */
function usePages<T extends { id: string }>(path: string) {
  const query = useInfiniteQuery({
    queryKey: ['admin', path],
    queryFn: ({ pageParam, signal }) =>
      apiGet<Page<T>>(`api/admin/${path}${path.includes('?') ? '&' : '?'}skip=${pageParam}`, signal),
    initialPageParam: 0,
    getNextPageParam: (last, pages) => (last.hasMore ? pages.reduce((sum, x) => sum + x.items.length, 0) : undefined),
    select: ({ pages }) => [...new Map(pages.flatMap((x) => x.items).map((x) => [x.id, x])).values()],
  });
  const more = query.hasNextPage && (
    <button type="button" className="btn" disabled={query.isFetchingNextPage} onClick={() => void query.fetchNextPage()}>
      {query.isFetchingNextPage ? '読み込み中…' : 'さらに読み込む'}
    </button>
  );
  return { query, more };
}

function Changes() {
  const [type, setType] = useState('');
  const [openId, setOpenId] = useState<string>();
  const { query, more } = usePages<HistoryEntry>(type ? `history?type=${type}` : 'history');
  return (
    <>
      <label className="table-filter">
        対象
        <select className="input" value={type} onChange={(e) => setType(e.target.value)}>
          <option value="">すべて</option>
          {Object.entries(TYPES).map(([key, name]) => (
            <option key={key} value={key}>
              {name}
            </option>
          ))}
        </select>
      </label>
      <Loaded query={query}>
        {(items) =>
          items.length === 0 ? (
            <p className="table-empty">変更はまだありません。</p>
          ) : (
            <table className="table">
              <thead>
                <tr>
                  <th>日時</th>
                  <th>変更した人</th>
                  <th>対象</th>
                  <th>操作</th>
                  <th>版</th>
                  <th>
                    <span className="visually-hidden">内容</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {items.map((x) => (
                  <tr key={x.id}>
                    <td>{formatTime(x.changedAt)}</td>
                    <td>{x.changedBy}</td>
                    <td>
                      {x.name}
                      {x.name !== TYPES[x.type] && <small className="subject-type">{TYPES[x.type] ?? x.type}</small>}
                    </td>
                    <td>{actionOf(x)}</td>
                    <td>{x.version}</td>
                    <td>
                      <button
                        type="button"
                        className="btn"
                        aria-label={`「${x.name}」の第 ${x.version} 版の変更前後を見る`}
                        onClick={() => setOpenId(x.id)}
                      >
                        変更前後を見る
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )
        }
      </Loaded>
      {more}
      {openId && <HistoryDialog id={openId} onClose={() => setOpenId(undefined)} />}
    </>
  );
}

function AccessLog() {
  const { query, more } = usePages<{ id: string; userId: string; path: string; reason: string; at: string }>('access-log');
  return (
    <>
      <Loaded query={query}>
        {(items) =>
          items.length === 0 ? (
            <p>拒否したアクセスはありません。</p>
          ) : (
            <table className="table">
              <thead>
                <tr>
                  <th>日時</th>
                  <th>ユーザー ID</th>
                  <th>URL</th>
                  <th>理由</th>
                </tr>
              </thead>
              <tbody>
                {items.map((x) => (
                  <tr key={x.id}>
                    <td>{formatTime(x.at)}</td>
                    <td>{x.userId}</td>
                    <td>{x.path}</td>
                    <td>{x.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )
        }
      </Loaded>
      {more}
    </>
  );
}

interface DataChange {
  id: string;
  userId: string;
  screenName: string;
  action: 'insert' | 'update' | 'delete';
  rowKey: Record<string, string | null>;
  /** 値を残す画面では列ごとの元の値と新しい値、残さない画面では列名の一覧。 */
  changes: Record<string, { old: string | null; new: string | null }> | string[];
  result: 'succeeded' | 'failed' | 'unknown';
  at: string;
}

const DATA_ACTIONS = { insert: '追加', update: '変更', delete: '削除' } as const;

// 外部 DB とは同じトランザクションにできないため、記録だけ残って結果が分からないことがある
const DATA_RESULTS = { succeeded: '保存', failed: '取り消し', unknown: '結果不明' } as const;

function describeChanges(changes: DataChange['changes']) {
  if (Array.isArray(changes)) {
    return changes.join('、');
  }
  return Object.entries(changes)
    .map(([name, x]) => `${name}：${x.old ?? '（空）'} → ${x.new ?? '（空）'}`)
    .join('、');
}

function DataChanges() {
  const { query, more } = usePages<DataChange>('data-changes');
  return (
    <>
      <Loaded query={query}>
        {(items) =>
          items.length === 0 ? (
            <p>データの変更はありません。</p>
          ) : (
            <table className="table">
              <thead>
                <tr>
                  <th>日時</th>
                  <th>ユーザー ID</th>
                  <th>検索画面</th>
                  <th>操作</th>
                  <th>行</th>
                  <th>変えた列</th>
                  <th>結果</th>
                </tr>
              </thead>
              <tbody>
                {items.map((x) => (
                  <tr key={x.id}>
                    <td>{formatTime(x.at)}</td>
                    <td>{x.userId}</td>
                    <td>{x.screenName}</td>
                    <td>{DATA_ACTIONS[x.action]}</td>
                    <td>
                      {Object.entries(x.rowKey)
                        .map(([name, value]) => `${name}=${value ?? ''}`)
                        .join(', ')}
                    </td>
                    <td>{describeChanges(x.changes)}</td>
                    <td>{DATA_RESULTS[x.result]}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )
        }
      </Loaded>
      {more}
    </>
  );
}
