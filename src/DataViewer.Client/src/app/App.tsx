import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { BrowserRouter, Route, Routes } from 'react-router';
import { getBasePath } from './basePath';
import { HomePage } from './HomePage';
import { Layout } from './Layout';
import { SessionProvider } from './SessionProvider';
import { StatusPage } from './StatusPage';

export function App() {
  const [queryClient] = useState(() => new QueryClient());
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
