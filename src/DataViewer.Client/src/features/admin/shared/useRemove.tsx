import { useQueryClient } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApiError, apiSend } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';

interface RemoveOptions {
  /** 版番号まで含めた、削除の API。 */
  path: string;
  name: string;
  /** 一緒に消えるものなど、確認に添える説明。 */
  note?: ReactNode;
  onRemoved: () => void;
}

/** 確認してから設定を削除する。使われているときは、使っている場所を知らせる。 */
export function useRemove() {
  const { toast, confirm } = useFeedback();
  const queryClient = useQueryClient();

  return async ({ path, name, note, onRemoved }: RemoveOptions) => {
    const isAccepted = await confirm({
      title: `「${name}」を削除しますか？`,
      body: note ?? <p>削除した設定は「履歴と記録」から戻せます。</p>,
      action: '削除',
      isDanger: true,
    });
    if (!isAccepted) {
      return;
    }
    try {
      await apiSend('DELETE', path);
      toast('削除しました');
      await queryClient.invalidateQueries();
      onRemoved();
    } catch (error) {
      if (!(error instanceof ApiError)) {
        throw error;
      }
      const isConflict = error.code === 'settings_conflict';
      await confirm({
        title: '削除できません',
        body: <p>{isConflict ? 'ほかの管理者が先に変更しました。内容を確かめて、もう一度削除してください。' : error.message}</p>,
      });
      if (isConflict) {
        await queryClient.invalidateQueries();
      }
    }
  };
}
