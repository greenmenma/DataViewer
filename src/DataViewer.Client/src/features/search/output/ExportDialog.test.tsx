import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';
import { FeedbackProvider } from '../../../ui/Feedback';
import type { SearchScreen } from '../types';
import { ExportDialog } from './ExportDialog';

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
const screenOf = (rights: string[], edit: object | null = null) => ({
  id: 's1', name: '受注の検索', paging: { mode: 'infinite', pageSize: 100 }, showTotals: false, hasKey: true, searchOnOpen: true, rights,
  initialSort: [{ column: 'ID', direction: 'desc' }], edit, gantt: null, today: '2026-12-23',
  columns: [column('ID', '番号'), column('NAME', '名前'), column('NOTE', '備考', { visible: false })],
});
const API = 'POST /api/screens/s1';

function open(rights = ['view', 'export'], total = 3, routes: object = {}) {
  return openApp('/orders', {
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '受注の検索', crumbs: [] }),
    'GET /api/screens/s1': () => screenOf(rights),
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    'PUT /api/screens/s1/layouts/current': () => undefined,
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: ({ columns }: any) => ({ rows: [columns.map(() => 'v')], offset: 0, nextAfter: null, hasMore: false }),
    [`${API}/count`]: () => ({ count: total }),
    [`${API}/exports`]: () => ({ exportId: 'e1', rows: total, fileName: '受注の検索_20261223_1005.xlsx' }),
    ...routes,
  });
}

/** ファイルを受け取るリンクを押した記録。 */
function watchDownloads() {
  const clicked: { href: string; download: string }[] = [];
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    clicked.push({ href: this.href, download: this.download });
  });
  return clicked;
}

async function openDialog(item: 'Excel で出力' | 'CSV で出力') {
  await userEvent.click(await screen.findByRole('button', { name: '出力' }));
  await userEvent.click(screen.getByRole('menuitem', { name: item, hidden: true }));
  return screen.findByRole('dialog', { name: '出力' });
}

it('出力の権限がなければ出力のメニューを出さない', async () => {
  open(['view']);
  await screen.findByText('3 件');
  expect(screen.queryByRole('button', { name: '出力' })).toBeNull();
});

it('一覧と同じ条件と並び順と列で出力を頼み、終わったらファイルを受け取る', async () => {
  const app = open();
  const clicked = watchDownloads();
  await screen.findByText('3 件');

  const dialog = await openDialog('Excel で出力');
  expect(within(dialog).getByText('検索結果の全件（3 件）を出力します。')).toBeVisible();
  expect(within(dialog).getByRole('radio', { name: 'Excel' })).toBeChecked();
  await userEvent.click(within(dialog).getByRole('button', { name: '出力' }));

  await waitFor(() => expect(clicked).toHaveLength(1));
  expect(app.of(`${API}/exports`)[0]!.body).toEqual({
    filter: { kind: 'group', op: 'and', items: [] },
    sort: [{ column: 'ID', direction: 'desc' }],
    columns: ['ID', 'NAME'],
    format: 'xlsx',
    encoding: 'utf8Bom',
  });
  expect(clicked[0]).toEqual({ href: 'http://localhost:3000/api/exports/e1', download: '受注の検索_20261223_1005.xlsx' });
  expect(await screen.findByText('3 件のファイルのダウンロードを始めました。届かないときは、もう一度出力してください。')).toBeVisible();
  expect(screen.queryByRole('dialog', { name: '出力' })).toBeNull();
});

it('CSVではShift_JISとすべての列を選べる', async () => {
  const app = open();
  watchDownloads();
  await screen.findByText('3 件');

  const dialog = await openDialog('CSV で出力');
  await userEvent.click(within(dialog).getByRole('radio', { name: 'Shift_JIS' }));
  expect(within(dialog).getByText('Shift_JIS で表せない文字は「?」になります。')).toBeVisible();
  await userEvent.click(within(dialog).getByRole('radio', { name: 'すべての列' }));
  await userEvent.click(within(dialog).getByRole('button', { name: '出力' }));

  await waitFor(() => expect(app.of(`${API}/exports`)).toHaveLength(1));
  expect(app.of(`${API}/exports`)[0]!.body).toMatchObject({ format: 'csv', encoding: 'shiftJis', columns: ['ID', 'NAME', 'NOTE'] });
});

