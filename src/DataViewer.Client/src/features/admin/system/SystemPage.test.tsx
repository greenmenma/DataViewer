import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem, session } from '../../../test/fakeApi';

const PATH = '/api/admin/settings/system';

afterEach(closeApp);

/** 版番号を確かめる、実際と同じ動きのサーバー。 */
function openSystem(put?: (body: { version: number }) => unknown) {
  let stored = { value: { systemName: 'データビュアー', iconId: '', baseColor: '#2f7d5b', showConfidential: true, confidentialText: 'Confidential', timeZone: 'Asia/Tokyo', printLimit: 5000, csvFormulaGuard: false, defaultPagingMode: 'infinite', defaultPageSize: 100, defaultTimeoutSeconds: 30 }, version: 1 };
  return {
    ...openApp('/admin/system', {
      'GET /api/admin/icons': () => [{ id: 'i1', name: '社章.png' }],
      'GET /api/session': () => ({ ...session, ...stored.value }),
      [`GET ${PATH}`]: () => stored,
      [`PUT ${PATH}`]:
        put ??
        ((body: typeof stored) => {
          stored = { value: body.value, version: body.version + 1 };
          return { version: stored.version };
        }),
    }),
    changeByOther: () => (stored = { value: { ...stored.value, systemName: '別の管理者の名前' }, version: 2 }),
  };
}

async function typeName(name: string) {
  const input = await screen.findByLabelText('システム名');
  await userEvent.clear(input);
  await userEvent.type(input, name);
  return input;
}

const save = () => userEvent.click(screen.getByRole('button', { name: '保存' }));

it('システム名を保存すると、ヘッダとタイトルがすぐ変わる', async () => {
  openSystem();
  await typeName('在庫ビューアー');
  await save();

  expect(await screen.findByRole('heading', { level: 1, name: '在庫ビューアー - システム' })).toBeVisible();
  await waitFor(() => expect(document.title).toBe('システム|在庫ビューアー'));
});

it('アイコンとベースの色を保存すると、ヘッダとウインドウのアイコンと画面の色が変わる', async () => {
  const app = openSystem();
  await userEvent.click(await screen.findByRole('radio', { name: '社章.png' }));
  fireEvent.change(screen.getByLabelText('ベースの色'), { target: { value: '#1f4e8c' } });
  await save();

  await waitFor(() => expect(document.querySelector('link[rel="icon"]')).toHaveAttribute('href', 'api/icons/i1'));
  expect(app.of(`PUT ${PATH}`)[0]?.body).toMatchObject({ value: { iconId: 'asset:i1', baseColor: '#1f4e8c' } });
  expect(within(screen.getAllByRole('banner')[0]!).getByRole('presentation')).toHaveAttribute('src', 'api/icons/i1');
  expect(document.documentElement.style.getPropertyValue('--base')).toBe('#1f4e8c');

  await userEvent.click(screen.getByRole('radio', { name: '選ばない' }));
  await save();
  await waitFor(() => expect(document.querySelector('link[rel="icon"]')).toHaveAttribute('href', './favicon.svg'));
});

it('保存に成功すると通知し、変更なしの状態に戻る', async () => {
  openSystem();
  await screen.findByLabelText('システム名');
  expect(screen.getByRole('button', { name: '保存' })).toBeDisabled();

  await typeName('新しい名前');
  expect(screen.getByText('保存していない変更があります')).toBeVisible();
  await save();

  expect(await screen.findByText('保存しました')).toBeVisible();
  expect(screen.queryByText('保存していない変更があります')).toBeNull();
  expect(screen.getByLabelText('システム名')).toHaveValue('新しい名前');
  expect(screen.getByRole('button', { name: '保存' })).toBeDisabled();
});

it('「今日」を決める地域を選べる', async () => {
  const app = openSystem();
  const select = await screen.findByLabelText('地域');
  expect(select).toHaveValue('Asia/Tokyo');

  await userEvent.selectOptions(select, 'America/New_York');
  await save();

  await screen.findByText('保存しました');
  expect(app.of(`PUT ${PATH}`)[0]?.body).toMatchObject({ value: { timeZone: 'America/New_York' } });
});

