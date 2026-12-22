import { useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { EditBuffer } from '../src/grid/edit/EditBuffer';
import { Grid, type GridEditProps } from '../src/grid/Grid';
import { RowSource, type CellValue } from '../src/grid/RowSource';
import type { ColumnType, GridColumn, SortKey } from '../src/grid/types';
import '../src/styles/tokens.css';
import '../src/styles/base.css';

// 発行物には含めない、性能測定だけの画面。?rows= で行数、?edit=1 で編集中（1,000 行を変更済み）にする
const params = new URLSearchParams(location.search);
const ROWS = Number(params.get('rows') ?? 100_000);
const IS_EDITING = params.get('edit') === '1';
const DELAY_MS = 50;
const TYPES: ColumnType[] = ['text', 'number', 'date', 'text', 'number'];
const FORMATS: Partial<Record<ColumnType, string>> = { number: '#,##0.00' };

const COLUMNS = Array.from({ length: 30 }, (_, i): GridColumn => {
  const type = TYPES[i % TYPES.length]!;
  return { name: `C${i}`, label: `列 ${i + 1}`, type, format: FORMATS[type] ?? null, width: 110, pinned: i < 2, sortable: true };
});

const valueOf = (row: number, column: number): CellValue => {
  switch (TYPES[column % TYPES.length]) {
    case 'number':
      return String((row * 7919 + column) % 1_000_003) + '.5';
    case 'date':
      return `2026-${String((row % 12) + 1).padStart(2, '0')}-${String((row % 28) + 1).padStart(2, '0')}`;
    default:
      return `架空の値 ${row}-${column}`;
  }
};

function Bench() {
  const [sort, setSort] = useState<SortKey[]>([]);
  const source = useMemo(() => {
    const created = new RowSource({
      fields: COLUMNS.map((x) => x.name),
      blockSize: 200,
      maxRows: 300_000,
      load: async ({ offset, limit }) => {
        await new Promise((resolve) => setTimeout(resolve, DELAY_MS));
        const count = Math.min(limit, ROWS - offset);
        return {
          rows: Array.from({ length: count }, (_, i) => COLUMNS.map((_, c) => valueOf(offset + i, c))),
          nextAfter: String(offset + count),
          hasMore: offset + count < ROWS,
        };
      },
    });
    created.setTotal(ROWS);
    return created;
  }, []);
  const edit = useMemo((): GridEditProps | undefined => {
    if (!IS_EDITING) return undefined;
    const buffer = new EditBuffer();
    // 画面全体に散らばった変更と削除
    for (let i = 0; i < 1000; i++) {
      const row = Math.floor((i * ROWS) / 1000);
      if (i % 10 === 0) buffer.deleteRow(`r${row}`);
      else buffer.setCell(`r${row}`, `C${i % 30}`, `変更 ${i}`, valueOf(row, i % 30));
    }
    const names = new Set(COLUMNS.map((x) => x.name));
    return { buffer, editableColumns: names, insertColumns: names, validation: {}, rowIdOf: (row) => `r${row}` };
  }, []);
  return <Grid label="性能測定" columns={COLUMNS} source={source} sort={sort} onSortChange={setSort} onColumnResize={() => {}} onColumnMove={() => {}} edit={edit} />;
}

createRoot(document.getElementById('root')!).render(<Bench />);
