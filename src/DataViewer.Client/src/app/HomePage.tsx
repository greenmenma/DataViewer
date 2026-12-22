import { Layout } from './Layout';
import { useSession } from './SessionProvider';

export function HomePage() {
  const { isAdministrator } = useSession();
  return (
    <Layout screenName="メニュー" crumbs={[{ label: 'ホーム' }]}>
      <section className="empty">
        <h2>表示できるメニューがありません</h2>
        <p>
          {isAdministrator
            ? 'メニューを登録すると、ここに並びます。登録する画面は準備中です。'
            : '必要なメニューがある場合は、システム管理者に依頼してください。'}
        </p>
      </section>
    </Layout>
  );
}
