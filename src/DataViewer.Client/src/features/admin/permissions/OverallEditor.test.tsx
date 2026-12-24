import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const PATH = '/api/admin/permissions/overall';
const allow = { subject: { type: 'group', id: 'g1' }, effect: 'allow' };

afterEach(closeApp);

const view = { subject: { type: 'group', id: 'g1' }, right: 'view', effect: 'allow' };
const versions = { rules: 5, entries: 3, admins: 1 };

const open = (rules: object[], routes = {}, value = {}) =>
  openApp('/admin/menus/all', {
    [`GET ${PATH}`]: () => ({ version: 9, value: { rules, entries: rules.length ? [view] : [], admins: [], versions, ...value } }),
    'GET /api/admin/menus': () => [],
    'GET /api/admin/screens': () => [],
    'GET /api/admin/groups': () => [
      { id: 'g1', version: 1, value: { name: '営業部', description: '', rules: [] } },
      { id: 'g2', version: 1, value: { name: '派遣社員', description: '', rules: [] } },
    ],
    ...routes,
  });

const saved = (body: object) => ({ ...body, version: 10 });

it('利用、権限、設定画面の利用を、1 つの表でまとめて保存できる', async () => {
  const app = open([allow], { [`PUT ${PATH}`]: saved });
  await userEvent.selectOptions(await screen.findByLabelText('追加するグループ'), '派遣社員');
  await userEvent.click(screen.getByRole('button', { name: 'グループを追加' }));
  // 追加した相手は、すべてを閲覧できる状態で始まる
  expect(screen.getByRole('button', { name: '派遣社員の利用：許可' })).toBeVisible();
  await userEvent.click(screen.getByRole('button', { name: '派遣社員の閲覧：許可' }));
  await userEvent.click(screen.getByRole('button', { name: '営業部の設定画面：未設定' }));
  await userEvent.type(screen.getByLabelText('追加するユーザー ID'), 'U9001{Enter}');
  await userEvent.click(screen.getByRole('button', { name: 'U9001の利用：許可' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}`)).toHaveLength(1));
  const g2 = { type: 'group', id: 'g2' };
  const user = { type: 'user', id: 'U9001' };
  expect(app.of(`PUT ${PATH}`)[0]!.body).toEqual({
    version: 9,
    value: {
      rules: [allow, { subject: g2, effect: 'allow' }, { subject: user, effect: 'deny' }],
      entries: [view, { subject: g2, right: 'view', effect: 'deny' }, { subject: user, right: 'view', effect: 'allow' }],
      admins: [{ ...view }],
      versions,
    },
  });
});

it('同じ相手は二度追加できない', async () => {
  open([{ subject: { type: 'user', id: 'U1' }, effect: 'allow' }], {}, { entries: [] });
  await userEvent.type(await screen.findByLabelText('追加するユーザー ID'), 'u1{Enter}');

  expect(screen.getByText('「u1」は、すでに一覧にあります。')).toBeVisible();
  expect(screen.getAllByRole('row')).toHaveLength(2);
});

it('誰も許可していないときは、使える人を知らせる', async () => {
  open([]);
  expect(await screen.findByText(/設定ファイルで指定した管理者だけ/)).toBeVisible();
});

it('自分が入れなくなる変更では、確認してから保存する', async () => {
  const app = open([allow], {
    [`PUT ${PATH}`]: (_: unknown, url: URL) =>
      url.searchParams.get('confirmed') === 'true'
        ? { version: 10, value: { rules: [], entries: [], admins: [], versions } }
        : problem(409, 'self_lockout', 'この変更を保存すると、あなたは設定画面を開けなくなります。'),
  });
  await userEvent.click(await screen.findByRole('button', { name: '「営業部」を外す' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  const dialog = within(await screen.findByRole('dialog', { name: 'あなたは設定画面に入れなくなります' }));
  expect(app.of(`PUT ${PATH}`)).toHaveLength(1);
  await userEvent.click(dialog.getByRole('button', { name: '入れなくなっても保存する' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}`)).toHaveLength(2));
  expect(app.of(`PUT ${PATH}`)[1]!.body).toEqual({ version: 9, value: { rules: [], entries: [], admins: [], versions } });
  expect(await screen.findByText('保存しました')).toBeVisible();
});

it('グループを選んだだけでは追加しない', async () => {
  open([allow]);
  await userEvent.selectOptions(await screen.findByLabelText('追加するグループ'), '派遣社員');

  expect(screen.queryByRole('row', { name: /派遣社員/ })).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: '保存' })).toBeDisabled();
});

it('保存中は入力欄を操作できず、終わると元に戻る', async () => {
  let finish = (_: object) => {};
  open([allow], { [`PUT ${PATH}`]: () => new Promise((resolve) => (finish = resolve)) });
  const input = await screen.findByLabelText('追加するユーザー ID');
  await userEvent.type(input, 'U2{Enter}');
  expect(input.closest('[inert]')).toBeNull();
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  expect(await screen.findByRole('button', { name: '保存中…' })).toBeDisabled();
  expect(input.closest('[inert]')).not.toBeNull();
  finish({ version: 10, value: { rules: [allow], entries: [view], admins: [], versions } });
  await waitFor(() => expect(input.closest('[inert]')).toBeNull());
});
