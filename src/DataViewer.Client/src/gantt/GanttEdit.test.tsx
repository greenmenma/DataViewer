import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import type { GanttInfo, SearchColumn } from '../features/search/types';
import { EditBuffer } from '../grid/edit/EditBuffer';
import { Grid, type GridEditProps } from '../grid/Grid';
import { useRowReader } from '../grid/rowReader';
import { RowSource, type CellValue } from '../grid/RowSource';
import type { GridColumn } from '../grid/types';
import { dayOf } from './dates';
import { GanttPane } from './GanttPane';
import type { GanttEditProps } from './useGanttDrag';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 600 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
  HTMLElement.prototype.setPointerCapture = () => {};
  HTMLElement.prototype.releasePointerCapture = () => {};
  HTMLElement.prototype.hasPointerCapture = () => true;
});

const column = (name: string, label: string, type: GridColumn['type'] = 'text'): SearchColumn => ({
  name, label, type, format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true, aggregate: null, options: null,
});
const COLUMNS = [column('TASK', '工程'), column('S', '開始日', 'date'), column('E', '終了日', 'dateTime'), column('DUE', '納期', 'date')];
const GANTT: GanttInfo = {
  unit: 'day',
  bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'green', colorRules: [] }],
  milestones: [{ date: 'DUE', shape: 'diamond', color: 'orange', colorRules: [] }],
};
const ROWS: CellValue[][] = Array.from({ length: 100 }, (_, i) => [
  `T${i}`,
  // 4 行目：SQL Server の date 列は時刻付きの文字で返る。5 行目：終了日が開始日より前
  i === 4 ? '2026-12-01T00:00:00' : i === 5 ? '2026-12-06' : '2026-12-01',
  '2026-12-03T17:30:00',
  i === 1 ? '2026-12-10' : null,
]);
const RANGE = { start: dayOf('2026-11-24')!, end: dayOf('2027-01-10')! };
const DAY = 28;

function sourceOf() {
  const source = new RowSource({
    fields: COLUMNS.map((x) => x.name),
    blockSize: 200,
    maxRows: 1000,
    load: async ({ offset, limit }) => ({ rows: ROWS.slice(offset, offset + limit), nextAfter: null, hasMore: false }),
  });
  source.setTotal(ROWS.length);
  return source;
}

interface Options {
  isEditing?: boolean;
  canStartEditing?: boolean;
  editable?: string[];
  isLocked?: boolean;
  prepare?: (buffer: EditBuffer) => void;
}

async function open({ isEditing = true, canStartEditing = true, editable = ['S', 'E', 'DUE'], isLocked = false, prepare }: Options = {}) {
  const source = sourceOf();
  const buffer = new EditBuffer();
  prepare?.(buffer);
  const gridEdit: GridEditProps = {
    buffer,
    editableColumns: new Set(editable),
    insertColumns: new Set(editable),
    validation: { E: { required: true, maxLength: null, min: null, max: '2026-12-31T23:59:59' } },
    rowIdOf: (row) => `r${row}`,
    rowKeyOf: (row) => `k${row}`,
    isLocked,
  };
  const ganttEdit: GanttEditProps | undefined = isEditing
    ? { buffer, editableColumns: gridEdit.editableColumns, insertColumns: gridEdit.insertColumns, validation: gridEdit.validation, isLocked }
    : undefined;
  function Host() {
    const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
    const reader = useRowReader(source, isEditing ? gridEdit : undefined);
    return (
      <>
        <Grid
          label="工程"
          columns={COLUMNS}
          source={source}
          sort={[]}
          onSortChange={() => {}}
          onColumnResize={() => {}}
          onColumnMove={() => {}}
          optionLabels={{}}
          edit={isEditing ? gridEdit : undefined}
          onScroller={setScroller}
        />
        <GanttPane
          gantt={GANTT}
          columns={COLUMNS}
          reader={reader}
          scroller={scroller}
          range={RANGE}
          unit="day"
          today={dayOf('2026-12-23')!}
          bottom={0}
          buffer={isEditing ? buffer : undefined}
          edit={ganttEdit}
          canStartEditing={canStartEditing}
        />
      </>
    );
  }
  render(<Host />);
  await act(async () => {});
  const pane = screen.getByRole('group', { name: 'ガントチャート' });
  return { buffer, pane, grid: screen.getByRole('grid', { name: '工程' }) };
}