it('変更があるときに移動しようとすると確認する', async () => {
  openSystem();
  await typeName('途中');
  await userEvent.click(screen.getByRole('link', { name: 'ホーム' }));

  expect(await screen.findByRole('dialog', { name: '保存していない変更があります' })).toBeVisible();
  await userEvent.click(screen.getByRole('button', { name: '編集を続ける' }));
  expect(screen.getByLabelText('システム名')).toHaveValue('途中');

  await userEvent.click(screen.getByRole('link', { name: 'ホーム' }));
  await userEvent.click(await screen.findByRole('button', { name: '変更を破棄して移動' }));
  await waitFor(() => expect(window.location.pathname).toBe('/'));
});

it('変更がなければ確認せずに移動する', async () => {
  openSystem();
  await screen.findByLabelText('システム名');
  await userEvent.click(screen.getByRole('link', { name: 'ホーム' }));

  await waitFor(() => expect(window.location.pathname).toBe('/'));
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('ほかの管理者が先に変更していたら、入力を残したまま知らせる', async () => {
  const app = openSystem(() => problem(409, 'settings_conflict'));
  await typeName('私の名前');
  app.changeByOther();
  await save();

  expect(await screen.findByRole('dialog', { name: 'ほかの管理者が先に変更しました' })).toBeVisible();
  await userEvent.click(screen.getByRole('button', { name: '入力を残して閉じる' }));
  expect(screen.getByLabelText('システム名')).toHaveValue('私の名前');

  await save();
  await userEvent.click(await screen.findByRole('button', { name: '最新を読み込む' }));
  await waitFor(() => expect(screen.getByLabelText('システム名')).toHaveValue('別の管理者の名前'));
});

it('サーバーの入力エラーを該当する欄に表示し、最初の欄へフォーカスする', async () => {
  openSystem(() =>
    problem(400, 'validation_failed', '', [
      { field: 'confidentialText', message: '機密表示の文字を入力してください。' },
      { field: 'version', message: '欄のない誤りです。' },
    ]),
  );
  await typeName('x');
  await save();

  const input = await screen.findByLabelText('機密表示の文字');
  await waitFor(() => expect(input).toHaveFocus());
  expect(input).toBeInvalid();
  expect(input).toHaveAccessibleDescription(/機密表示の文字を入力してください。/);
  // 欄が見つからない誤りも、見落とさないように表示する
  expect(screen.getByRole('alert')).toHaveTextContent('欄のない誤りです。');
});

it('ログインが切れても入力を残し、保存し直せる', async () => {
  let isExpired = true;
  openSystem((body) => (isExpired ? new Response(null, { status: 401 }) : { version: body.version + 1 }));
  await typeName('残したい入力');
  await save();

  const dialog = await screen.findByRole('dialog', { name: 'ログインの有効期限が切れました' });
  // 画面の上の帯にも同じ案内が出るため、ダイアログの中で確かめる
  expect(within(dialog).getByRole('link', { name: '別のタブでログインし直す' })).toHaveAttribute('target', '_blank');
  isExpired = false;
  await userEvent.click(screen.getByRole('button', { name: 'もう一度保存' }));

  expect(await screen.findByText('保存しました')).toBeVisible();
});

it('管理者でない人には設定画面を表示しない', async () => {
  const app = openApp('/admin/system', { 'GET /api/session': () => ({ ...session, isAdministrator: false }) });

  expect(await screen.findByRole('heading', { name: 'この画面を表示する権限がありません' })).toBeVisible();
  expect(screen.queryByRole('navigation', { name: '設定' })).toBeNull();
  expect(app.calls).toHaveLength(1);
});

it('利用許可から外れると、次の操作で利用できない画面になる', async () => {
  const app = openSystem(() => problem(403, 'system_access_denied'));
  await typeName('x');
  app.routes['GET /api/session'] = () => problem(403, 'system_access_denied');
  await save();

  expect(await screen.findByRole('heading', { name: 'このシステムを利用できません' })).toBeVisible();
});

it('一度も保存していなくても、変えるまで保存ボタンを押せない', async () => {
  openApp('/admin/system', {
    'GET /api/admin/icons': () => [],
    [`GET ${PATH}`]: () => ({ value: { systemName: 'x', iconId: '', baseColor: '#2f7d5b', showConfidential: true, confidentialText: 'y' }, version: 0 }),
  });
  await screen.findByLabelText('システム名');
  expect(screen.getByRole('button', { name: '保存' })).toBeDisabled();
});

it('印刷の上限とCSVの数式対策を保存する', async () => {
  const app = openSystem();
  const limit = await screen.findByLabelText('印刷の上限');
  expect(limit).toHaveValue('5000');

  await userEvent.clear(limit);
  await userEvent.type(limit, '8000');
  await userEvent.click(screen.getByRole('checkbox', { name: /数式として動かないようにする/ }));
  await save();

  await screen.findByText('保存しました');
  expect(app.of(`PUT ${PATH}`)[0]?.body).toMatchObject({ value: { printLimit: 8000, csvFormulaGuard: true } });
});

it('印刷の上限が範囲の外なら理由を出して保存しない', async () => {
  const app = openSystem();
  const limit = await screen.findByLabelText('印刷の上限');
  await userEvent.clear(limit);
  await userEvent.type(limit, '99');
  await save();

  expect(await screen.findByText('印刷の上限は 100〜20,000 行で入力してください。')).toBeVisible();
  expect(app.of(`PUT ${PATH}`)).toHaveLength(0);
});

it('保存ボタンで保存した後もフォーカスを見失わない', async () => {
  openSystem();
  await typeName('新しい名前');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await screen.findByText('保存しました');
  await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'システム' })));
});

