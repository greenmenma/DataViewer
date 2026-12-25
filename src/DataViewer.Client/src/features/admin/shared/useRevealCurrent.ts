import { useEffect, useRef } from 'react';

/** 選んでいる項目が一覧の外に隠れていたら、見えるところまでスクロールする。 */
export function useRevealCurrent<T extends HTMLElement>(key: string | undefined) {
  const ref = useRef<T>(null);
  useEffect(() => {
    ref.current?.querySelector('[aria-current]')?.scrollIntoView?.({ block: 'nearest' });
  }, [key]);
  return ref;
}
