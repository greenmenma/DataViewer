import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem, session } from '../../../test/fakeApi';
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
    [APPLY]: () => ({ revision: 13, savedAs: 'before-import_20261223_100000.json' }),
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

  expect(await screen.findByText(/^取り込みました。接続のパスワードを入力し直してください。/)).toBeVisible();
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

it('反映したら置き換える前の設定を残したことを知らせ画面全体を読み直す', async () => {
  const app = openTransfer();
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));
  const dialog = await screen.findByRole('dialog', { name: '設定を置き換えますか？' });
  expect(dialog).toHaveTextContent('置き換える前の設定は、データの場所の backups フォルダーにファイルで残します。そのファイルを取り込むと元に戻せます。');
  expect(dialog).not.toHaveTextContent('履歴と記録');
  const sessions = app.of('GET /api/session').length;
  await userEvent.click(within(dialog).getByRole('button', { name: '置き換える' }));

  const done = await screen.findByText(/置き換える前の設定は backups フォルダーの before-import_20261223_100000\.json に残しました。/);
  // ヘッダのシステム名なども新しい設定で出し直す
  await waitFor(() => expect(app.of('GET /api/session').length).toBeGreaterThan(sessions));
  // ボタンが消えても、結果の文にフォーカスを移す
  expect(document.activeElement).toBe(done);
});

it('削除がなければ確認で削除の件数を言わない', async () => {
  openTransfer({ [PREVIEW]: () => preview({ summary: [{ type: 'menu', added: 1, changed: 0, deleted: 0, unchanged: 0 }] }) });
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));

  expect(await screen.findByRole('dialog', { name: '設定を置き換えますか？' })).not.toHaveTextContent('削除');
});

it('確認した後は結果の見出しにフォーカスを移す', async () => {
  openTransfer();
  await check();

  const heading = await screen.findByRole('heading', { name: '取り込むと変わる内容' });
  await waitFor(() => expect(document.activeElement).toBe(heading));
});

it('書き出した後は結果の文にフォーカスを移す', async () => {
  URL.createObjectURL = () => 'blob:x';
  URL.revokeObjectURL = () => undefined;
  openTransfer({ 'POST /api/admin/transfer/export': () => new Response('{}', { headers: { 'Content-Disposition': 'attachment; filename=a.json' } }) });
  await userEvent.click(await screen.findByRole('button', { name: '書き出す' }));

  const result = await screen.findByText(/書き出しました/);
  await waitFor(() => expect(document.activeElement).toBe(result));
});

it('旧システムの XML はまだ選べない', async () => {
  openTransfer();

  expect(await screen.findByRole('option', { name: '旧システムの設定（XML・準備中）' })).toBeDisabled();
});

it('取り込みが終わったら成功の帯で知らせる', async () => {
  openTransfer();
  await check();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '置き換える' }));

  expect(await screen.findByText(/^取り込みました。/)).toHaveClass('notice', 'notice-success');
});

it('バックアップの戻し方は配置の手順書を案内する', async () => {
  openTransfer();

  expect(await screen.findByText(/戻し方は、配置の手順書（IIS・App Service）の「バックアップから戻す」を見てください。/)).toBeVisible();
});

it('件数が 0 のものは取り込むものとして挙げない', async () => {
  openTransfer({ [PREVIEW]: () => preview({ icons: 0, userViews: 0 }) });
  await check();

  await screen.findByRole('table', { name: '取り込むと変わる設定' });
  expect(screen.queryByText(/も取り込みます/)).toBeNull();
  expect(screen.getByText('ファイルには利用者が保存した条件と表示設定が 1 件もないため、今ある分はすべて削除されます。')).toBeVisible();
});

