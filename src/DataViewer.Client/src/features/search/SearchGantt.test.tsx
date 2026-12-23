import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../test/fakeApi';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 900 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
  HTMLElement.prototype.setPointerCapture = () => {};
});
afterEach(() => {
  vi.useRealTimers();
  closeApp();
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const column = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...rest,
});
const SCREEN = {
  id: 's1', name: '工程計画', paging: { mode: 'infinite', pageSize: 100 }, showTotals: false, hasKey: true, rights: ['view'],
  initialSort: [], edit: null, today: '2026-12-23',
  columns: [column('NO', '製番'), column('TASK', '工程'), column('S', '開始日', { type: 'date', visible: false }), column('E', '終了日', { type: 'date' })],
  gantt: { unit: 'day', bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'green', colorRules: [] }], milestones: [] },
};
const API = 'POST /api/screens/s1';
const LAYOUT = 'PUT /api/screens/s1/layouts/current';
const VALUES: Record<string, string> = { TASK: '組立', S: '2026-12-01', E: '2026-12-03' };

function open(routes: object = {}) {
  return openApp('/plan', {
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '工程計画', crumbs: [{ name: '工程計画', path: '/plan' }] }),
    'GET /api/screens/s1': () => SCREEN,
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    [LAYOUT]: () => undefined,
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: ({ columns }: any) => ({
      rows: [columns.map((x: string) => (x === 'NO' ? 'P1' : VALUES[x]))], offset: 0, nextAfter: null, hasMore: false,
    }),
    [`${API}/count`]: () => ({ count: 1 }),
    [`${API}/totals`]: () => ({ totals: {}, ganttRange: { min: '2026-12-01', max: '2026-12-03' } }),
    ...routes,
  });
}

const bar = () => screen.findByRole('img', { name: /^工程 組立 / });

/** 表示設定の保存は 1 秒待ってから送る。 */
async function savedLayout(app: ReturnType<typeof open>) {
  await act(() => vi.advanceTimersByTimeAsync(1100));
  await waitFor(() => expect(app.of(LAYOUT).length).toBeGreaterThan(0));
  return (app.of(LAYOUT).at(-1)!.body as { gantt: object }).gantt;
}

it('一覧で見せていない日付の列もガントのために取り、合計がなくても期間を取る', async () => {
  const app = open();

  expect((await bar()).style.width).toBe(`${3 * 28}px`);
  expect((app.of(`${API}/rows`)[0]!.body as { columns: string[] }).columns).toEqual(['NO', 'TASK', 'S', 'E']);
  expect(app.of(`${API}/totals`)).toHaveLength(1);
  // 一覧には出さない
  expect(screen.queryByRole('columnheader', { name: /^開始日/ })).toBeNull();
});

it('表示単位を変えると幅が変わり、表示設定に残る', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
  const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
  const app = open();
  await bar();

  await user.click(screen.getByRole('button', { name: '週' }));

  expect(screen.getByRole('button', { name: '週' })).toHaveAttribute('aria-pressed', 'true');
  expect((await bar()).style.width).toBe(`${3 * 10}px`);
  expect(await savedLayout(app)).toEqual({ width: 360, unit: 'week', visible: true });
});

it('境界をキーボードとマウスで動かせ、表示設定に残る', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
  const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
  const app = open();
  await bar();
  const separator = screen.getByRole('separator', { name: '一覧とガントの境界' });
  // 既定は全体の 40%
  expect(separator).toHaveAttribute('aria-valuenow', '360');

  separator.focus();
  await user.keyboard('{ArrowLeft}');
  expect(separator).toHaveAttribute('aria-valuenow', '380');
  fireEvent.pointerDown(separator, { button: 0, clientX: 500, pointerId: 1 });
  fireEvent.pointerMove(separator, { clientX: 540, pointerId: 1 });
  fireEvent.pointerUp(separator, { pointerId: 1 });

  expect(separator).toHaveAttribute('aria-valuenow', '340');
  expect(await savedLayout(app)).toEqual({ width: 340, unit: 'day', visible: true });
});

it('ガントを隠すと一覧だけになり、表示設定に残る', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
  const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
  const app = open();
  await bar();

  await user.click(screen.getByRole('button', { name: 'ガント' }));

  expect(screen.getByRole('button', { name: 'ガント' })).toHaveAttribute('aria-pressed', 'false');
  expect(screen.queryByRole('group', { name: 'ガントチャート' })).toBeNull();
  expect(screen.queryByRole('separator', { name: '一覧とガントの境界' })).toBeNull();
  expect(screen.queryByRole('button', { name: '今日へ' })).toBeNull();
  expect(await savedLayout(app)).toEqual({ width: 360, unit: 'day', visible: false });
});

it('ガントのない画面には道具を出さない', async () => {
  open({ 'GET /api/screens/s1': () => ({ ...SCREEN, gantt: null }) });

  expect(await screen.findByText('組立')).toBeVisible();
  expect(screen.queryByRole('button', { name: 'ガント' })).toBeNull();
  expect(screen.queryByRole('group', { name: 'ガントチャート' })).toBeNull();
});