const valueOf = (buffer: EditBuffer, row: number, column: string) => buffer.rowOf(`r${row}`)?.cells[column]?.value;
const barOf = (task: string) => screen.getByRole('img', { name: new RegExp(`^工程 ${task} `) });
const announced = () => screen.getByTestId('gantt-status').textContent;
const active = (pane: HTMLElement) => document.getElementById(pane.getAttribute('aria-activedescendant') ?? '');

/** 線をつかんで、横に dx だけ動かして離す。 */
function drag(target: Element, dx: number, part: 'move' | 'start' | 'end' = 'move', release = true) {
  const handle = part === 'move' ? target : target.querySelector(`.gantt-handle-${part}`)!;
  fireEvent.pointerDown(handle, { button: 0, clientX: 300, pointerId: 1 });
  fireEvent.pointerMove(handle, { clientX: 300 + dx, pointerId: 1 });
  if (release) fireEvent.pointerUp(handle, { clientX: 300 + dx, pointerId: 1 });
}

it('ドラッグで移動し、日時の列は時刻を保って動く', async () => {
  const { buffer } = await open();

  drag(barOf('T0'), 2 * DAY + 3);

  expect(valueOf(buffer, 0, 'S')).toBe('2026-12-03');
  expect(valueOf(buffer, 0, 'E')).toBe('2026-12-05T17:30:00');
  expect(announced()).toBe('工程 T0 12月3日から12月5日（変更あり）');
  // 端をつかむと、その日だけが変わる
  drag(barOf('T2'), -DAY, 'end');
  expect(valueOf(buffer, 2, 'S')).toBeUndefined();
  expect(valueOf(buffer, 2, 'E')).toBe('2026-12-02T17:30:00');
});

it('ドラッグを元の位置に戻すと変更として残らない', async () => {
  const { buffer } = await open();

  drag(barOf('T0'), 2 * DAY);
  drag(barOf('T0'), -2 * DAY);

  expect(buffer.size).toBe(0);
});

it('Escでドラッグを取り消す', async () => {
  const { buffer, pane } = await open();

  drag(barOf('T0'), 3 * DAY, 'move', false);
  // ドラッグ中は線の位置だけを描き直す
  expect(barOf('T0').style.left).toBe(`${(7 + 3) * DAY}px`);
  fireEvent.keyDown(pane, { key: 'Escape' });
  fireEvent.pointerUp(barOf('T0'), { clientX: 300 + 3 * DAY, pointerId: 1 });

  expect(buffer.size).toBe(0);
  expect(barOf('T0').style.left).toBe(`${7 * DAY}px`);
});

it('ドラッグ中に一覧をスクロールしても、離した位置の日付になる', async () => {
  const { buffer, grid, pane } = await open();

  fireEvent.pointerDown(barOf('T0'), { button: 0, clientX: 300, pointerId: 1 });
  await act(async () => {
    grid.scrollTop = 600;
    fireEvent.scroll(grid);
  });
  // ポインターを捕まえているので、線が画面の外へ出てもガントが受け取る
  fireEvent.pointerMove(pane, { clientX: 300 + DAY, pointerId: 1 });
  fireEvent.pointerUp(pane, { clientX: 300 + DAY, pointerId: 1 });

  expect(valueOf(buffer, 0, 'S')).toBe('2026-12-02');
  expect(buffer.size).toBe(1);
});

it('左右キーで1日動き、Shiftと左右キーで終了日だけが伸びる', async () => {
  const { buffer, pane } = await open();
  pane.focus();

  await userEvent.keyboard('{ArrowRight}');
  expect(valueOf(buffer, 0, 'S')).toBe('2026-12-02');
  expect(valueOf(buffer, 0, 'E')).toBe('2026-12-04T17:30:00');
  await userEvent.keyboard('{Shift>}{ArrowRight}{ArrowRight}{/Shift}');
  expect(valueOf(buffer, 0, 'S')).toBe('2026-12-02');
  expect(valueOf(buffer, 0, 'E')).toBe('2026-12-06T17:30:00');
  expect(announced()).toBe('工程 T0 12月2日から12月6日（変更あり）');
  // 開始より前には縮まない
  await userEvent.keyboard('{Shift>}{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowLeft}{/Shift}');
  expect(valueOf(buffer, 0, 'E')).toBe('2026-12-02T17:30:00');
});

