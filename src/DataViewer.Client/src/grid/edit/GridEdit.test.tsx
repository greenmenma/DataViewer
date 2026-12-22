import { act, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Grid, type GridEditProps } from '../Grid';
import { RowSource, type CellValue } from '../RowSource';
import type { GridColumn } from '../types';
import { EditBuffer } from './EditBuffer';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 600 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const COLUMNS: GridColumn[] = [
  { name: 'ID', label: '番号', type: 'text', format: null, width: 80, pinned: true, sortable: true },
  { name: 'NAME', label: '名前', type: 'text', format: null, width: 120, pinned: false, sortable: true },
  { name: 'PRICE', label: '金額', type: 'number', format: '#,##0', width: 100, pinned: false, sortable: true },
  { name: 'DONE', label: '完了', type: 'boolean', format: null, width: 80, pinned: false, sortable: true },
];

const row = (i: number): CellValue[] => [`N${i}`, `名前${i}`, String(i * 100), 'false'];

function sourceOf(total = 100) {
  const source = new RowSource({
    fields: COLUMNS.map((x) => x.name),
    blockSize: 200,
    maxRows: 300_000,
    load: async ({ offset, limit }) => {
      const count = Math.min(limit, total - offset);
      return { rows: Array.from({ length: count }, (_, i) => row(offset + i)), nextAfter: null, hasMore: offset + count < total };
    },
  });
  source.setTotal(total);
  return source;
}

async function openGrid({ isEditing = true, total = 100 } = {}) {
  const buffer = new EditBuffer();
  const edit: GridEditProps = {
    buffer,
    editableColumns: new Set(['NAME', 'PRICE', 'DONE']),
    insertColumns: new Set(['ID', 'NAME', 'PRICE', 'DONE']),
    validation: { NAME: { required: true, maxLength: 5, min: null, max: null } },
    rowIdOf: (i) => `k${i}`,
  };
  render(
    <>
      <Grid
        label="受注"
        columns={COLUMNS}
        source={sourceOf(total)}
        sort={[]}
        onSortChange={() => {}}
        onColumnResize={() => {}}
        onColumnMove={() => {}}
        edit={isEditing ? edit : undefined}
      />
      <button>次</button>
    </>,
  );
  await act(async () => {});
  return { buffer, grid: screen.getByRole('grid', { name: '受注' }) };
}

const cell = (text: string) => screen.getByText(text).closest<HTMLElement>('[role="gridcell"]')!;
const editor = () => screen.getByRole('textbox', { name: /^名前|^金額|^番号/ });
const isEditing = () => editor().classList.contains('grid-editor-open');

it('1回目のクリックで選び、2回目のクリックで編集に入る', async () => {
  await openGrid();
  await userEvent.click(cell('名前1'));
  expect(cell('名前1')).toHaveAttribute('aria-selected', 'true');
  // 日本語を 1 文字目から変換できるよう、選んだセルの入力欄にフォーカスがある
  expect(editor()).toHaveFocus();
  expect(isEditing()).toBe(false);

  await userEvent.click(editor());
  expect(isEditing()).toBe(true);
  expect(editor()).toHaveValue('名前1');
});

it('F2と文字の入力とダブルクリックで編集に入る', async () => {
  const { buffer } = await openGrid();
  await userEvent.click(cell('名前1'));
  await userEvent.keyboard('{F2}');
  expect(isEditing()).toBe(true);
  expect(editor()).toHaveValue('名前1');
  await userEvent.keyboard('{Escape}');

  await userEvent.keyboard('{ArrowDown}');
  await userEvent.keyboard('山');
  expect(isEditing()).toBe(true);
  expect(editor()).toHaveValue('山');
  await userEvent.keyboard('田{Enter}');
  expect(buffer.rowOf('k2')?.cells.NAME).toEqual({ value: '山田', original: '名前2' });

  await userEvent.dblClick(cell('名前5'));
  expect(isEditing()).toBe(true);
  expect(editor()).toHaveValue('名前5');
});

it('変換中のEnterでは確定せず、確定後のEnterで確定して下へ移る', async () => {
  const { buffer } = await openGrid();
  await userEvent.click(cell('名前1'));
  fireEvent.compositionStart(editor());
  expect(isEditing()).toBe(true);
  fireEvent.change(editor(), { target: { value: 'やまだ' } });
  fireEvent.keyDown(editor(), { key: 'Enter', isComposing: true });
  expect(isEditing()).toBe(true);
  expect(buffer.size).toBe(0);

  fireEvent.change(editor(), { target: { value: '山田' } });
  fireEvent.compositionEnd(editor());
  fireEvent.keyDown(editor(), { key: 'Enter' });
  expect(buffer.rowOf('k1')?.cells.NAME?.value).toBe('山田');
  expect(cell('名前2')).toHaveAttribute('aria-selected', 'true');
  expect(cell('山田')).toHaveAttribute('aria-description', '変更あり');
});

