import { useId, useLayoutEffect, useRef, type KeyboardEvent, type ReactNode } from 'react';

export interface TabItem<K extends string> {
  key: K;
  name: string;
  hasError?: boolean;
  content: ReactNode;
}

interface TabsProps<K extends string> {
  label: string;
  items: TabItem<K>[];
  selected: K;
  onSelect: (key: K) => void;
}

/** 内容を切り替えるタブ。隠れている内容も残すため、入力は消えない。 */
export function Tabs<K extends string>({ label, items, selected, onSelect }: TabsProps<K>) {
  const id = useId();
  const list = useRef<HTMLDivElement>(null);
  const shown = useRef(selected);

  // 下までスクロールしたまま切り替えても、内容の先頭から見せる
  useLayoutEffect(() => {
    if (shown.current === selected) return;
    shown.current = selected;
    const panel = document.getElementById(`${id}-panel-${selected}`)!;
    if (panel.getBoundingClientRect().top < list.current!.getBoundingClientRect().bottom) {
      panel.scrollIntoView({ block: 'start' });
    }
  }, [id, selected]);

  const move = (e: KeyboardEvent) => {
    const index = items.findIndex((x) => x.key === selected);
    const last = items.length - 1;
    const next = { ArrowRight: index === last ? 0 : index + 1, ArrowLeft: index === 0 ? last : index - 1, Home: 0, End: last }[e.key];
    if (next !== undefined) {
      e.preventDefault();
      onSelect(items[next]!.key);
      document.getElementById(`${id}-tab-${items[next]!.key}`)?.focus();
    }
  };

  return (
    <>
      <div ref={list} className="tabs tab-list" role="tablist" aria-label={label} onKeyDown={move}>
        {items.map(({ key, name, hasError }) => (
          <button
            key={key}
            id={`${id}-tab-${key}`}
            type="button"
            role="tab"
            aria-selected={key === selected}
            aria-controls={`${id}-panel-${key}`}
            tabIndex={key === selected ? 0 : -1}
            onClick={() => onSelect(key)}
          >
            {name}
            {hasError && (
              <>
                <span className="tab-error" aria-hidden="true">
                  !
                </span>
                <span className="visually-hidden">（入力の誤りあり）</span>
              </>
            )}
          </button>
        ))}
      </div>
      {items.map(({ key, name, content }) => (
        <div key={key} id={`${id}-panel-${key}`} role="tabpanel" aria-label={name} hidden={key !== selected}>
          {content}
        </div>
      ))}
    </>
  );
}
