import { useRef, type DragEvent, type PointerEvent } from 'react';
import { clampWidth, placeOf, type PlacedColumn } from './layout';
import type { SortKey } from './types';

export type DropSide = 'before' | 'after';

interface Props {
  placed: PlacedColumn;
  /** 選んでいる見出しに付ける。 */
  id: string | undefined;
  sort: SortKey[];
  dropSide: DropSide | null;
  onSort: (isMultiple: boolean) => void;
  /** ドラッグの途中の幅。null なら元に戻す。 */
  onResizing: (width: number | null) => void;
  onResize: (width: number) => void;
  onDragStart: () => void;
  onDragOver: (side: DropSide) => void;
  onDragEnd: () => void;
  onDrop: () => void;
}

export function HeaderCell(props: Props) {
  const { placed, id, sort, dropSide, onSort, onResizing, onResize, onDragStart, onDragOver, onDragEnd, onDrop } = props;
  const { column, index } = placed;
  const resizing = useRef<{ x: number; width: number } | null>(null);
  const order = sort.findIndex((x) => x.column === column.name);
  const direction = sort[order]?.direction;

  const sideOf = (event: DragEvent<HTMLElement>): DropSide => {
    const { left, width } = event.currentTarget.getBoundingClientRect();
    return event.clientX < left + width / 2 ? 'before' : 'after';
  };
  const move = (event: PointerEvent) => {
    const current = resizing.current;
    if (!current) return;
    current.width = clampWidth(column.width + event.clientX - current.x);
    onResizing(current.width);
  };
  const finish = (isDone: boolean) => {
    const current = resizing.current;
    if (!current) return;
    resizing.current = null;
    onResizing(null);
    if (isDone && current.width !== column.width) onResize(current.width);
  };

  return (
    <div
      id={id}
      className={[
        'grid-head',
        column.type === 'number' && 'grid-head-number',
        column.sortable && 'grid-sortable',
        id && 'grid-active',
        dropSide && `grid-drop-${dropSide}`,
      ].filter(Boolean).join(' ')}
      role="columnheader"
      aria-colindex={index + 1}
      aria-sort={direction && (direction === 'asc' ? 'ascending' : 'descending')}
      title={column.label}
      style={placeOf(index)}
      draggable
      onClick={(e) => column.sortable && onSort(e.shiftKey)}
      onDragStart={(e) => {
        // 幅を変えるつもりの操作で、列を動かさない
        if (resizing.current) {
          e.preventDefault();
          return;
        }
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', column.label);
        onDragStart();
      }}
      onDragOver={(e) => {
        e.preventDefault();
        onDragOver(sideOf(e));
      }}
      onDragEnd={onDragEnd}
      onDrop={(e) => {
        e.preventDefault();
        onDrop();
      }}
    >
      <span className="grid-head-label">{column.label}</span>
      {direction && (
        <span className="grid-sort">
          <span aria-hidden="true">{direction === 'asc' ? '▲' : '▼'}</span>
          {sort.length > 1 && <span>{order + 1}</span>}
        </span>
      )}
      <span
        className="grid-resize"
        onClick={(e) => e.stopPropagation()}
        onPointerDown={(e) => {
          if (e.button !== 0) return;
          e.currentTarget.setPointerCapture(e.pointerId);
          resizing.current = { x: e.clientX, width: column.width };
        }}
        onPointerMove={move}
        onPointerUp={() => finish(true)}
        onPointerCancel={() => finish(false)}
      />
    </div>
  );
}
