import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';
import type { ImportPreview } from './transferTypes';

const PREVIEW = 'POST /api/admin/transfer/import/preview';
const APPLY = 'POST /api/admin/transfer/import/apply';

afterEach(closeApp);

const preview = (overrides: Partial<ImportPreview> = {}): ImportPreview => ({
  baseRevision: 12,
  summary: [
    { type: 'connection', added: 1, changed: 0, deleted: 0, unchanged: 0 },
    { type: 'menu', added: 2, changed: 1, deleted: 2, unchanged: 5 },
  ],
  icons: 1,
  userViews: 3,
  notes: [{ level: 'review', target: '接続「受注DB」', message: '接続「受注DB」：パスワードを入力し直してください。' }],
  errors: [],
  canApply: true,
  ...overrides,
});

function openTransfer(routes: Record<string, (body: unknown) => unknown> = {}) {
  return openApp('/admin/transfer', {
    'GET /api/admin/transfer/backups': () => ({
      enabled: true,
      generations: 14,
      provider: 'sqlite',
      items: [{ name: '20261223', createdAt: '2026-12-23T00:01:00Z', sizeBytes: 2_500_000 }],
    }),
    [PREVIEW]: () => preview(),
    [APPLY]: () => ({ revision: 13 }),
    ...routes,
  });
}

async function check() {
  await userEvent.upload(await screen.findByLabelText('ファイル'), new File(['{}'], 'settings.json', { type: 'application/json' }));
  await userEvent.click(screen.getByRole('button', { name: '確認する' }));
}

it('確認の結果を表と注記で出す', async () => {
  openTransfer();
  await check();

  const table = await screen.findByRole('table', { name: '取り込むと変わる設定' });
  const menu = within(table).getByRole('row', { name: /メニュー/ });
  expect(within(menu).getAllByRole('cell').map((x) => x.textContent)).toEqual(['メニュー', '2', '1', '2', '5']);
  const review = screen.getByRole('region', { name: '手直しが必要' });
  expect(within(review).getByText('接続「受注DB」：パスワードを入力し直してください。')).toBeVisible();
  expect(screen.getByText('アイコン 1 件、利用者が保存した条件と表示設定 3 件も取り込みます。')).toBeVisible();
});

it('誤りがあると反映できない', async () => {
  openTransfer({ [PREVIEW]: () => preview({ canApply: false, errors: [{ field: 'name', message: 'メニューの名前が重なっています。' }] }) });
  await check();

  expect(await screen.findByText('メニューの名前が重なっています。')).toBeVisible();
  expect(screen.getByRole('button', { name: '反映する' })).toBeDisabled();
});

it('反映の前に削除の件数を示して確かめる', async () => {
  const app = openTransfer();
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));

  const dialog = await screen.findByRole('dialog', { name: '設定を置き換えますか？' });
  expect(within(dialog).getByText(/削除 2 件を含みます/)).toBeVisible();
  await userEvent.click(within(dialog).getByRole('button', { name: '置き換える' }));

  expect(await screen.findByText('取り込みました。接続のパスワードを入力し直してください。')).toBeVisible();
  const sent = app.of(APPLY)[0]!.body as FormData;
  expect([sent.get('format'), sent.get('baseRevision')]).toEqual(['json', '12']);
});

it('設定が変わっていたら確認からやり直すよう知らせる', async () => {
  openTransfer({
    [APPLY]: () => problem(409, 'settings_changed', '確認の後にほかの管理者が設定を変えました。もう一度ファイルを選んで確認してください。'),
  });
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));
  await userEvent.click(await screen.findByRole('button', { name: '置き換える' }));

  expect(await screen.findByText('確認の後にほかの管理者が設定を変えました。もう一度ファイルを選んで確認してください。')).toBeVisible();
  expect(screen.queryByRole('table', { name: '取り込むと変わる設定' })).toBeNull();
});

it('自分が入れなくなるときは確かめてから反映する', async () => {
  let count = 0;
  const app = openTransfer({
    [APPLY]: () =>
      ++count === 1 ? problem(409, 'self_lockout', '保存すると、あなたは設定画面に入れなくなります。理由：許可がありません') : { revision: 13 },
  });
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));
  await userEvent.click(await screen.findByRole('button', { name: '置き換える' }));

  const dialog = await screen.findByRole('dialog', { name: '設定画面に入れなくなります' });
  await userEvent.click(within(dialog).getByRole('button', { name: 'それでも反映する' }));

  expect(await screen.findByText(/取り込みました/)).toBeVisible();
  expect((app.of(APPLY)[1]!.body as FormData).get('confirmed')).toBe('true');
});

it('形式の誤りは理由を出す', async () => {
  openTransfer({ [PREVIEW]: () => problem(400, 'import_format', 'このシステムの設定ファイルではありません。') });
  await check();

  expect(await screen.findByText('このシステムの設定ファイルではありません。')).toBeVisible();
});

it('書き出しで含めるかを送る', async () => {
  vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: () => 'blob:x', revokeObjectURL: () => {} }));
  const app = openTransfer({
    'POST /api/admin/transfer/export': () =>
      new Response('{}', { headers: { 'Content-Disposition': 'attachment; filename=dataviewer-settings_20261223_1000.json' } }),
  });
  await userEvent.click(await screen.findByLabelText('利用者が保存した条件と表示設定も含める'));
  await userEvent.click(screen.getByRole('button', { name: '書き出す' }));

  expect(await screen.findByText('書き出しました：dataviewer-settings_20261223_1000.json')).toBeVisible();
  expect(app.of('POST /api/admin/transfer/export')[0]!.body).toEqual({ includeUserViews: false });
});

it('バックアップの一覧を出す', async () => {
  openTransfer();

  const table = await screen.findByRole('table', { name: 'バックアップ' });
  expect(within(table).getByText('2026/12/23')).toBeVisible();
  expect(within(table).getByText('2.4 MB')).toBeVisible();
  expect(screen.getByText(/毎日 1 回、DB と暗号化の鍵を写し、14 世代残します。/)).toBeVisible();
});

it('SQL Server ではDBのバックアップを任せると示す', async () => {
  openTransfer({
    'GET /api/admin/transfer/backups': () => ({ enabled: true, generations: 14, provider: 'sqlServer', items: [] }),
  });

  expect(await screen.findByText(/SQL Server の DB は、SQL Server のバックアップで守ってください。/)).toBeVisible();
});

it('設定の左に移行・バックアップがある', async () => {
  openTransfer();

  expect(await screen.findByRole('link', { name: '移行・バックアップ' })).toHaveAttribute('aria-current', 'page');
});
