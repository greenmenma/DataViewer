import { useEffect, useState } from 'react';

const DELAY_MS = 300;

/** すぐ終わる読み込みでちらつかないよう、少し待ってから表示する。 */
export function Loading() {
  const [isVisible, setIsVisible] = useState(false);
  useEffect(() => {
    const timer = setTimeout(() => setIsVisible(true), DELAY_MS);
    return () => clearTimeout(timer);
  }, []);
  return (
    <p className="loading" role="status">
      {isVisible && '読み込み中…'}
    </p>
  );
}
