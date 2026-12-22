import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const PATH = '/api/admin/access-rules';
const allow = { subject: { type: 'group', id: 'g1' }, effect: 'allow' };

afterEach(closeApp);

const open = (rules: object[], routes = {}) =>
  openApp('/admin/access', {
    [`GET ${PATH}`]: () => ({ version: rules.length ? 5 : 0, value: { rules } }),
    'GET /api/admin/groups': () => [
      { id: 'g1', version: 1, value: { name: '営業部', description: '', rules: [] } },
      { id: 'g2', version: 1, value: { name: '派遣社員', description: '', rules: [] } },
    ],
    ...routes,
  });

it('グループとユーザーを、許可か拒否で並べられる', async () => {
  const app = open([allow], { [`PUT ${PATH}`]: () => ({ version: 6 }) });
  await userEvent.selectOptions(await screen.findByLabelText('追加するグループ'), '派遣社員');
  await userEvent.click(screen.getByRole('button', { name: 'グループを追加' }));
  await userEvent.type(screen.getByLabelText('追加するユーザー ID'), 'U9001{Enter}');
  await userEvent.click(within(screen.getByRole('row', { name: /U9001/ })).getByRole('button', { name: /許可/ }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}`)[0]!.body).toEqual({
    version: 5,
    value: {
      rules: [
        allow,
        { subject: { type: 'group', id: 'g2' }, effect: 'allow' },
        { subject: { type: 'user', id: 'U9001' }, effect: 'deny' },
      ],
    },
  });
});

it('同じ相手は二度追加できない', async () => {
  open([{ subject: { type: 'user', id: 'U1' }, effect: 'allow' }]);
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
        ? { version: 6 }
        : problem(409, 'self_lockout', 'この変更を保存すると、あなたは設定画面を開けなくなります。'),
  });
  await userEvent.click(await screen.findByRole('button', { name: '「営業部」を外す' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  const dialog = within(await screen.findByRole('dialog', { name: 'あなたは設定画面に入れなくなります' }));
  expect(app.of(`PUT ${PATH}`)).toHaveLength(1);
  await userEvent.click(dialog.getByRole('button', { name: '入れなくなっても保存する' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}`)).toHaveLength(2));
  expect(app.of(`PUT ${PATH}`)[1]!.body).toEqual({ version: 5, value: { rules: [] } });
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
  finish({ version: 6 });
  await waitFor(() => expect(input.closest('[inert]')).toBeNull());
});
