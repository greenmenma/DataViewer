import { act, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { EditBuffer } from '../grid/edit/EditBuffer';
import { Grid, type GridEditProps } from '../grid/Grid';
import { useRowReader } from '../grid/rowReader';
import { RowSource, type CellValue } from '../grid/RowSource';
import type { GridColumn } from '../grid/types';
import type { GanttInfo, SearchColumn } from '../features/search/types';
import { dayOf, shiftDate, type GanttRange } from './dates';
import { GanttPane } from './GanttPane';
import type { GanttUnit } from './types';

// jsdom は大きさを計算しない
beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 600 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const column = (name: string, label: string, type: GridColumn['type'] = 'text'): SearchColumn => ({
  name, label, type, format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true, aggregate: null, options: null,
});
const COLUMNS = [column('NO', '製番'), column('TASK', '工程'), column('S', '開始日', 'date'), column('E', '終了日', 'date'), column('DUE', '納期', 'date')];
const GANTT: GanttInfo = {
  unit: 'day',
  bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'green', colorRules: [{ column: 'NO', value: 'N1', color: 'gray' }] }],
  milestones: [{ date: 'DUE', shape: 'diamond', color: 'orange', colorRules: [] }],
};
const START = '2026-12-01';
const TODAY = dayOf('2026-12-23')!;

/** 10 行ごとに、1 日だけ・終了なし・逆順の行を混ぜる。 */
const rowOf = (i: number): CellValue[] => {
  const s = shiftDate(START, i % 10);
  const kind = i % 10;
  const e = kind === 3 ? s : kind === 4 ? null : kind === 5 ? shiftDate(s, -2) : shiftDate(s, 2);
  return [`N${i}`, `T${i}`, s, e, kind === 6 ? shiftDate(s, 5) : null];
};

function sourceOf(total = 1000) {
  const source = new RowSource({
    fields: COLUMNS.map((x) => x.name),
    blockSize: 200,
    maxRows: 300_000,
    load: async ({ offset, limit }) => {
      const count = Math.min(limit, total - offset);
      return { rows: Array.from({ length: count }, (_, i) => rowOf(offset + i)), nextAfter: null, hasMore: offset + count < total };
    },
  });
  source.setTotal(total);
  return source;
}

interface Options {
  range?: GanttRange | null;
  unit?: GanttUnit;
  edit?: GridEditProps;
  total?: number;
  gantt?: GanttInfo;
}

async function open({ range: initialRange = { start: dayOf('2026-11-24')!, end: dayOf('2027-01-10')! }, unit = 'day', edit, total, gantt = GANTT }: Options = {}) {
  const source = sourceOf(total);
  let changeRange: (range: GanttRange) => void = () => {};
  let requestToday: () => void = () => {};
  function Host() {
    const [scroller, setScroller] = useState<HTMLDivElement | null>(null);
    const [todayRequest, setTodayRequest] = useState(0);
    const [range, setRange] = useState(initialRange);
    requestToday = () => setTodayRequest((x) => x + 1);
    changeRange = setRange;
    const reader = useRowReader(source, edit);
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
          edit={edit}
          onScroller={setScroller}
        />
        <GanttPane
          gantt={gantt}
          columns={COLUMNS}
          reader={reader}
          scroller={scroller}
          range={range}
          unit={unit}
          today={TODAY}
          bottom={0}
          buffer={edit?.buffer}
          todayRequest={todayRequest}
        />
      </>
    );
  }
  render(<Host />);
  await act(async () => {});
  const grid = screen.getByRole('grid', { name: '工程' });
  const pane = screen.getByRole('group', { name: 'ガントチャート' });
  return { source, grid, pane, requestToday: () => act(() => requestToday()), setRange: (x: GanttRange) => act(() => changeRange(x)) };
}

