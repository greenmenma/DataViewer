import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const PATH = '/api/admin/connections';

const sales = {
  id: 'c1',
  version: 3,
  value: {
    name: '販売DB',
    provider: 'sqlServer',
    host: 'sales-db.example',
    port: null,
    database: 'Sales',
    integratedSecurity: false,
    trustServerCertificate: false,
    read: { userName: 'reader', hasPassword: true },
    write: null,
  },
};

afterEach(closeApp);

const open = (path = '/admin/connections/c1', routes = {}) =>
  openApp(path, { [`GET ${PATH}`]: () => [sales], [`GET ${PATH}/c1`]: () => sales, ...routes });

it('接続先を変えると、パスワードの再入力を求める', async () => {
  const app = open(undefined, {
    [`PUT ${PATH}/c1`]: (body: { value: object }) => ({ id: 'c1', version: 4, value: { ...sales.value, ...body.value } }),
  });
  const host = await screen.findByLabelText('サーバー');
  expect(screen.getByLabelText('参照用のパスワード')).toHaveAttribute('placeholder', '保存済み');

  await userEvent.type(host, 'x');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  const password = screen.getByLabelText('参照用のパスワード');
  expect(password).toBeInvalid();
  expect(password).toHaveAccessibleDescription(/入力し直してください/);
  expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(0);

  await userEvent.type(password, 'secret');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  await waitFor(() => expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/c1`)[0]!.body).toMatchObject({
    version: 3,
    value: { host: 'sales-db.examplex', port: null, read: { userName: 'reader', password: 'secret' }, write: null },
  });
  expect(await screen.findByText('保存しました')).toBeVisible();
  // 入力したパスワードを画面に残さない
  expect(screen.getByLabelText('参照用のパスワード')).toHaveValue('');
});

it('パスワードを変えなければ、今の値を残すよう送る', async () => {
  const app = open(undefined, { [`PUT ${PATH}/c1`]: () => ({ ...sales, version: 4 }) });
  await userEvent.type(await screen.findByLabelText('名前'), '2');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/c1`)[0]!.body).toMatchObject({ value: { read: { password: null } } });
});

it('接続テストの結果を表示する', async () => {
  let ok = false;
  const app = open(undefined, {
    [`POST ${PATH}/test`]: () => ({ ok, message: ok ? '接続できました。' : 'ユーザー名かパスワードが違います。' }),
  });
  const button = await screen.findByRole('button', { name: '接続を確認' });
  await userEvent.click(button);
  expect(await screen.findByText('ユーザー名かパスワードが違います。')).toBeVisible();
  expect(app.of(`POST ${PATH}/test`)[0]!.body).toMatchObject({ id: 'c1', value: { host: 'sales-db.example' } });

  ok = true;
  await userEvent.click(button);
  expect(await screen.findByText('接続できました。')).toBeVisible();
  // 入力を変えたら、前の結果は当てにならない
  await userEvent.type(screen.getByLabelText('データベース'), '2');
  expect(screen.queryByText('接続できました。')).toBeNull();
});

it('接続を追加すると一覧に並び、その接続が開く', async () => {
  const items = [sales];
  const app = open('/admin/connections/new', {
    [`GET ${PATH}`]: () => items,
    [`POST ${PATH}`]: ({ value }: { value: { name: string } }) => {
      const added = { ...sales, id: 'c2', version: 1, value: { ...sales.value, name: value.name } };
      items.push(added);
      app.routes[`GET ${PATH}/c2`] = () => added;
      return added;
    },
  });
  await userEvent.type(await screen.findByLabelText('名前'), '生産DB');
  await userEvent.selectOptions(screen.getByLabelText('種類'), 'Oracle');
  expect(screen.getByLabelText('サービス名')).toBeVisible();
  expect(screen.queryByLabelText('Windows 認証で接続する')).toBeNull();
  await userEvent.type(screen.getByLabelText('サーバー'), 'h');
  await userEvent.type(screen.getByLabelText('サービス名'), 'd');
  await userEvent.type(screen.getByLabelText('参照用のユーザー名'), 'u');
  await userEvent.type(screen.getByLabelText('参照用のパスワード'), 'p');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(window.location.pathname).toBe('/admin/connections/c2'));
  const list = within(screen.getByRole('list', { name: '接続の一覧' }));
  expect(await list.findByRole('link', { name: /生産DB/ })).toHaveAttribute('aria-current', 'page');
  expect(app.of(`POST ${PATH}`)[0]!.body).toMatchObject({ value: { provider: 'oracle' } });
});