it('上下キーで行を移り、Altと左右キーで同じ行の次の線へ移る', async () => {
  const { pane, grid } = await open();
  act(() => pane.focus());
  expect(active(pane)).toHaveAccessibleName(/^工程 T0 /);

  await userEvent.keyboard('{ArrowDown}');
  expect(active(pane)).toHaveAccessibleName(/^工程 T1 /);
  await userEvent.keyboard('{Alt>}{ArrowRight}{/Alt}');
  expect(active(pane)).toHaveAccessibleName('納期 12月10日');
  await userEvent.keyboard('{Alt>}{ArrowLeft}{/Alt}');
  expect(active(pane)).toHaveAccessibleName(/^工程 T1 /);

  // 見えない行へ移ると、一覧をスクロールする
  for (let i = 0; i < 15; i++) await userEvent.keyboard('{ArrowDown}');
  expect(active(pane)).toHaveAccessibleName(/^工程 T16 /);
  expect(grid.scrollTop).toBe(17 * 30 - 300);
});

it('編集開始の前、編集できない列、削除の印の行、保存中は動かさず理由を読み上げる', async () => {
  const before = await open({ isEditing: false });
  drag(barOf('T0'), DAY);
  expect(announced()).toBe('編集を開始してください。');
  // 参照のみのときの左右キーは横スクロール
  before.pane.focus();
  const scroller = before.pane.querySelector<HTMLElement>('.gantt-scroller')!;
  const left = scroller.scrollLeft;
  await userEvent.keyboard('{ArrowRight}');
  expect(scroller.scrollLeft).toBeGreaterThan(left);
});

it('編集できない列と削除の印の行は動かさない', async () => {
  const { buffer, pane } = await open({ editable: ['S'], prepare: (x) => x.deleteRow('r1') });
  pane.focus();

  await userEvent.keyboard('{ArrowRight}');
  expect(announced()).toBe('この列は編集できません。');
  expect(barOf('T0')).not.toHaveClass('gantt-movable');
  expect(barOf('T0').querySelector('.gantt-handle-start')).not.toBeNull();
  expect(barOf('T0').querySelector('.gantt-handle-end')).toBeNull();
  await userEvent.keyboard('{ArrowDown}{ArrowRight}');
  expect(announced()).toBe('削除する行は動かせません。');
  expect(buffer.rowOf('r1')?.kind).toBe('delete');
  expect(buffer.size).toBe(1);
});

it('保存中は動かさない', async () => {
  const { buffer } = await open({ isLocked: true });

  drag(barOf('T0'), DAY);

  expect(announced()).toBe('保存しています。');
  expect(buffer.size).toBe(0);
});

it('入力の検査に合わない線は赤い枠にする', async () => {
  const { buffer, pane } = await open();
  pane.focus();

  for (let i = 0; i < 30; i++) fireEvent.keyDown(pane, { key: 'ArrowRight' });

  expect(valueOf(buffer, 0, 'E')).toBe('2027-01-02T17:30:00');
  expect(buffer.errorOf('r0', 'E')).toBeTruthy();
  expect(barOf('T0')).toHaveClass('gantt-invalid');
});

it('時刻付きの文字で返る日付の列は、動かすと日付だけの値にする', async () => {
  const { buffer } = await open();

  drag(barOf('T4'), DAY);

  expect(valueOf(buffer, 4, 'S')).toBe('2026-12-02');
  expect(valueOf(buffer, 4, 'E')).toBe('2026-12-04T17:30:00');
  expect(barOf('T4')).not.toHaveClass('gantt-invalid');
});

it('終了日が開始日より前の線は、開始日の1日分を描き、終了の端で開始日から伸ばせる', async () => {
  const { buffer } = await open();
  const reversed = barOf('T5');

  expect(reversed).toHaveClass('gantt-reversed');
  expect(reversed.style.width).toBe(`${DAY}px`);
  expect(reversed.querySelector('.gantt-handle-start')).toBeNull();
  drag(reversed, 2 * DAY, 'end');
  expect(valueOf(buffer, 5, 'E')).toBe('2026-12-08T17:30:00');
  expect(valueOf(buffer, 5, 'S')).toBeUndefined();
});

it('編集できない人が線を押すと、編集を開始する案内ではなく参照のみと伝える', async () => {
  await open({ isEditing: false, canStartEditing: false });

  drag(barOf('T0'), DAY);

  expect(announced()).toBe('この画面では日付を変えられません。');
});

