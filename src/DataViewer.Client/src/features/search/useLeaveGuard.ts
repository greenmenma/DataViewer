import { createElement, useCallback, useEffect, useRef } from 'react';
import { useBlocker } from 'react-router';
import { useFeedback } from '../../ui/Feedback';

/** 未保存の変更があるとき、画面の移動、再検索、タブを閉じる操作を確かめる。 */
export function useLeaveGuard(when: boolean): { confirmLeave(action: string): Promise<boolean> } {
  const { confirm } = useFeedback();
  const isGuarding = useRef(when);
  useEffect(() => {
    isGuarding.current = when;
    if (!when) return;
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [when]);

  const confirmLeave = useCallback(
    (action: string) =>
      confirm({
        title: '保存していない変更があります',
        body: createElement('p', null, `${action}すると、保存していない変更は消えます。`),
        action: `変更を破棄して${action}`,
        cancel: '編集を続ける',
        isDanger: true,
      }),
    [confirm],
  );

  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) =>
      isGuarding.current && currentLocation.pathname + currentLocation.search !== nextLocation.pathname + nextLocation.search,
  );
  const latest = useRef(blocker);
  useEffect(() => {
    latest.current = blocker;
  });
  useEffect(() => {
    if (blocker.state !== 'blocked') return;
    void confirmLeave('移動').then((canLeave) => (canLeave ? latest.current.proceed?.() : latest.current.reset?.()));
  }, [blocker.state, confirmLeave]);

  return { confirmLeave };
}
