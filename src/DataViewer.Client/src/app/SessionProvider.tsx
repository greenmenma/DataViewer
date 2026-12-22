import { useQuery } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';
import { ApiError, apiGet, setCsrfToken } from '../api/client';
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
      const session = await apiGet<Session>('api/session', signal);
      setCsrfToken(session.csrfToken);
      return session;
    },
    staleTime: Infinity,
    retry: false,
  });

  if (data) {
    return <SessionContext value={data}>{children}</SessionContext>;
  }
  if (isFetching || !error) {
    return <Loading />;
  }
  if (!(error instanceof ApiError)) {
    return <StatusPage kind="error" onRetry={() => void refetch()} />;
  }
  if (error.status === 403) {
    return <StatusPage kind="denied" />;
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

const LOADING_DELAY_MS = 300;

/** すぐ終わる読み込みでちらつかないよう、少し待ってから表示する。 */
function Loading() {
  const [isVisible, setIsVisible] = useState(false);
  useEffect(() => {
    const timer = setTimeout(() => setIsVisible(true), LOADING_DELAY_MS);
    return () => clearTimeout(timer);
  }, []);
  return (
    <p className="loading" role="status">
      {isVisible && '読み込み中…'}
    </p>
  );
}