const bar = (name: string | RegExp) => screen.getByRole('img', { name });
const translateOf = (element: Element) => (element as HTMLElement).style.transform;
const rowOfBar = (element: Element) => element.closest('.gantt-row') as HTMLElement;
const px = (value: number) => `${value}px`;

it('一覧をスクロールすると、同じ行の線が同じ高さに出る', async () => {
  const { grid, pane } = await open();

  await act(async () => {
    grid.scrollTop = 3000;
    fireEvent.scroll(grid);
  });

  // 見出しの高さと行の高さが同じなので、行の位置とずらし幅が一覧と同じなら同じ高さに出る
  const gridRow = grid.querySelector('[aria-rowindex="107"]')!;
  expect(gridRow).toHaveTextContent('T105');
  const ganttRow = rowOfBar(bar(/^工程 T105 /));
  expect(translateOf(ganttRow)).toBe(translateOf(gridRow));
  expect(translateOf(pane.querySelector('.gantt-rows')!)).toBe('translateY(-3000px)');
  expect((pane.querySelector('.gantt-body') as HTMLElement).style.top).toBe('32px');
  // 見えていない行は描かない
  expect(screen.queryByRole('img', { name: /^工程 T0 / })).toBeNull();
});

it('追加した行があっても、一覧とガントの行がずれない', async () => {
  const buffer = new EditBuffer();
  buffer.addRow();
  buffer.addRow();
  const names = new Set(COLUMNS.map((x) => x.name));
  await open({ edit: { buffer, editableColumns: names, insertColumns: names, validation: {}, rowIdOf: (row) => `r${row}` } });

  expect(translateOf(rowOfBar(bar(/^工程 T0 /)))).toBe('translateY(60px)');
  expect(screen.getByRole('grid', { name: '工程' }).querySelector('[aria-rowindex="4"]')).toHaveTextContent('T0');
});

it('ガントの上のホイールで一覧が縦に動く', async () => {
  const { grid, pane } = await open();

  await act(async () => {
    fireEvent.wheel(pane, { deltaY: 90 });
  });

  expect(grid.scrollTop).toBe(90);
});

it('終了日を含めて線を描き、1日だけの予定も1日分の幅で描く', async () => {
  await open();

  // 範囲の始まりは 11 月 24 日。12 月 1 日は 7 日目
  const first = bar('工程 T0 12月1日から12月3日');
  expect([first.style.left, first.style.width]).toEqual([px(7 * 28), px(3 * 28)]);
  const single = bar('工程 T3 12月4日から12月4日');
  expect([single.style.left, single.style.width]).toEqual([px(10 * 28), px(28)]);
  // 色の決まり
  expect(bar(/^工程 T1 /).dataset.color).toBe('gray');
  expect(first.dataset.color).toBe('green');
  // マイルストーンは日の中央
  const milestone = bar('納期 12月12日');
  expect(milestone.style.left).toBe(px((18 + 0.5) * 28));
  expect(milestone).toHaveClass('gantt-diamond');
});

it('開始か終了がない線は描かず、終了日が開始日より前なら破線で描く', async () => {
  await open();

  expect(screen.queryByRole('img', { name: /^工程 T4 / })).toBeNull();
  const reversed = bar('工程 T5 12月6日から12月4日（終了が開始より前）');
  expect(reversed).toHaveClass('gantt-reversed');
  // 開始日の 1 日分だけ描く
  expect([reversed.style.left, reversed.style.width]).toEqual([px(12 * 28), px(28)]);
});

it('表示期間からはみ出す線は、端で切って描く', async () => {
  await open({ range: { start: dayOf('2026-12-02')!, end: dayOf('2026-12-10')! } });

  // 12月1日から12月3日の線は、12月2日から描く
  const first = bar(/^工程 T0 /);
  expect([first.style.left, first.style.width]).toEqual([px(0), px(2 * 28)]);
});

