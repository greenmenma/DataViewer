import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const PATH = '/api/admin/permissions';
const g1 = { type: 'group', id: 'g1' };
const g2 = { type: 'group', id: 'g2' };

afterEach(closeApp);

const open = (resource: string, value: object[], inherited: object[] = [], routes = {}) =>
  openApp(`/admin/permissions/${resource}`, {
    [`GET ${PATH}`]: () => ['Screen:*'],
    [`GET ${PATH}/${resource}`]: () => ({ version: 7, value: { entries: value }, inherited }),
    [`PUT ${PATH}/${resource}`]: () => ({ version: 8 }),
    'GET /api/admin/groups': () => [
      { id: 'g1', version: 1, value: { name: '営業部', description: '', rules: [] } },
      { id: 'g2', version: 1, value: { name: '派遣社員', description: '', rules: [] } },
    ],
    'GET /api/admin/menus': () => [
      { id: 'm1', version: 1, value: { name: '販売', parentId: null, sortOrder: 0, linkType: 'page', target: '/sales' } },
      { id: 'm2', version: 1, value: { name: '受注', parentId: 'm1', sortOrder: 0, linkType: 'page', target: '/sales/o' } },
    ],
    ...routes,
  });

it('権限の欄をキーボードで切り替えられる', async () => {
  const app = open('Screen:*', [{ subject: g1, right: 'view', effect: 'allow' }]);
  const view = await screen.findByRole('button', { name: '営業部の閲覧：許可' });
  view.focus();
  await userEvent.keyboard(' ');
  expect(view).toHaveAccessibleName('営業部の閲覧：拒否');
  await userEvent.keyboard('{Enter}');
  expect(view).toHaveAccessibleName('営業部の閲覧：未設定');
  expect(view).toHaveFocus();

  screen.getByRole('button', { name: '営業部の出力：未設定' }).focus();
  await userEvent.keyboard(' ');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/Screen:*`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Screen:*`)[0]!.body).toEqual({
    version: 7,
    value: { entries: [{ subject: g1, right: 'export', effect: 'allow' }] },
  });
});

it('未設定の欄に引き継いだ結果を表示する', async () => {
  open('Menu:m2', [], [
    { key: 'Menu:m1', label: 'メニュー「販売」', entries: [{ subject: g1, right: 'view', effect: 'deny' }] },
    {
      key: 'Menu:*',
      label: 'すべてのメニュー',
      entries: [
        { subject: g1, right: 'view', effect: 'allow' },
        { subject: g2, right: 'view', effect: 'allow' },
      ],
    },
  ]);

  // 近い方の設定を引き継ぐ
  expect(await screen.findByRole('button', { name: '営業部の閲覧：未設定（メニュー「販売」の拒否を引き継ぐ）' })).toBeVisible();
  expect(screen.getByRole('button', { name: '派遣社員の閲覧：未設定（すべてのメニューの許可を引き継ぐ）' })).toBeVisible();
  expect(screen.queryByRole('columnheader', { name: '編集' })).toBeNull();
});

it('対象を選べて、設定があるものに印を付ける', async () => {
  open('Menu:m2', []);
  const list = within(await screen.findByRole('list', { name: '権限の対象' }));

  expect(list.getAllByRole('link').map((x) => x.textContent)).toEqual([
    'すべての検索画面設定あり',
    'すべてのメニュー',
    '販売',
    '受注',
    '設定画面',
  ]);
  expect(list.getByRole('link', { name: '受注' })).toHaveAttribute('aria-current', 'page');
});

it('追加した相手は、未設定のままなら保存しない', async () => {
  const app = open('Menu:*', []);
  await userEvent.selectOptions(await screen.findByLabelText('追加するグループ'), '営業部');
  await userEvent.click(screen.getByRole('button', { name: 'グループを追加' }));
  await userEvent.type(screen.getByLabelText('追加するユーザー ID'), 'U5{Enter}');
  await userEvent.click(screen.getByRole('button', { name: 'U5の閲覧：未設定' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/Menu:*`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Menu:*`)[0]!.body).toEqual({
    version: 7,
    value: { entries: [{ subject: { type: 'user', id: 'U5' }, right: 'view', effect: 'allow' }] },
  });
});

it('検索画面ごとに権限を設定できる', async () => {
  const app = open(
    'Screen:s1',
    [],
    [{ key: 'Screen:*', label: 'すべての検索画面', entries: [{ subject: g1, right: 'view', effect: 'allow' }] }],
    { 'GET /api/admin/screens': () => [{ id: 's1', version: 1, value: { name: '受注一覧', path: '/orders' } }] },
  );
  expect(await screen.findByRole('link', { name: '受注一覧' })).toHaveAttribute('aria-current', 'page');
  expect(await screen.findByText(/かっこ付きの文字は/)).toBeVisible();

  await userEvent.click(await screen.findByRole('button', { name: '営業部の印刷：未設定' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/Screen:s1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Screen:s1`)[0]!.body).toMatchObject({
    value: { entries: [{ subject: g1, right: 'print', effect: 'allow' }] },
  });
});

it('検索画面の権限で、編集と追加と削除はもう使えるので、使われない旨の注記を出さない', async () => {
  open('Screen:*', []);

  expect(await screen.findByText(/欄を押すたびに/)).toBeVisible();
  expect(screen.queryByText(/編集、行の追加と削除/)).toBeNull();
  expect(screen.getByText(/出力、印刷は、それぞれの機能ができてから使われます/)).toBeVisible();
});
