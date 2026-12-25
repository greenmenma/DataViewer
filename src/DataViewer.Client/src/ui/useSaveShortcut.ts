import { useEffect, useRef } from 'react';

/** Ctrl+S（Mac は ⌘S）で保存する。ブラウザーの「ページを保存」は、保存できないときも出さない。 */
export function useSaveShortcut(save: () => void): void {
  const latest = useRef(save);
  useEffect(() => {
    latest.current = save;
  });
  useEffect(() => {
    const handle = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || e.key.toLowerCase() !== 's') return;
      e.preventDefault();
      // 押し続けたとき、日本語の変換中、確認のダイアログを出している間は保存しない
      if (e.repeat || e.isComposing || document.querySelector('dialog[open]')) return;
      latest.current();
    };
    // 入力中のセルはキー操作を外へ伝えないため、先に受け取る
    document.addEventListener('keydown', handle, true);
    return () => document.removeEventListener('keydown', handle, true);
  }, []);
}
