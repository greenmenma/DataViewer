import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, session } from '../../../test/fakeApi';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 900 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});
afterEach(() => {
  closeApp();
  vi.restoreAllMocks();
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const column = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...rest,
});
const SCREEN = {
  id: 's1', name: '工程表', paging: { mode: 'infinite', pageSize: 100 }, showTotals: false, hasKey: true, searchOnOpen: true, rights: ['view', 'print'],
  initialSort: [{ column: 'ID', direction: 'asc' }], edit: null, today: '2026-12-23',
  gantt: { unit: 'day', bars: [{ start: 'S', end: 'E', label: null, color: 'green', colorRules: [] }], milestones: [] },
  columns: [column('ID', '番号'), column('STATE', '状態', { options: [{ value: '1', label: '未出荷' }] }), column('S', '開始', { type: 'date' }), column('E', '終了', { type: 'date' })],
};
const API = 'POST /api/screens/s1';

function open(total = 3, rights = ['view', 'print']) {
  return openApp('/plan', {
    'GET /api/session': () => ({ ...session, printLimit: 100 }),
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '工程表', crumbs: [] }),
    'GET /api/screens/s1': () => ({ ...SCREEN, rights }),
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    'PUT /api/screens/s1/layouts/current': () => undefined,
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: ({ columns }: any) => ({ rows: [columns.map(() => '1')], offset: 0, nextAfter: null, hasMore: false }),
    [`${API}/count`]: () => ({ count: total }),
    [`${API}/totals`]: () => ({ totals: {}, ganttRange: null }),
    [`${API}/print-jobs`]: () => ({ jobId: 'j1' }),
  });
}

it('印刷の権限がなければ印刷のボタンを出さない', async () => {
  open(3, ['view']);
  await screen.findByText('3 件');
  expect(screen.queryByRole('button', { name: '印刷' })).toBeNull();
});

it('用紙と列幅とガントを選んで印刷の内容を頼み、新しいタブで開く', async () => {
  const tab = { location: { href: '' }, close: vi.fn(), opener: {} };
  const openWindow = vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
  const app = open();
  await screen.findByText('3 件');

  await userEvent.click(screen.getByRole('button', { name: '印刷' }));
  const dialog = await screen.findByRole('dialog', { name: '印刷設定' });
  await userEvent.click(within(dialog).getByRole('radio', { name: 'A3 縦' }));
  await userEvent.click(within(dialog).getByRole('radio', { name: 'そのまま' }));
  await userEvent.click(within(dialog).getByRole('checkbox', { name: 'ガントも印刷する' }));
  await userEvent.click(within(dialog).getByRole('button', { name: '印刷画面を開く' }));

  await waitFor(() => expect(tab.location.href).toBe('http://localhost:3000/print/j1'));
  expect(openWindow).toHaveBeenCalledWith('', '_blank');
  expect(app.of(`${API}/print-jobs`)[0]!.body).toEqual({
    filter: { kind: 'group', op: 'and', items: [] },
    sort: [{ column: 'ID', direction: 'asc' }],
    columns: ['ID', 'STATE', 'S', 'E'],
    condition: '条件なし',
    paper: 'a3',
    orientation: 'portrait',
    fitToPaper: false,
    withGantt: true,
  });
  expect(screen.queryByRole('dialog', { name: '印刷設定' })).toBeNull();
});

it('印刷の上限を超えていたら理由を出して開けない', async () => {
  open(101);
  await screen.findByText('101 件');

  await userEvent.click(screen.getByRole('button', { name: '印刷' }));
  const dialog = await screen.findByRole('dialog', { name: '印刷設定' });

  expect(within(dialog).getByText('印刷の上限（100 行）を超えています。条件を絞ってください。')).toBeVisible();
  expect(within(dialog).getByRole('button', { name: '印刷画面を開く' })).toBeDisabled();
});
