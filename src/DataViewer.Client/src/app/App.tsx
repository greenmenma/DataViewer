import { QueryClient, QueryClientProvider, type QueryClientConfig } from '@tanstack/react-query';
import { lazy, Suspense, useState } from 'react';
import { createBrowserRouter, Outlet, RouterProvider } from 'react-router';
import { FeedbackProvider } from '../ui/Feedback';
import { Loading } from '../ui/Loading';
import { getBasePath } from './basePath';
import { HomePage } from './HomePage';
import { Layout } from './Layout';
import { SessionProvider, useSession } from './SessionProvider';
import { StatusPage, type StatusKind } from './StatusPage';

// 社内のサーバーが相手なので、ブラウザーのオフライン判定を待たずに呼び出す
const QUERY_OPTIONS: QueryClientConfig = {
  defaultOptions: { queries: { networkMode: 'always', retry: false } },
};

// 設定画面は管理者しか使わないため、開くまで読み込まない
const AdminLayout = lazy(() => import('../features/admin/AdminLayout'));

const createRouter = () =>
  createBrowserRouter(
    [
      {
        element: (
          <FeedbackProvider>
            <Outlet />
          </FeedbackProvider>
        ),
        children: [
          { path: '/', element: <HomePage /> },
          { path: '/admin/*', element: <AdminArea /> },
          { path: '*', element: <MessagePage kind="notFound" name="ページが見つかりません" /> },
        ],
      },
    ],
    { basename: getBasePath() },
  );

export function App() {
  const [queryClient] = useState(() => new QueryClient(QUERY_OPTIONS));
  const [router] = useState(createRouter);
  return (
    <QueryClientProvider client={queryClient}>
      <SessionProvider>
        <RouterProvider router={router} />
      </SessionProvider>
    </QueryClientProvider>
  );
}

function AdminArea() {
  const { isAdministrator } = useSession();
  if (!isAdministrator) {
    return <MessagePage kind="forbidden" name="権限がありません" />;
  }
  return (
    <Suspense fallback={<Loading />}>
      <AdminLayout />
    </Suspense>
  );
}

function MessagePage({ kind, name }: { kind: StatusKind; name: string }) {
  return (
    <Layout screenName={name} crumbs={[{ label: 'ホーム', to: '/' }, { label: name }]}>
      <StatusPage kind={kind} embedded />
    </Layout>
  );
}
