import { useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';

const STEP = 24;

interface SplitterProps {
  label: string;
  /** 上の部分の、いちばん低い高さ。 */
  min: number;
  /** 上の部分の高さを変える。 */
  onChange: (height: number) => void;
}

/** 上下に並ぶ 2 つの部分の境界。直前にある要素の高さを、ドラッグか上下の矢印で変える。 */
export function Splitter({ label, min, onChange }: SplitterProps) {
  const ref = useRef<HTMLDivElement>(null);
  const start = useRef<{ y: number; height: number } | null>(null);
  const [height, setHeight] = useState<number>();

  const measure = () => {
    const top = ref.current!.previousElementSibling!.getBoundingClientRect().height;
    // 下の部分も、数行は見えるように残す
    const max = Math.max(min, ref.current!.parentElement!.getBoundingClientRect().height - 180);
    return { top, max };
  };
  const change = (next: number) => {
    const value = Math.round(Math.max(min, Math.min(next, measure().max)));
    setHeight(value);
    onChange(value);
  };

  return (
    <div
      ref={ref}
      className="splitter"
      role="separator"
      aria-label={label}
      aria-orientation="horizontal"
      aria-valuemin={min}
      aria-valuenow={height ?? min}
      tabIndex={0}
      onKeyDown={(e: KeyboardEvent) => {
        if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
        e.preventDefault();
        change(measure().top + (e.key === 'ArrowDown' ? STEP : -STEP));
      }}
      onPointerDown={(e: PointerEvent) => {
        if (e.button !== 0) return;
        e.currentTarget.setPointerCapture(e.pointerId);
        start.current = { y: e.clientY, height: measure().top };
      }}
      onPointerMove={(e: PointerEvent) => {
        if (start.current) change(start.current.height + e.clientY - start.current.y);
      }}
      onPointerUp={() => (start.current = null)}
      onPointerCancel={() => (start.current = null)}
    />
  );
}
