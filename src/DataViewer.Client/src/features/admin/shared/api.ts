import { useQuery } from '@tanstack/react-query';
import { apiGet } from '../../../api/client';

/** サーバーから届く、一覧の中の設定 1 件。 */
export interface Item<T> {
  id: string;
  value: T;
  version: number;
}

/** 管理用の API を読む。 @param path "api/admin/" より後ろ */
export function useAdminQuery<T>(path: string, isEnabled = true) {
  return useQuery({
    queryKey: ['admin', path],
    queryFn: ({ signal }) => apiGet<T>(`api/admin/${path}`, signal),
    enabled: isEnabled,
  });
}
