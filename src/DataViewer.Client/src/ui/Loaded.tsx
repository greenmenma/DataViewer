import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApiError } from '../api/client';
import { StatusPage, type StatusKind } from '../app/StatusPage';
import { Loading } from './Loading';

interface LoadedProps<T> {
  query: UseQueryResult<T>;
  children: (data: T) => ReactNode;
}

/** 読み込めたら中身を、だめなら理由を表示する。一度読み込めた後の失敗では、表示を消さない。 */
export function Loaded<T>({ query, children }: LoadedProps<T>) {
  const { data, error, refetch } = query;
  if (data !== undefined) {
    return children(data);
  }
  if (!error) {
    return <Loading />;
  }
  const apiError = error instanceof ApiError ? error : undefined;
  const kind = kindOf(apiError?.status);
  return (
    <StatusPage
      embedded
      kind={kind}
      traceId={kind === 'error' ? apiError?.traceId : undefined}
      onRetry={kind === 'error' || kind === 'offline' ? () => void refetch() : undefined}
    />
  );
}

function kindOf(status?: number): StatusKind {
  switch (status) {
    case 0:
      return 'offline';
    case 403:
      return 'forbidden';
    case 404:
      return 'notFound';
    default:
      return 'error';
  }
}
