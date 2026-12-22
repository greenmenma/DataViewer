import { act, createEvent, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { formatCell } from './cells';
import { Grid, type GridProps } from './Grid';
import { RowSource, type CellValue } from './RowSource';
import type { GridColumn, SortKey } from './types';

vi.mock('./cells', async (load) => {
  const actual = await load<typeof import('./cells')>();
  return { ...actual, formatCell: vi.fn(actual.formatCell) };
});

// jsdom は大きさを計算しない
beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 600 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
  HTMLElement.prototype.setPointerCapture = () => {};
});

const COLUMNS: GridColumn[] = [
  { name: 'ID', label: '番号', type: 'text', format: null, width: 80, pinned: true, sortable: true },
  { name: 'PRICE', label: '金額', type: 'number', format: '#,##0.00', width: 200, pinned: false, sortable: true },
  { name: 'AREA', label: '地域', type: 'text', format: null, width: 100, pinned: false, sortable: true },
  { name: 'NOTE', label: '備考', type: 'text', format: null, width: 100, pinned: false, sortable: false },
];

const row = (i: number): CellValue[] => [`N${i}`, '12345678901234567890123456789012345678.005', '1', null];

function sourceOf(total = 1000, load?: ConstructorParameters<typeof RowSource>[0]['load']) {
  const source = new RowSource({
    fields: COLUMNS.map((x) => x.name),
    blockSize: 200,
    maxRows: 300_000,
    load: load ?? (async ({ offset, limit }) => {
      const count = Math.min(limit, total - offset);
      return { rows: Array.from({ length: count }, (_, i) => row(offset + i)), nextAfter: null, hasMore: offset + count < total };
    }),
  });
  source.setTotal(total);
  return source;
}

async function openGrid(props: Partial<GridProps> = {}) {
  const spies = { onSortChange: vi.fn(), onColumnResize: vi.fn(), onColumnMove: vi.fn() };
  const source = props.source ?? sourceOf();
  function Host() {
    const [sort, setSort] = useState<SortKey[]>([]);
    return (
      <>
        <button>前</button>
        <Grid
          label="受注"
          columns={COLUMNS}
          sort={sort}
          optionLabels={{ AREA: new Map([['1', '東京']]) }}
          {...spies}
          {...props}
          source={source}
          onSortChange={(x) => {
            spies.onSortChange(x);
            setSort(x);
          }}
        />
        <button>次</button>
      </>
    );
  }
  render(<Host />);
  await act(async () => {});
  return { ...spies, source, grid: screen.getByRole('grid', { name: '受注' }) };
}

const active = (grid: HTMLElement) => document.getElementById(grid.getAttribute('aria-activedescendant') ?? '');
const head = (name: string) => screen.getByRole('columnheader', { name: new RegExp(`^${name}`) });

it('38桁の数値を桁落ちなく書式どおりに表示し、選択肢は名前で出す', async () => {
  await openGrid();

  const cells = within(screen.getAllByRole('row')[1]!).getAllByRole('gridcell');
  expect(cells.map((x) => x.textContent)).toEqual(['N0', '12,345,678,901,234,567,890,123,456,789,012,345,678.01', '東京', '']);
});

it('矢印とTabで移動し、Escの後のTabで一覧の外へ出る', async () => {
  const { grid } = await openGrid();
  await userEvent.click(screen.getByText('N1'));
  expect(grid).toHaveFocus();
  expect(active(grid)).toHaveTextContent('N1');

  await userEvent.keyboard('{ArrowDown}{Tab}{Tab}');
  expect(active(grid)).toHaveTextContent('東京');
  expect(active(grid)?.parentElement).toHaveAttribute('aria-rowindex', '4');
  expect(grid).toHaveFocus();

  await userEvent.keyboard('{Escape}');
  expect(active(grid)).toBeNull();
  await userEvent.tab();
  expect(screen.getByRole('button', { name: '次' })).toHaveFocus();
});

it('矢印を押すと、最初のセルから選び始める', async () => {
  const { grid } = await openGrid();
  await userEvent.tab();
  await userEvent.tab();
  expect(grid).toHaveFocus();
  expect(active(grid)).toBeNull();

  await userEvent.keyboard('{ArrowDown}');
  expect(active(grid)).toHaveTextContent('N0');
});

