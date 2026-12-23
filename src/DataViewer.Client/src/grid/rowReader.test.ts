import { EditBuffer } from './edit/EditBuffer';
import type { GridEditProps } from './Grid';
import { createRowReader } from './rowReader';
import { RowSource } from './RowSource';

it('行の読み手は、追加した行を先に数え、控えの値を優先する', async () => {
  const source = new RowSource({
    fields: ['ID', 'DAY'],
    load: async () => ({ rows: [['1', '2026-12-01'], ['2', '2026-12-02']], nextAfter: null, hasMore: false }),
    blockSize: 100,
    maxRows: 1000,
  });
  source.setRange(0, 1);
  await vi.waitFor(() => expect(source.getRow(1)).toBeDefined());
  const buffer = new EditBuffer();
  const inserted = buffer.addRow();
  const edit: GridEditProps = {
    buffer,
    editableColumns: new Set(['DAY']),
    insertColumns: new Set(['ID', 'DAY']),
    validation: { DAY: { required: true, maxLength: null, min: null, max: null } },
    rowIdOf: (row) => `r${row}`,
    rowKeyOf: (row) => `k${row}`,
  };

  const reader = createRowReader(source, edit);

  expect(reader.extra).toBe(1);
  expect(reader.count).toBe(3);
  expect(reader.idOf(0)).toBe(inserted);
  expect(reader.idOf(2)).toBe('r1');
  expect(reader.valueOf(0, 'DAY')).toBeNull();
  expect(reader.valueOf(2, 'DAY')).toBe('2026-12-02');
  expect(reader.isLoaded(2)).toBe(true);
  expect(reader.isLoaded(5)).toBe(false);
  expect(reader.valueOf(5, 'DAY')).toBeUndefined();

  reader.write(2, 'DAY', 'date', '2026-12-09', edit.validation.DAY);
  // 控えが変わったら、読み手を作り直す
  const next = createRowReader(source, edit);
  expect(next.valueOf(2, 'DAY')).toBe('2026-12-09');
  expect(next.originalOf(2, 'DAY')).toBe('2026-12-02');
  expect(buffer.rowOf('r1')).toMatchObject({ key: 'k1', row: { ID: '2', DAY: '2026-12-02' } });

  reader.write(2, 'DAY', 'date', null, edit.validation.DAY);
  expect(buffer.errorOf('r1', 'DAY')).toBe('入力してください。');
});