it('土日と今日の線を描き、今日へで今日を中央にする', async () => {
  const { pane, requestToday } = await open();

  const today = screen.getByRole('img', { name: '今日 12月23日' });
  expect(today.style.left).toBe(px((29 + 0.5) * 28));
  // 11 月 28・29 日は土日。開いたときに今日を中央にするので、見えている範囲の土日だけを描く
  const weekends = [...pane.querySelectorAll<HTMLElement>('.gantt-weekend')];
  expect(weekends.length).toBeGreaterThan(0);
  expect(weekends.every((x) => (Number.parseFloat(x.style.left) / 28) % 7 === 4)).toBe(true);

  const scroller = pane.querySelector<HTMLElement>('.gantt-scroller')!;
  scroller.scrollLeft = 0;
  fireEvent.scroll(scroller);
  await requestToday();
  expect(scroller.scrollLeft).toBe((29 + 0.5) * 28 - 300);
});

it('見えている範囲の見出しだけを描く', async () => {
  const { pane } = await open({ range: { start: dayOf('2020-01-01')!, end: dayOf('2029-12-31')! } });

  const lower = pane.querySelectorAll('.gantt-tick-lower');
  expect(lower.length).toBeGreaterThan(10);
  expect(lower.length).toBeLessThanOrEqual(Math.ceil(600 / 28) + 2);
  expect(pane.querySelector('.gantt-canvas')).toHaveStyle({ width: px(3653 * 28) });
});

it('期間が決まるまでは線を描かない', async () => {
  await open({ range: null });

  expect(screen.getByText('期間を計算しています…')).toBeVisible();
  expect(screen.queryByRole('img', { name: /^工程/ })).toBeNull();
});

it('セルの日付を変えると線がすぐ動く', async () => {
  const buffer = new EditBuffer();
  const names = new Set(COLUMNS.map((x) => x.name));
  await open({ edit: { buffer, editableColumns: names, insertColumns: names, validation: {}, rowIdOf: (row) => `r${row}` } });

  act(() => buffer.setCell('r0', 'E', '2026-12-05', '2026-12-03'));

  const moved = bar('工程 T0 12月1日から12月5日（変更あり）');
  expect(moved.style.width).toBe(px(5 * 28));
  expect(moved).toHaveClass('gantt-changed');
});

it('参照のみなら、見えている行に線がなくても左右キーで横に動く', async () => {
  const { pane } = await open({ total: 0 });
  const scroller = pane.querySelector<HTMLElement>('.gantt-scroller')!;
  const left = scroller.scrollLeft;

  act(() => pane.focus());
  fireEvent.keyDown(pane, { key: 'ArrowRight' });

  expect(scroller.scrollLeft).toBeGreaterThan(left);
});

it('線のラベルは一覧と同じ書式で出す', async () => {
  const { pane } = await open({ gantt: { ...GANTT, bars: [{ ...GANTT.bars[0]!, label: 'S' }] } });

  expect(pane.querySelector('.gantt-bar[data-row="0"]')).toHaveTextContent('2026/12/01');
});

it('表示期間が前に広がっても、見えている日はずれない', async () => {
  const { pane, setRange } = await open();
  const scroller = pane.querySelector<HTMLElement>('.gantt-scroller')!;
  await act(async () => {
    scroller.scrollLeft = 280;
    fireEvent.scroll(scroller);
  });

  await setRange({ start: dayOf('2026-11-21')!, end: dayOf('2027-01-10')! });

  expect(scroller.scrollLeft).toBe(280 + 3 * 28);
});

it('一覧をスクロールしても、見えたままの行は描き直さない', async () => {
  const { grid } = await open();
  const parse = vi.spyOn(JSON, 'parse');

  await act(async () => {
    grid.scrollTop = 30;
    fireEvent.scroll(grid);
  });

  // 新しく見えた 1 行だけを描く（見えている行は約 10 行）
  expect(parse.mock.calls.length).toBeLessThanOrEqual(2);
  parse.mockRestore();
});

