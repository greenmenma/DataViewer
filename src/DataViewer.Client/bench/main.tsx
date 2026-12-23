import { useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { EditBuffer } from '../src/grid/edit/EditBuffer';
import { dayOf, rangeOf } from '../src/gantt/dates';
import { GanttPane } from '../src/gantt/GanttPane';
import type { GanttInfo, SearchColumn } from '../src/features/search/types';
import { Grid, type GridEditProps } from '../src/grid/Grid';
import { useRowReader } from '../src/grid/rowReader';
import { RowSource, type CellValue } from '../src/grid/RowSource';
import type { ColumnType, GridColumn, SortKey } from '../src/grid/types';
import '../src/styles/tokens.css';
import '../src/styles/base.css';

// 発行物には含めない、性能測定だけの画面。?rows= で行数、?edit=1 で編集中（1,000 行を変更済み）、?gantt=1 でガントも出す
const params = new URLSearchParams(location.search);
const ROWS = Number(params.get('rows') ?? 100_000);
const IS_EDITING = params.get('edit') === '1';
const HAS_GANTT = params.get('gantt') === '1';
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

// 日付の列（C2、C7、C12）を使う線 2 本とマイルストーン 1 つ
const GANTT: GanttInfo = {
  unit: 'day',
  bars: [
    { start: 'C2', end: 'C7', label: 'C0', color: 'green', colorRules: [{ column: 'C1', value: '架空の値 1-1', color: 'gray' }] },
    { start: 'C7', end: 'C12', label: null, color: 'blue', colorRules: [] },
  ],
  milestones: [{ date: 'C12', shape: 'diamond', color: 'orange', colorRules: [] }],
};
const TODAY = dayOf('2026-06-15')!;
const RANGE = rangeOf({ min: '2026-01-01', max: '2026-12-28' }, [], TODAY);

function Bench() {
  const [sort, setSort] = useState<SortKey[]>([]);
  const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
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
  const grid = (
    <Grid
      label="性能測定"
      columns={COLUMNS}
      source={source}
      sort={sort}
      onSortChange={setSort}
      onColumnResize={() => {}}
      onColumnMove={() => {}}
      edit={edit}
      onScroller={setScroller}
    />
  );
  if (!HAS_GANTT) return grid;
  return (
    <div style={{ display: 'flex', height: '100%' }}>
      <div style={{ flex: 1, minWidth: 0 }}>{grid}</div>
      <div style={{ width: 520 }}>
        <BenchGantt source={source} edit={edit} scroller={scroller} />
      </div>
    </div>
  );
}

function BenchGantt({ source, edit, scroller }: { source: RowSource; edit: GridEditProps | undefined; scroller: HTMLDivElement | null }) {
  const reader = useRowReader(source, edit);
  return (
    <GanttPane
      gantt={GANTT}
      columns={COLUMNS as unknown as SearchColumn[]}
      reader={reader}
      scroller={scroller}
      range={RANGE}
      unit="day"
      today={TODAY}
      bottom={0}
      buffer={edit?.buffer}
    />
  );
}

createRoot(document.getElementById('root')!).render(<Bench />);