it('使用中の接続を削除しようとすると、使っている場所を表示する', async () => {
  open(undefined, {
    [`DELETE ${PATH}/c1`]: () => problem(409, 'in_use', '使われているため削除できません：グループ「営業」'),
  });
  await userEvent.click(await screen.findByRole('button', { name: '削除' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '削除' }));

  expect(await screen.findByRole('dialog', { name: '削除できません' })).toHaveTextContent('グループ「営業」');
});

it('接続がないときは、追加を案内する', async () => {
  open('/admin/connections', { [`GET ${PATH}`]: () => [] });

  expect(await screen.findByText('接続がまだありません')).toBeVisible();
  expect(screen.getByText('「接続を追加」から、検索するデータベースや、表示名のマスタを読むデータベースを登録してください。')).toBeVisible();
  await userEvent.click(screen.getByRole('link', { name: '接続を追加' }));
  expect(await screen.findByLabelText('名前')).toBeVisible();
});

it('自分が入れなくなる接続の変更では、確認してから保存する', async () => {
  const app = open(undefined, {
    [`PUT ${PATH}/c1`]: (_: unknown, url: URL) =>
      url.searchParams.get('confirmed') === 'true'
        ? { ...sales, version: 4 }
        : problem(409, 'self_lockout', '保存すると、あなたは設定画面に入れなくなります。'),
  });
  await userEvent.type(await screen.findByLabelText('名前'), '2');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  await userEvent.click(await screen.findByRole('button', { name: '入れなくなっても保存する' }));

  expect(await screen.findByText('保存しました')).toBeVisible();
  expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(2);
});

it('確認の最中に入力を変えたら、変える前の値での結果は出さない', async () => {
  let release = () => {};
  open(undefined, {
    [`POST ${PATH}/test`]: () => new Promise((resolve) => { release = () => resolve({ ok: true, message: '接続できました。' }); }),
  });
  await userEvent.click(await screen.findByRole('button', { name: '接続を確認' }));
  await userEvent.type(screen.getByLabelText('データベース'), '2');
  release();

  await waitFor(() => expect(screen.getByRole('button', { name: '接続を確認' })).toBeEnabled());
  expect(screen.queryByText('接続できました。')).toBeNull();
});

it('Ctrl+S で保存し、変更がなければ送らない', async () => {
  const app = open(undefined, { [`PUT ${PATH}/c1`]: () => ({ ...sales, version: 4 }) });
  const name = await screen.findByLabelText('名前');
  await userEvent.keyboard('{Control>}s{/Control}');
  expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(0);

  await userEvent.type(name, '2');
  await userEvent.keyboard('{Control>}s{/Control}');
  await waitFor(() => expect(app.of(`PUT ${PATH}/c1`)).toHaveLength(1));
});

it('保存していない変更を、確かめてから元に戻す', async () => {
  open();
  const name = await screen.findByLabelText('名前');
  expect(screen.queryByRole('button', { name: '元に戻す' })).toBeNull();
  await userEvent.type(name, '2');
  await userEvent.click(screen.getByRole('button', { name: '元に戻す' }));
  await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'やめる' }));
  expect(name).toHaveValue('販売DB2');

  await userEvent.click(screen.getByRole('button', { name: '元に戻す' }));
  await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: '元に戻す' }));
  await waitFor(() => expect(screen.getByLabelText('名前')).toHaveValue('販売DB'));
  expect(screen.getByRole('button', { name: '保存' })).toBeDisabled();
});

it('接続が多いときだけ、名前で絞り込める', async () => {
  const items = Array.from({ length: 11 }, (_, i) => ({ ...sales, id: `c${i + 1}`, value: { ...sales.value, name: `ＤＢ${i + 1}` } }));
  open(undefined, { [`GET ${PATH}`]: () => items });
  const filter = await screen.findByRole('searchbox');
  await userEvent.type(filter, 'db11');
  expect(screen.getByRole('link', { name: /ＤＢ11/ })).toBeVisible();
  expect(screen.queryByRole('link', { name: /ＤＢ2/ })).toBeNull();
  await userEvent.type(filter, 'x');
  expect(screen.getByText('見つかりません')).toBeVisible();
});
