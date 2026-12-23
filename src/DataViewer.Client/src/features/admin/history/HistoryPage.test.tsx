import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const HISTORY = '/api/admin/history';
const entry = (id: string, action = 'save', version = 2) => ({
  id,
  type: 'group',
  name: '営業部',
  version,
  action,
  changedBy: 'U1001',
  changedAt: '2026-12-22T01:12:00Z',
});

const routes = {
  [`GET ${HISTORY}`]: (_: unknown, url: URL) =>
    url.searchParams.get('skip') === '0' ? { items: [entry('h2')], hasMore: true } : { items: [entry('h1', 'save', 1)], hasMore: false },
  [`GET ${HISTORY}/h2`]: () => ({
    entry: entry('h2'),
    before: { name: '営業', rules: [{ kind: 'groups', groupIds: ['g9'] }] },
    after: { name: '営業部', rules: [{ kind: 'groups', groupIds: ['g9'] }] },
    currentVersion: 5,
  }),
  'GET /api/admin/groups': () => [{ id: 'g9', version: 1, value: { name: '本社', description: '', rules: [] } }],
  'GET /api/admin/connections': () => [],
  'GET /api/admin/menus': () => [],
};

afterEach(closeApp);

it('以前の版に戻す前に、変更前後を表示する', async () => {
  const app = openApp('/admin/history', { ...routes, [`POST ${HISTORY}/h2/restore`]: () => ({ version: 6 }) });
  await userEvent.click(await screen.findByRole('button', { name: /変更前後を見る/ }));
  const dialog = within(await screen.findByRole('dialog', { name: 'グループ「営業部」の第 2 版' }));

  expect(await dialog.findByRole('row', { name: '名前 営業 営業部' })).toHaveClass('is-changed');
  // 変わらない項目は、求められたときだけ出す
  expect(dialog.queryByRole('row', { name: /本社/ })).toBeNull();
  await userEvent.click(dialog.getByRole('checkbox', { name: '変わらない項目も表示する' }));
  expect(dialog.getByRole('row', { name: /本社 本社$/ })).not.toHaveClass('is-changed');
  expect(app.of(`POST ${HISTORY}/h2/restore`)).toHaveLength(0);

  await userEvent.click(dialog.getByRole('button', { name: 'この変更後の内容に戻す' }));
  await waitFor(() => expect(app.of(`POST ${HISTORY}/h2/restore`)).toHaveLength(1));
  expect(app.of(`POST ${HISTORY}/h2/restore`)[0]!.body).toEqual({ version: 5 });
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
});

it('続きを読み込める', async () => {
  openApp('/admin/history', routes);
  await userEvent.click(await screen.findByRole('button', { name: 'さらに読み込む' }));

  await waitFor(() => expect(screen.getAllByRole('button', { name: /変更前後を見る/ })).toHaveLength(2));
  expect(screen.getAllByRole('row').slice(1).map((x) => x.querySelectorAll('td')[3]!.textContent)).toEqual(['変更', '追加']);
  expect(screen.queryByRole('button', { name: 'さらに読み込む' })).toBeNull();
});

it('拒否したアクセスを別のタブで見られる', async () => {
  openApp('/admin/history', {
    ...routes,
    'GET /api/admin/access-log': () => ({
      items: [{ id: 'a1', userId: 'U9001', path: '/', reason: '利用許可がない', at: '2026-12-22T00:14:00Z' }],
      hasMore: false,
    }),
  });
  await userEvent.click(await screen.findByRole('link', { name: '拒否したアクセス' }));

  expect(await screen.findByRole('row', { name: /U9001 \/ 利用許可がない/ })).toBeVisible();
});

it('データの変更を、結果の分からないものも含めて別のタブで見られる', async () => {
  openApp('/admin/history?tab=data', {
    'GET /api/admin/data-changes': () => ({
      items: [
        {
          id: 'c1', operationId: 'o1', userId: 'U2001', screenId: 's1', screenName: '受注一覧', action: 'update',
          rowKey: { ORDER_NO: '7' }, changes: { AMOUNT: { old: '100', new: '200' } }, result: 'unknown', at: '2026-12-23T01:00:00Z',
        },
        {
          id: 'c2', operationId: 'o2', userId: 'U2001', screenId: 's1', screenName: '受注一覧', action: 'delete',
          rowKey: { ORDER_NO: '8' }, changes: [], result: 'failed', at: '2026-12-23T00:00:00Z',
        },
      ],
      hasMore: false,
    }),
  });

  const rows = await screen.findAllByRole('row');
  expect(screen.getByRole('link', { name: 'データの変更' })).toHaveAttribute('aria-current', 'page');
  expect(within(rows[1]!).getAllByRole('cell').map((x) => x.textContent)).toEqual([
    expect.any(String), 'U2001', '受注一覧', '変更', 'ORDER_NO=7', 'AMOUNT：100 → 200', '結果不明',
  ]);
  expect(within(rows[2]!).getAllByRole('cell').map((x) => x.textContent).slice(3)).toEqual(['削除', 'ORDER_NO=8', '', '取り消し']);
});

it('名前が種類と同じ設定は、ダイアログの見出しで名前を重ねない', async () => {
  const system = { ...entry('h2'), type: 'appSetting', name: 'システム' };
  openApp('/admin/history', {
    ...routes,
    [`GET ${HISTORY}`]: () => ({ items: [system], hasMore: false }),
    [`GET ${HISTORY}/h2`]: () => ({ entry: system, before: { systemName: 'A' }, after: { systemName: 'B' }, currentVersion: 5 }),
  });
  await userEvent.click(await screen.findByRole('button', { name: /変更前後を見る/ }));

  expect(await screen.findByRole('dialog', { name: 'システムの第 2 版' })).toBeVisible();
});

it.each([
  ['permissions', '検索画面「受注」の権限', '検索画面「受注」の権限の第 2 版'],
  ['appSetting', '認証', '認証の第 2 版'],
  ['accessRules', '利用許可', '利用許可の第 2 版'],
])('名前が種類を含む設定（%s）は、見出しで種類を重ねない', async (type, name, title) => {
  const item = { ...entry('h2'), type, name };
  openApp('/admin/history', {
    ...routes,
    [`GET ${HISTORY}`]: () => ({ items: [item], hasMore: false }),
    [`GET ${HISTORY}/h2`]: () => ({ entry: item, before: {}, after: {}, currentVersion: 5 }),
  });
  await userEvent.click(await screen.findByRole('button', { name: /変更前後を見る/ }));

  expect(await screen.findByRole('dialog', { name: title })).toBeVisible();
});

it('変更がないときの文は対象の選択と離して置く', async () => {
  openApp('/admin/history', { ...routes, [`GET ${HISTORY}`]: () => ({ items: [], hasMore: false }) });

  expect(await screen.findByText('変更はまだありません。')).toHaveClass('table-empty');
});
