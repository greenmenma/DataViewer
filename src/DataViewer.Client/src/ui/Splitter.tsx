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

const COLUMN_STEP = 20;

interface ColumnSplitterProps {
  label: string;
  /** 右の部分の幅。 */
  value: number;
  min: number;
  max: number;
  onChange: (value: number) => void;
}

/** 左右に並ぶ 2 つの部分の境界。右の部分の幅を、ドラッグか左右の矢印で変える。 */
export function ColumnSplitter({ label, value, min, max, onChange }: ColumnSplitterProps) {
  const start = useRef<{ x: number; value: number } | null>(null);
  const change = (next: number) => onChange(Math.round(Math.max(min, Math.min(next, max))));
  return (
    <div
      className="column-splitter"
      role="separator"
      aria-label={label}
      aria-orientation="vertical"
      aria-valuemin={min}
      aria-valuemax={max}
      aria-valuenow={value}
      aria-valuetext={`右側の幅 ${value}px`}
      tabIndex={0}
      onKeyDown={(e: KeyboardEvent) => {
        const next = { ArrowLeft: value + COLUMN_STEP, ArrowRight: value - COLUMN_STEP, Home: max, End: min }[e.key];
        if (next === undefined) return;
        e.preventDefault();
        change(next);
      }}
      onPointerDown={(e: PointerEvent) => {
        if (e.button !== 0) return;
        e.currentTarget.setPointerCapture(e.pointerId);
        start.current = { x: e.clientX, value };
      }}
      onPointerMove={(e: PointerEvent) => {
        // 境界を左へ動かすと、右の部分が広がる
        if (start.current) change(start.current.value + start.current.x - e.clientX);
      }}
      onPointerUp={() => (start.current = null)}
      onPointerCancel={() => (start.current = null)}
    />
  );
}
