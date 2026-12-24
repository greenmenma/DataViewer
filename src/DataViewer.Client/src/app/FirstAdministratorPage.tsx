import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError, apiGet, apiSend, setCsrfToken } from '../api/client';
import { Loading } from '../ui/Loading';
import { StatusPage } from './StatusPage';

interface Setup {
  canClaimAdministrator: boolean;
  userId: string;
  csrfToken: string;
}

const TAKEN = 'ほかの人が先に管理者になりました。';

/**
 * システムを利用できない人に出す画面。管理者が 1 人もいなければ、管理者になるボタンを出す。
 * @param onClaimed 管理者になった後に、セッションを読み直す。
 */
export function FirstAdministratorPage({ userId, onClaimed }: { userId?: string; onClaimed: () => void }) {
  const setup = useQuery({
    queryKey: ['setup'],
    queryFn: ({ signal }) => apiGet<Setup>('api/setup', signal),
    retry: false,
  });
  const [notice, setNotice] = useState<string>();
  const [isTaken, setIsTaken] = useState(false);
  const [isSending, setIsSending] = useState(false);

  if (setup.isPending) {
    return <Loading />;
  }
  if (!setup.data?.canClaimAdministrator || isTaken) {
    return <StatusPage kind="denied" userId={setup.data?.userId ?? userId} notice={notice} />;
  }

  const { csrfToken, userId: me } = setup.data;
  const claim = async () => {
    setIsSending(true);
    setNotice(undefined);
    try {
      // 許可のない人はセッションを取れないため、ここで受け取ったトークンを使う
      setCsrfToken(csrfToken);
      await apiSend('POST', 'api/setup/administrator');
      onClaimed();
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) {
        setIsTaken(true);
        // 本人への拒否が残っていてなれないときは、サーバーが理由を返す
        setNotice(error.code === 'administrator_blocked' ? error.message : TAKEN);
      } else {
        setNotice('管理者になれませんでした。もう一度お試しください。');
      }
    } finally {
      setIsSending(false);
    }
  };

  return (
    <main className="status">
      <title>まだ管理者がいません</title>
      <h2>まだ管理者がいません</h2>
      <p>最初に管理者になった人が、設定画面ですべての設定を登録できます。管理者になれるのは 1 人だけです。</p>
      <p>あなたのユーザー ID：{me}</p>
      {notice && (
        <p className="notice notice-error" role="alert">
          {notice}
        </p>
      )}
      <button type="button" className="btn btn-primary" disabled={isSending} onClick={() => void claim()}>
        管理者になる
      </button>
    </main>
  );
}
