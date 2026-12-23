import { QueryClient, QueryClientProvider, type QueryClientConfig } from '@tanstack/react-query';
import { lazy, Suspense, useState } from 'react';
import { createBrowserRouter, Outlet, RouterProvider } from 'react-router';
import { RegisteredPage } from '../features/menu/MenuPage';
import { PrintPage } from '../features/print/PrintPage';
import { FeedbackProvider } from '../ui/Feedback';
import { Loading } from '../ui/Loading';
import { getBasePath } from './basePath';
import { MessagePage } from './MessagePage';
import { SessionProvider, useSession } from './SessionProvider';
import { StatusPage } from './StatusPage';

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
        // 画面の処理が失敗しても、何も表示されない状態にしない
        errorElement: <StatusPage kind="error" onRetry={() => window.location.reload()} />,
        children: [
          { path: '/admin/*', element: <AdminArea /> },
          { path: '/print/:jobId', element: <PrintPage /> },
          { path: '*', element: <RegisteredPage /> },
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
