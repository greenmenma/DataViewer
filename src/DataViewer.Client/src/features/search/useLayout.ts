import { useEffect, useMemo, useRef, useState } from 'react';
import { apiSend } from '../../api/client';
import { useFeedback } from '../../ui/Feedback';
import { mergeLayout } from './mergeLayout';
import { screenPath, type GridLayoutData, type SearchScreen } from './types';

const SAVE_DELAY_MS = 1000;

/** 列と並び順の表示設定。変えたら、少し待ってから自動で保存する。 */
export function useLayout(screen: SearchScreen, initial: GridLayoutData | null) {
  const { toast } = useFeedback();
  const [saved, setSaved] = useState(initial);
  // 管理者が列を変えても、そのたびに今の列へ合わせる
  const layout = useMemo(() => mergeLayout(screen, saved), [screen, saved]);
  const path = `${screenPath(screen.id)}/layouts/current`;

  const pending = useRef<GridLayoutData | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);
  const queue = useRef(Promise.resolve());

  const flush = (keepalive = false) => {
    clearTimeout(timer.current);
    const body = pending.current;
    if (!body) return;
    pending.current = null;
    const send = () => apiSend('PUT', path, body, { keepalive }).catch(() => toast('表示設定を保存できませんでした'));
    // 画面を離れるときは、前の保存を待つ時間がない
    if (keepalive) void send();
    else queue.current = queue.current.then(send).then(() => {});
  };

  const latestFlush = useRef(flush);
  useEffect(() => {
    latestFlush.current = flush;
  });
  useEffect(() => {
    const leave = () => latestFlush.current(true);
    window.addEventListener('pagehide', leave);
    return () => {
      window.removeEventListener('pagehide', leave);
      leave();
    };
  }, []);

  return {
    layout,
    change: (next: GridLayoutData) => {
      const merged = mergeLayout(screen, next);
      setSaved(merged);
      pending.current = merged;
      clearTimeout(timer.current);
      timer.current = setTimeout(() => latestFlush.current(), SAVE_DELAY_MS);
    },
    /** 管理者が決めた初期状態に戻す。 */
    reset: () => {
      clearTimeout(timer.current);
      pending.current = null;
      setSaved(null);
      queue.current = queue.current
        .then(() => apiSend('DELETE', path))
        .catch(() => toast('表示設定を初期状態に戻したことを保存できませんでした'))
        .then(() => {});
    },
  };
}