it('Escで編集前の値に戻る', async () => {
  const { buffer } = await openGrid();
  await userEvent.dblClick(cell('名前1'));
  await userEvent.clear(editor());
  await userEvent.keyboard('鈴木{Escape}');
  expect(isEditing()).toBe(false);
  expect(buffer.size).toBe(0);
  expect(cell('名前1')).toHaveAttribute('aria-selected', 'true');
});

it('Deleteで選んだセルを空にする', async () => {
  const { buffer } = await openGrid();
  await userEvent.click(cell('名前1'));
  await userEvent.keyboard('{Delete}');
  expect(buffer.rowOf('k1')?.cells.NAME).toEqual({ value: null, original: '名前1' });
  // 必須の列は、確定の時に印を付ける（確定は止めない）
  const emptied = within(screen.getAllByRole('row')[2]!).getAllByRole('gridcell')[1]!;
  expect(emptied).toHaveAttribute('title', '入力してください。');
  expect(emptied).toHaveClass('grid-invalid');
});

it('Tabで確定して次の編集できるセルへ移る', async () => {
  const { buffer } = await openGrid();
  await userEvent.dblClick(cell('名前1'));
  await userEvent.keyboard('{Control>}a{/Control}佐藤{Tab}');
  expect(buffer.rowOf('k1')?.cells.NAME?.value).toBe('佐藤');
  expect(cell('100')).toHaveAttribute('aria-selected', 'true');

  // 確定の後の Tab は、ふつうに次のセルへ移る
  await userEvent.keyboard('{Tab}{Tab}');
  expect(cell('N2')).toHaveAttribute('aria-selected', 'true');
  // 真偽の列は Space で切り替える
  await userEvent.keyboard('{Shift>}{Tab}{/Shift} ');
  expect(buffer.rowOf('k1')?.cells.DONE).toEqual({ value: 'true', original: 'false' });
});

it('編集できない列では編集に入らず理由を読み上げる', async () => {
  const { buffer } = await openGrid();
  await userEvent.click(cell('N1'));
  await userEvent.keyboard('x');
  expect(isEditing()).toBe(false);
  expect(editor()).toHaveValue('');
  expect(screen.getByRole('status')).toHaveTextContent('この列は編集できません。');
  await userEvent.keyboard('{Delete}{F2}');
  expect(buffer.size).toBe(0);
});

it('スクロールで行が読み直されても変更の表示が残る', async () => {
  const { buffer, grid } = await openGrid({ total: 3000 });
  await userEvent.dblClick(cell('名前1'));
  await userEvent.keyboard('{Control>}a{/Control}変更後{Enter}{Escape}');
  buffer.deleteRow('k3');

  await userEvent.keyboard('{Control>}{End}{/Control}');
  grid.scrollTop = 0;
  fireEvent.scroll(grid);
  await act(async () => {});

  expect(cell('変更後')).toHaveClass('grid-changed');
  const deleted = screen.getAllByRole('row').find((x) => x.getAttribute('aria-rowindex') === '5')!;
  expect(deleted).toHaveClass('grid-row-delete');
  expect(within(deleted).getAllByRole('gridcell')[0]).toHaveAttribute('aria-description', '削除する行');
});

it('追加した行は先頭に出て、追加できる列に入力できる', async () => {
  const { buffer } = await openGrid();
  let id = '';
  act(() => {
    id = buffer.addRow();
  });
  const added = screen.getAllByRole('row')[1]!;
  expect(added).toHaveClass('grid-row-insert');
  await userEvent.dblClick(within(added).getAllByRole('gridcell')[0]!);
  await userEvent.keyboard('N999{Enter}');
  expect(buffer.rowOf(id)?.cells.ID).toEqual({ value: 'N999', original: null });
  expect(cell('N999')).toHaveAttribute('aria-description', '追加する行、変更あり');
});

it('参照のみのときは編集に入らない', async () => {
  await openGrid({ isEditing: false });
  await userEvent.dblClick(cell('名前1'));
  await userEvent.keyboard('{F2}あ{Delete}');
  expect(screen.queryByRole('textbox')).toBeNull();
  expect(cell('名前1')).toBeInTheDocument();
});

it('編集の後もEscとTabで一覧の外へ出られる', async () => {
  await openGrid();
  await userEvent.click(cell('名前1'));
  await userEvent.keyboard('{Escape}');
  await userEvent.tab();
  expect(screen.getByRole('button', { name: '次' })).toHaveFocus();
});
