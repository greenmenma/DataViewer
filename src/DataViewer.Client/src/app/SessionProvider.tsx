import { useQuery } from '@tanstack/react-query';
import { createContext, useContext, useEffect, type ReactNode } from 'react';
import { ApiError, apiGet, onAccessChanged, SESSION_PATH, setCsrfToken } from '../api/client';
import { Loading } from '../ui/Loading';
import { StatusPage } from './StatusPage';

export interface Session {
  userId: string;
  displayName: string;
  department: string;
  systemName: string;
  showConfidential: boolean;
  confidentialText: string;
  isAdministrator: boolean;
  csrfToken: string;
  /** 印刷できる行数の上限。 */
  printLimit: number;
}

const SessionContext = createContext<Session | null>(null);

export function useSession(): Session {
  const session = useContext(SessionContext);
  if (!session) {
    throw new Error('useSession は SessionProvider の中で使ってください');
  }
  return session;
}

/** セッションを取得できたときだけ中身を表示する。取得前や拒否のときは、システム名も出さない。 */
export function SessionProvider({ children }: { children: ReactNode }) {
  const { data, error, isFetching, refetch } = useQuery({
    queryKey: ['session'],
    queryFn: async ({ signal }) => {
      const session = await apiGet<Session>(SESSION_PATH, signal);
      setCsrfToken(session.csrfToken);
      return session;
    },
    staleTime: Infinity,
    retry: false,
  });

  useEffect(() => {
    onAccessChanged(() => void refetch());
    return () => onAccessChanged(() => {});
  }, [refetch]);

  if (error instanceof ApiError && error.status === 403) {
    const userId = error.details['userId'];
    return <StatusPage kind="denied" userId={typeof userId === 'string' ? userId : undefined} />;
  }
  if (data) {
    return <SessionContext value={data}>{children}</SessionContext>;
  }
  if (isFetching || !error) {
    return <Loading />;
  }
  if (!(error instanceof ApiError)) {
    return <StatusPage kind="error" onRetry={() => void refetch()} />;
  }
  return (
    <StatusPage
      kind={error.status === 0 ? 'offline' : 'error'}
      traceId={error.traceId}
      // ログインが切れたときは、画面ごと開き直すとログインへ進む
      onRetry={() => (error.status === 401 ? window.location.reload() : void refetch())}
    />
  );
}