it('入力の誤りを出したら直前の「保存しました」を消す', async () => {
  let count = 0;
  openSystem((body) =>
    ++count === 1
      ? { version: body.version + 1 }
      : problem(400, 'validation', 'システム名は 1〜100 文字で入力してください。', [
          { field: 'systemName', message: 'システム名は 1〜100 文字で入力してください。' },
        ]),
  );
  await typeName('新しい名前');
  await save();
  await screen.findByText('保存しました');

  await userEvent.clear(screen.getByLabelText('システム名'));
  await save();

  expect(await screen.findByText('システム名は 1〜100 文字で入力してください。')).toBeVisible();
  expect(screen.queryByText('保存しました')).toBeNull();
});

it('新しい検索画面の既定を保存できる', async () => {
  const app = openSystem();
  await userEvent.selectOptions(await screen.findByLabelText('続きの表示'), 'page');
  const size = screen.getByLabelText('1 ページの行数');
  await userEvent.clear(size);
  await userEvent.type(size, '50');
  const timeout = screen.getByLabelText('制限時間（秒）');
  await userEvent.clear(timeout);
  await userEvent.type(timeout, '60');
  await save();

  await screen.findByText('保存しました');
  expect(app.of(`PUT ${PATH}`)[0]!.body).toMatchObject({ value: { defaultPagingMode: 'page', defaultPageSize: 50, defaultTimeoutSeconds: 60 } });
});

it('新しい検索画面の既定は範囲を外れると保存しない', async () => {
  const app = openSystem();
  const timeout = await screen.findByLabelText('制限時間（秒）');
  await userEvent.clear(timeout);
  await userEvent.type(timeout, '301');
  await save();

  expect(await screen.findByText('制限時間は 1〜300 秒で入力してください。')).toBeVisible();
  expect(app.of(`PUT ${PATH}`)).toHaveLength(0);
});

it('応答が読めない失敗でも、保存できなかったことを知らせる', async () => {
  // 途中の機器が HTML を返したときなど
  openSystem(() => new Response('<html>proxy error</html>', { status: 200, headers: { 'Content-Type': 'text/html' } }));
  await typeName('新しい名前');
  await save();

  expect(await screen.findByText('保存できませんでした。もう一度お試しください。')).toBeVisible();
  expect(screen.getByText('保存していない変更があります')).toBeVisible();
});
