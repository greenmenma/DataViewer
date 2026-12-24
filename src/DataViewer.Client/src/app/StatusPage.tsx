import { useEffect } from 'react';

export type StatusKind = 'denied' | 'noUserId' | 'forbidden' | 'notFound' | 'error' | 'offline';

const MESSAGES: Record<StatusKind, { title: string; heading: string; body: string }> = {
  denied: {
    title: '利用できません',
    heading: 'このシステムを利用できません',
    body: '利用するには、システム管理者に許可を依頼してください。',
  },
  noUserId: {
    title: '利用できません',
    heading: 'ユーザー ID を確かめられません',
    body: 'ログインの情報からユーザー ID を取り出せませんでした。システム管理者に、問い合わせ番号を伝えて、認証の設定を確かめるよう依頼してください。',
  },
  forbidden: {
    title: '権限がありません',
    heading: 'この画面を表示する権限がありません',
    body: '必要な場合は、システム管理者に依頼してください。',
  },
  notFound: {
    title: 'ページが見つかりません',
    heading: 'ページが見つかりません',
    body: 'URL が変わったか、削除された可能性があります。ホームから開き直してください。',
  },
  error: {
    title: 'エラー',
    heading: '画面を表示できません',
    body: '時間をおいて、もう一度読み込んでください。続く場合は、問い合わせ番号をシステム管理者に伝えてください。',
  },
  offline: {
    title: 'エラー',
    heading: 'サーバーに接続できません',
    body: 'ネットワークの接続を確かめてから、もう一度読み込んでください。',
  },
};

interface StatusPageProps {
  kind: StatusKind;
  traceId?: string;
  /** 利用できないとき、管理者に伝える本人のユーザー ID。 */
  userId?: string;
  onRetry?: () => void;
  /** 本文の下に出すお知らせ。 */
  notice?: string;
  /** 共通レイアウトの中に表示する。タイトルはレイアウトが決める。 */
  embedded?: boolean;
}

export function StatusPage({ kind, traceId, userId, onRetry, notice, embedded = false }: StatusPageProps) {
  const { title, heading, body } = MESSAGES[kind];
  const Container = embedded ? 'section' : 'main';

  useEffect(() => {
    if (!embedded) {
      document.title = title;
    }
  }, [embedded, title]);

  return (
    <Container className={embedded ? 'status status-embedded' : 'status'}>
      <h2>{heading}</h2>
      <p>{body}</p>
      {userId && <p>あなたのユーザー ID：{userId}</p>}
      {notice && (
        <p className="notice notice-warn" role="alert">
          {notice}
        </p>
      )}
      {traceId && (
        <dl className="status-trace">
          <dt>問い合わせ番号</dt>
          <dd>{traceId}</dd>
        </dl>
      )}
      {onRetry && (
        <button type="button" className="btn btn-primary" onClick={onRetry}>
          もう一度読み込む
        </button>
      )}
    </Container>
  );
}
