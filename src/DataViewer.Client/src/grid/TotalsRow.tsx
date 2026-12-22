import { formatCell } from './cells';
import { placeOf, type ColumnLayout, type PlacedColumn } from './layout';
import type { CellValue } from './RowSource';
import type { GridColumn } from './types';

export type GridTotal = {
  /** 合計、平均など。 */
  label: string;
} & (
  | { state: 'loading' | 'error' }
  | {
      state: 'ready';
      value: CellValue;
      /** 件数なら、列の書式を使わない。 */
      isCount?: boolean;
    }
);

function textOf(total: GridTotal, column: GridColumn): string {
  switch (total.state) {
    case 'loading':
      return '計算中';
    case 'error':
      return '計算できません';
    case 'ready':
      return formatCell(total.value, total.isCount ? { ...column, type: 'number', format: '#,##0' } : column);
  }
}

/** 一覧の下に固定して出す、検索結果全体の集計。 */
export function TotalsRow({ layout, totals, rowIndex }: {
  layout: ColumnLayout;
  totals: Record<string, GridTotal>;
  /** 読み上げ用の行番号。 */
  rowIndex: number;
}) {
  const cell = ({ column, index }: PlacedColumn) => {
    const total = totals[column.name];
    return (
      <div
        key={column.name}
        className={`grid-cell grid-total ${total && total.state !== 'ready' ? 'grid-total-waiting' : ''}`}
        role="gridcell"
        aria-colindex={index + 1}
        style={placeOf(index)}
      >
        {total && (
          <>
            <small>{total.label}</small> <span>{textOf(total, column)}</span>
          </>
        )}
      </div>
    );
  };
  return (
    <div className="grid-totals" role="row" aria-rowindex={rowIndex}>
      <div className="grid-pinned">{layout.pinned.map(cell)}</div>
      {layout.scrolling.map(cell)}
    </div>
  );
}