it('20MB を超えるファイルは送る前に断る', async () => {
  const app = openTransfer();
  const big = new File(['x'], 'big.json', { type: 'application/json' });
  Object.defineProperty(big, 'size', { value: 20 * 1024 * 1024 + 1 });
  await userEvent.upload(await screen.findByLabelText('ファイル'), big);
  await userEvent.click(screen.getByRole('button', { name: '確認する' }));

  expect(await screen.findByText('ファイルが大きすぎます。20MB までのファイルを選んでください。')).toBeVisible();
  expect(app.of(PREVIEW)).toHaveLength(0);
});

it('確認の最中にファイルを選び直しても、確認したファイルでない方は反映しない', async () => {
  let release = () => {};
  const app = openTransfer({
    [PREVIEW]: () => new Promise((resolve) => { release = () => resolve(preview()); }),
  });
  const input = await screen.findByLabelText('ファイル');
  await userEvent.upload(input, new File(['{"a":1}'], 'a.json', { type: 'application/json' }));
  await userEvent.click(screen.getByRole('button', { name: '確認する' }));

  // 確認の最中は、ファイルと形式を変えられない
  expect(input).toBeDisabled();
  expect(screen.getByLabelText('形式')).toBeDisabled();

  release();
  await userEvent.click(await screen.findByRole('button', { name: '反映する' }));
  await userEvent.click(await screen.findByRole('button', { name: '置き換える' }));

  expect(await screen.findByText(/取り込みました/)).toBeVisible();
  expect(((app.of(APPLY)[0]!.body as FormData).get('file') as File).name).toBe('a.json');
});

it('確認した後にファイルを選び直したら、前の確認の結果で反映させない', async () => {
  let release = () => {};
  openTransfer({
    [PREVIEW]: () => new Promise((resolve) => { release = () => resolve(preview()); }),
  });
  const input = await screen.findByLabelText('ファイル');
  await userEvent.upload(input, new File(['{"a":1}'], 'a.json', { type: 'application/json' }));
  await userEvent.click(screen.getByRole('button', { name: '確認する' }));
  release();
  expect(await screen.findByRole('button', { name: '反映する' })).toBeEnabled();

  await userEvent.upload(input, new File(['{"b":1}'], 'b.json', { type: 'application/json' }));

  expect(screen.queryByRole('button', { name: '反映する' })).toBeNull();
});

describe('すべての設定を消す', () => {
  const RESET = 'POST /api/admin/transfer/reset';
  const backups = (canResetAll: boolean) => ({
    'GET /api/admin/transfer/backups': () => ({ canResetAll, enabled: true, generations: 14, provider: 'sqlite', items: [] }),
  });

  it('開発環境でだけボタンを出す', async () => {
    openTransfer(backups(false));
    await screen.findByRole('heading', { name: '自動バックアップ' });
    await screen.findByText(/バックアップはまだありません/);

    expect(screen.queryByRole('button', { name: 'すべての設定を消す' })).not.toBeInTheDocument();
  });

  it('キャンセルしたら送らない', async () => {
    const app = openTransfer(backups(true));

    await userEvent.click(await screen.findByRole('button', { name: 'すべての設定を消す' }));
    const dialog = await screen.findByRole('dialog');
    expect(dialog).toHaveTextContent('消した後は管理者もいなくなり、最初に開いた人が管理者になれます。');
    await userEvent.click(within(dialog).getByRole('button', { name: 'キャンセル' }));

    expect(app.of(RESET)).toHaveLength(0);
  });

  it('確認してから消し、管理者がいない状態の画面に切り替える', async () => {
    let isReset = false;
    const app = openTransfer({
      ...backups(true),
      'GET /api/session': () => (isReset ? problem(403, 'system_access_denied') : session),
      'GET /api/setup': () => ({ canClaimAdministrator: true, userId: 'U1001', csrfToken: 't' }),
      [RESET]: () => {
        isReset = true;
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'すべての設定を消す' }));
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'すべて消す' }));

    expect(await screen.findByRole('heading', { name: 'まだ管理者がいません' })).toBeInTheDocument();
    expect(app.of(RESET)).toHaveLength(1);
  });
});
