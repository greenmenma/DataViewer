import { useQuery } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useId, useState, type ReactNode } from 'react';
import { ApiError, apiGet, onAccessChanged, onSignedOut, SESSION_PATH, setCsrfToken } from '../api/client';
import { Loading } from '../ui/Loading';
import { FirstAdministratorPage } from './FirstAdministratorPage';
import { StatusPage } from './StatusPage';
import { useBranding } from './useBranding';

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
  /** ウインドウとヘッダに出すアイコン。選んでいなければ空。 */
  iconId: string;
  /** 画面全体のベースの色。「#2f7d5b」の形。 */
  baseColor: string;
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

  useBranding(data);

  useEffect(() => {
    onAccessChanged(() => void refetch());
    return () => onAccessChanged(() => {});
  }, [refetch]);

  if (error instanceof ApiError && error.status === 403 && error.code === 'user_id_missing') {
    return <StatusPage kind="noUserId" traceId={error.traceId} />;
  }
  if (error instanceof ApiError && error.status === 403) {
    const userId = error.details['userId'];
    return (
      <FirstAdministratorPage userId={typeof userId === 'string' ? userId : undefined} onClaimed={() => void refetch()} />
    );
  }
  if (data) {
    return (
      <SessionContext value={data}>
        <SignedOutBand />
        {children}
      </SessionContext>
    );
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

/** 使っている途中でログインの期限が切れたことを知らせる帯。次の操作が通れば消える。 */
function SignedOutBand() {
  const [isSignedOut, setIsSignedOut] = useState(false);
  const titleId = useId();
  useEffect(() => {
    onSignedOut(setIsSignedOut);
    return () => onSignedOut(() => {});
  }, []);
  if (!isSignedOut) {
    return null;
  }
  return (
    <div className="signed-out" role="alert" aria-labelledby={titleId}>
      <strong id={titleId}>ログインの有効期限が切れました</strong>
      <p>
        <a href={document.baseURI} target="_blank" rel="noreferrer">
          別のタブでログインし直す
        </a>
        と、この画面のまま続けられます。
      </p>
      <button type="button" className="btn" onClick={() => window.location.reload()}>
        この画面を読み込み直す
      </button>
    </div>
  );
}