it('セルを選ぶ前や並べ替えの後でも、Ctrl+End で最後の行へ移る', async () => {
  const { grid } = await openGrid();
  await userEvent.tab();
  await userEvent.tab();
  expect(active(grid)).toBeNull();

  await userEvent.keyboard('{Control>}{End}{/Control}');
  expect(active(grid)?.parentElement).toHaveAttribute('aria-rowindex', '1001');

  await userEvent.keyboard('{Escape}{Control>}{Home}{/Control}');
  expect(active(grid)).toHaveTextContent('N0');
});

it('離れたセルを選んでも描画し、見える位置まで動かす', async () => {
  const { grid } = await openGrid();
  await userEvent.click(screen.getByText('N1'));

  await userEvent.keyboard('{Control>}{End}{/Control}');
  expect(active(grid)?.parentElement).toHaveAttribute('aria-rowindex', '1001');
  expect(grid.scrollTop).toBe(1000 * 30 - 300);

  // 手でスクロールして画面の外へ出しても、読み上げの対象が残る
  grid.scrollTop = 0;
  fireEvent.scroll(grid);
  expect(active(grid)).not.toBeNull();
});

it('選んだセルの表示どおりの文字をコピーする', async () => {
  const { grid } = await openGrid();
  await userEvent.click(screen.getAllByText('東京')[0]!);
  expect(active(grid)).toHaveAttribute('title', '東京');

  const setData = vi.fn();
  const event = createEvent.copy(grid, { clipboardData: { setData } });
  fireEvent(grid, event);
  expect(setData).toHaveBeenCalledWith('text/plain', '東京');
  expect(event.defaultPrevented).toBe(true);
});

it('見出しを押すたびに、昇順、降順、なしの順に変わる', async () => {
  const { onSortChange } = await openGrid();
  await userEvent.click(head('番号'));
  expect(onSortChange).toHaveBeenLastCalledWith([{ column: 'ID', direction: 'asc' }]);
  expect(head('番号')).toHaveAttribute('aria-sort', 'ascending');
  await userEvent.click(head('番号'));
  expect(onSortChange).toHaveBeenLastCalledWith([{ column: 'ID', direction: 'desc' }]);
  await userEvent.click(head('番号'));
  expect(onSortChange).toHaveBeenLastCalledWith([]);

  onSortChange.mockClear();
  await userEvent.click(head('備考'));
  expect(onSortChange).not.toHaveBeenCalled();
});

it('Shiftを押しながら見出しを押すと複数列で並べ替える', async () => {
  const { onSortChange } = await openGrid();
  const user = userEvent.setup();
  await user.click(head('番号'));
  await user.keyboard('{Shift>}');
  await user.click(head('金額'));
  await user.click(head('金額'));
  await user.keyboard('{/Shift}');

  expect(onSortChange).toHaveBeenLastCalledWith([{ column: 'ID', direction: 'asc' }, { column: 'PRICE', direction: 'desc' }]);
  expect(within(head('金額')).getByText('2')).toBeVisible();

  await user.click(head('地域'));
  expect(onSortChange).toHaveBeenLastCalledWith([{ column: 'AREA', direction: 'asc' }]);
});

it('列幅を変えている間は行を描き直さない', async () => {
  const { grid, onColumnResize } = await openGrid();
  const handle = head('金額').querySelector('.grid-resize')!;
  const count = vi.mocked(formatCell).mock.calls.length;

  fireEvent.pointerDown(handle, { clientX: 100, button: 0 });
  fireEvent.pointerMove(handle, { clientX: 130 });
  expect(grid.style.getPropertyValue('--w1')).toBe('230px');
  expect(grid.style.getPropertyValue('--x2')).toBe('230px');
  expect(onColumnResize).not.toHaveBeenCalled();
  expect(vi.mocked(formatCell).mock.calls.length).toBe(count);

  fireEvent.pointerUp(handle, { clientX: 130 });
  expect(onColumnResize).toHaveBeenCalledExactlyOnceWith('PRICE', 230);
});

it('幅は決まった範囲に収まり、途中でやめると元に戻る', async () => {
  const { grid, onColumnResize } = await openGrid();
  const handle = head('番号').querySelector('.grid-resize')!;
  fireEvent.pointerDown(handle, { clientX: 100, button: 0 });
  fireEvent.pointerMove(handle, { clientX: -500 });
  expect(grid.style.getPropertyValue('--w0')).toBe('40px');
  expect(grid.style.getPropertyValue('--pinned-width')).toBe('40px');
  fireEvent.pointerCancel(handle);

  expect(grid.style.getPropertyValue('--w0')).toBe('80px');
  expect(onColumnResize).not.toHaveBeenCalled();
});

