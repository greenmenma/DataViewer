import { useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react';
import type { GridColumn } from '../types';

/** 確定したあとに移る向き。null なら移らない。 */
export type CommitMove = 'down' | 'next' | 'previous' | null;

interface CellEditorProps {
  column: GridColumn;
  /** 編集中なら、編集を始めたときの文字。選んでいるだけなら null。 */
  editing: string | null;
  /** 読み上げに使う、セルの値と状態。 */
  description: string;
  /** 選択肢の値と表示名。あれば一覧から選ぶ。 */
  options: ReadonlyMap<string, string> | undefined;
  /** 一覧の要素。フォーカスを戻す先。 */
  scroller: HTMLElement | null;
  /** 文字の入力や変換で編集を始める。始められなければ false。 */
  onStart: (text: string) => boolean;
  onCommit: (text: string, move: CommitMove) => void;
  onCancel: () => void;
}

/**
 * 選んだセルに重ねる入力欄。
 * 選んでいるだけのときも透明な入力欄にフォーカスを置き、日本語を 1 文字目から変換できるようにする。
 * 文字と数値は、変換が途切れないよう、選択中と編集中で同じ要素を使う。
 */
export function CellEditor({ column, editing, description, options, scroller, onStart, onCommit, onCancel }: CellEditorProps) {
  const ref = useRef<HTMLInputElement & HTMLSelectElement>(null);
  const element = () => ref.current as HTMLElement | null;
  const [draft, setDraft] = useState(editing ?? '');
  const [started, setStarted] = useState(editing);
  const isOpen = editing !== null;
  // 確定か取り消しの後に、フォーカスが外れても二度確定しない
  const closed = useRef(false);

  if (editing !== started) {
    setStarted(editing);
    setDraft(editing ?? '');
    closed.current = false;
  }

  const kind = !isOpen ? 'text' : options ? 'select' : column.type === 'date' ? 'date' : column.type === 'dateTime' ? 'dateTime' : 'text';

  // 選んだセルが変わったら、一覧にフォーカスがあるときだけ入力欄へ移す
  useLayoutEffect(() => {
    const element = ref.current;
    const focused = document.activeElement;
    if (element && scroller && (focused === scroller || focused === document.body || scroller.contains(focused))) {
      element.focus({ preventScroll: true });
    }
    return () => {
      // 入力欄が消えるときは、一覧にフォーカスを戻す
      if (element && document.activeElement === element) scroller?.focus({ preventScroll: true });
    };
  }, [scroller, kind]);

  // 編集を始めたら、文字の最後にカーソルを置く
  useLayoutEffect(() => {
    const input = element();
    if (isOpen && input instanceof HTMLInputElement && input.type === 'text') {
      input.setSelectionRange(input.value.length, input.value.length);
    }
  }, [isOpen]);

  const finish = (move: CommitMove, text = draft) => {
    if (closed.current) return;
    closed.current = true;
    onCommit(text, move);
  };

  const handleKeyDown = (event: KeyboardEvent) => {
    // 選んでいるだけのときと変換中は、一覧の操作に任せる
    if (!isOpen || event.nativeEvent.isComposing) return;
    event.stopPropagation();
    if (event.key === 'Enter') {
      event.preventDefault();
      finish('down');
    } else if (event.key === 'Tab') {
      event.preventDefault();
      finish(event.shiftKey ? 'previous' : 'next');
    } else if (event.key === 'Escape') {
      event.preventDefault();
      closed.current = true;
      onCancel();
    }
  };

  const common = {
    ref,
    className: `grid-editor${isOpen ? ' grid-editor-open' : ''}`,
    'aria-label': column.label,
    'aria-description': isOpen ? undefined : description,
    onKeyDown: handleKeyDown,
    onBlur: () => {
      if (isOpen) finish(null);
    },
  };

  if (kind === 'select') {
    return (
      <select
        {...common}
        value={draft}
        onChange={(e) => {
          setDraft(e.target.value);
          finish(null, e.target.value);
        }}
      >
        <option value="">（空）</option>
        {[...options!].map(([value, label]) => (
          <option key={value} value={value}>
            {label}
          </option>
        ))}
        {draft !== '' && !options!.has(draft) && <option value={draft}>{draft}</option>}
      </select>
    );
  }
  if (kind === 'date' || kind === 'dateTime') {
    return (
      <input
        {...common}
        type={kind === 'date' ? 'date' : 'datetime-local'}
        step={kind === 'dateTime' ? 1 : undefined}
        value={kind === 'date' ? draft.slice(0, 10) : draft.slice(0, 19)}
        onChange={(e) => setDraft(e.target.value)}
      />
    );
  }
  return (
    <input
      {...common}
      type="text"
      autoComplete="off"
      spellCheck={false}
      value={draft}
      onCompositionStart={() => {
        if (!isOpen) onStart('');
      }}
      onCompositionEnd={() => {
        // 編集できないセルで変換した文字は捨てる
        if (!isOpen) setDraft('');
      }}
      onChange={(e) => {
        const text = e.target.value;
        setDraft(text);
        if (!isOpen && text !== '' && !(e.nativeEvent as InputEvent).isComposing && !onStart(text)) setDraft('');
      }}
    />
  );
}