it('Excelの上限を超える件数ならExcelを選べない', async () => {
  open(['view', 'export'], 1_048_576);
  await screen.findByText('1,048,576 件');

  const dialog = await openDialog('Excel で出力');

  expect(within(dialog).getByRole('radio', { name: 'Excel' })).toBeDisabled();
  expect(within(dialog).getByRole('radio', { name: 'CSV' })).toBeChecked();
  expect(within(dialog).getByText('Excel の 1 シートに入る 1,048,575 行を超えるため、CSV で出力します。')).toBeVisible();
});

it('出力中に取り消すと要求を止める', async () => {
  const app = open(['view', 'export'], 3, { [`${API}/exports`]: () => new Promise(() => {}) });
  await screen.findByText('3 件');
  const dialog = await openDialog('CSV で出力');
  await userEvent.click(within(dialog).getByRole('button', { name: '出力' }));

  expect(await within(dialog).findByText('出力しています…')).toBeVisible();
  await userEvent.click(within(dialog).getByRole('button', { name: '取り消し' }));

  expect(app.of(`${API}/exports`)[0]!.signal!.aborted).toBe(true);
  expect(within(dialog).getByRole('button', { name: '出力' })).toBeEnabled();
});

it('出力中に画面を離れると要求を止める', async () => {
  const app = open(['view', 'export'], 3, { [`${API}/exports`]: () => new Promise(() => {}) });
  await screen.findByText('3 件');
  const dialog = await openDialog('CSV で出力');
  await userEvent.click(within(dialog).getByRole('button', { name: '出力' }));
  expect(await within(dialog).findByText('出力しています…')).toBeVisible();

  app.unmount();

  expect(app.of(`${API}/exports`)[0]!.signal!.aborted).toBe(true);
});

it('Excelでは長すぎる文字が切れることを知らせる', async () => {
  open(['view', 'export'], 3);
  await screen.findByText('3 件');

  const dialog = await openDialog('Excel で出力');
  const notice = 'Excel の 1 つのセルには 32,767 文字までしか入らないため、それより長い値は切れます。切りたくないときは CSV で出力してください。';
  expect(within(dialog).getByText(notice)).toBeVisible();
  await userEvent.click(within(dialog).getByRole('radio', { name: 'CSV' }));
  expect(within(dialog).queryByText(notice)).toBeNull();
});

it('失敗したら理由を出す', async () => {
  open(['view', 'export'], 3, {
    [`${API}/exports`]: () => problem(504, 'query_timeout', '出力が 10 分以内に終わりませんでした。条件を絞ってください。'),
  });
  await screen.findByText('3 件');
  const dialog = await openDialog('CSV で出力');
  await userEvent.click(within(dialog).getByRole('button', { name: '出力' }));

  expect(await within(dialog).findByRole('alert')).toHaveTextContent('出力が 10 分以内に終わりませんでした。条件を絞ってください。');
});

it('未保存の変更があれば含まないことを知らせる', () => {
  render(
    <FeedbackProvider>
      <ExportDialog
        screen={screenOf(['view', 'export']) as unknown as SearchScreen}
        layout={{ columns: [{ name: 'ID', width: 100, visible: true }], sort: [] }}
        filter={{ kind: 'group', op: 'and', items: [] }}
        total={3}
        hasUnsaved
        format="csv"
        onClose={() => {}}
      />
    </FeedbackProvider>,
  );

  expect(within(screen.getByRole('dialog', { name: '出力' })).getByText('保存していない変更は含みません。')).toBeVisible();
});
