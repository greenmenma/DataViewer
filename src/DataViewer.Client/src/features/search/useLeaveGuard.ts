import { createElement, useCallback, useEffect, useRef } from 'react';
import { useBlocker } from 'react-router';
import { useFeedback } from '../../ui/Feedback';

/**
 * 未保存の変更があるとき、画面の移動、再検索、タブを閉じる操作を確かめる。
 * @param save 保存できたら true を返す。
 */
export function useLeaveGuard(when: boolean, save: () => Promise<boolean>): { confirmLeave(action: string): Promise<boolean> } {
  const { choose } = useFeedback();
  const latestSave = useRef(save);
  useEffect(() => {
    latestSave.current = save;
  });
  const isGuarding = useRef(when);
  useEffect(() => {
    isGuarding.current = when;
    if (!when) return;
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [when]);

  const confirmLeave = useCallback(
    async (action: string) => {
      const choice = await choose({
        title: '保存していない変更があります',
        body: createElement('p', null, `このまま${action}すると、保存していない変更は消えます。`),
        action: `変更を破棄して${action}`,
        recommended: `保存して${action}`,
        cancel: '編集を続ける',
        isDanger: true,
      });
      return choice === 'recommended' ? latestSave.current() : choice === 'action';
    },
    [choose],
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