it('キーボードで列幅と並べ替えを変えられる', async () => {
  const { grid, onColumnResize, onSortChange } = await openGrid();
  await userEvent.click(screen.getByText('N0'));
  await userEvent.keyboard('{ArrowUp}');
  expect(active(grid)).toBe(head('番号'));

  await userEvent.keyboard('{Alt>}{ArrowRight}{/Alt}');
  expect(onColumnResize).toHaveBeenLastCalledWith('ID', 90);
  await userEvent.keyboard('{Alt>}{ArrowLeft}{/Alt}');
  expect(onColumnResize).toHaveBeenLastCalledWith('ID', 70);
  await userEvent.keyboard('{Enter}');
  expect(onSortChange).toHaveBeenLastCalledWith([{ column: 'ID', direction: 'asc' }]);
});

it('見出しをドラッグして並び順を変えられる', async () => {
  const { onColumnMove } = await openGrid();
  const dataTransfer = { setData: vi.fn(), effectAllowed: '', dropEffect: '' };
  head('番号').getBoundingClientRect = () => ({ left: 0, width: 80 }) as DOMRect;
  head('備考').getBoundingClientRect = () => ({ left: 0, width: 100 }) as DOMRect;

  // jsdom の DragEvent には位置がない
  const dragOver = (element: HTMLElement, clientX: number) =>
    fireEvent(element, Object.assign(createEvent.dragOver(element, { dataTransfer }), { clientX }));

  fireEvent.dragStart(head('地域'), { dataTransfer });
  dragOver(head('番号'), 10);
  fireEvent.drop(head('番号'), { dataTransfer });
  expect(onColumnMove).toHaveBeenLastCalledWith('AREA', 'ID');

  fireEvent.dragStart(head('番号'), { dataTransfer });
  dragOver(head('備考'), 90);
  fireEvent.drop(head('備考'), { dataTransfer });
  expect(onColumnMove).toHaveBeenLastCalledWith('ID', null);
});

it('取得に失敗した範囲に再試行を出す', async () => {
  let isBroken = true;
  const source = sourceOf(1000, async ({ offset, limit }) => {
    if (isBroken) throw new Error('接続できません');
    return { rows: Array.from({ length: limit }, (_, i) => row(offset + i)), nextAfter: null, hasMore: true };
  });
  await openGrid({ source });

  expect(screen.getByRole('alert')).toHaveTextContent('接続できません');
  isBroken = false;
  await userEvent.click(screen.getByRole('button', { name: '再試行' }));

  expect(await screen.findByText('N0')).toBeVisible();
  expect(screen.queryByRole('alert')).toBeNull();
});

it('読み上げ用の行番号と列番号が、全体の中の位置になる', async () => {
  const { grid } = await openGrid({ totals: { PRICE: { label: '合計', state: 'ready', value: '1234.5' } } });

  expect(grid).toHaveAttribute('aria-rowcount', '1002');
  expect(grid).toHaveAttribute('aria-colcount', '4');
  const rows = screen.getAllByRole('row');
  expect(rows[1]).toHaveAttribute('aria-rowindex', '2');
  expect(within(rows[1]!).getAllByRole('gridcell').map((x) => x.getAttribute('aria-colindex'))).toEqual(['1', '2', '3', '4']);
  expect(rows.at(-1)).toHaveAttribute('aria-rowindex', '1002');
});

it('合計を、計算中、失敗、結果に分けて出す', async () => {
  await openGrid({
    totals: {
      ID: { label: '件数', state: 'loading' },
      PRICE: { label: '合計', state: 'ready', value: '1234.5' },
      AREA: { label: '最大', state: 'error' },
    },
  });

  const cells = within(screen.getAllByRole('row').at(-1)!).getAllByRole('gridcell');
  expect(cells.map((x) => x.textContent)).toEqual(['件数 計算中', '合計 1,234.50', '最大 計算できません', '']);
});

it('固定した列は横にスクロールしても残る', async () => {
  const wide = [COLUMNS[0]!, ...Array.from({ length: 50 }, (_, i) => ({ ...COLUMNS[3]!, name: `X${i}`, label: `列${i}` }))];
  const { grid } = await openGrid({ columns: wide });

  grid.scrollLeft = 3000;
  fireEvent.scroll(grid);

  const cells = within(screen.getAllByRole('row')[1]!).getAllByRole('gridcell');
  expect(cells[0]).toHaveTextContent('N0');
  expect(cells[0]!.parentElement).toHaveClass('grid-pinned');
  expect(Number(cells[1]!.getAttribute('aria-colindex'))).toBeGreaterThan(20);
  expect(cells.length).toBeLessThan(20);
});
