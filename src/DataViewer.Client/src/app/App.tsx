import { QueryClient, QueryClientProvider, type QueryClientConfig } from '@tanstack/react-query';
import { useState } from 'react';
import { BrowserRouter, Route, Routes } from 'react-router';
import { getBasePath } from './basePath';
import { HomePage } from './HomePage';
import { Layout } from './Layout';
import { SessionProvider } from './SessionProvider';
import { StatusPage } from './StatusPage';

// 社内のサーバーが相手なので、ブラウザーのオフライン判定を待たずに呼び出す
const QUERY_OPTIONS: QueryClientConfig = { defaultOptions: { queries: { networkMode: 'always' } } };

export function App() {
  const [queryClient] = useState(() => new QueryClient(QUERY_OPTIONS));
  return (
    <QueryClientProvider client={queryClient}>
      <SessionProvider>
        <BrowserRouter basename={getBasePath()}>
          <Routes>
            <Route path="/" element={<HomePage />} />
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        </BrowserRouter>
      </SessionProvider>
    </QueryClientProvider>
  );
}

function NotFoundPage() {
  const name = 'ページが見つかりません';
  return (
    <Layout screenName={name} crumbs={[{ label: 'ホーム', to: '/' }, { label: name }]}>
      <StatusPage kind="notFound" embedded />
    </Layout>
  );
}
