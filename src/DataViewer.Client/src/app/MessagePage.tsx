import { Layout } from './Layout';
import { StatusPage, type StatusKind } from './StatusPage';

/** 共通レイアウトの中で、表示できない理由だけを伝える画面。 */
export function MessagePage({ kind, name }: { kind: StatusKind; name: string }) {
  return (
    <Layout screenName={name} crumbs={[{ label: 'ホーム', to: '/' }, { label: name }]}>
      <StatusPage kind={kind} embedded />
    </Layout>
  );
}
