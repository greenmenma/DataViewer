import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const PATH = '/api/admin/permissions';
const g1 = { type: 'group', id: 'g1' };
const g2 = { type: 'group', id: 'g2' };

afterEach(closeApp);

const menuItem = (id: string, name: string, parentId: string | null, linkType = 'page', target = `/${id}`) => ({
  id,
  version: 1,
  value: { name, parentId, sortOrder: 0, linkType, target, iconId: 'builtin:folder', backColor: '#2f7d5b', foreColor: '#ffffff', description: '' },
});

const open = (id: string, resource: string, value: object, inherited: object[] = [], routes = {}) =>
  openApp(`/admin/menus/${id}/permissions`, {
    [`GET ${PATH}`]: () => ['Menu:m1', 'Screen:s1'],
    [`GET ${PATH}/${resource}`]: () => ({ version: 7, value: { inherits: true, entries: [], ...value }, inherited, button: null }),
    [`PUT ${PATH}/${resource}`]: () => ({ version: 8 }),
    'GET /api/admin/groups': () => [
      { id: 'g1', version: 1, value: { name: '営業部', description: '', rules: [] } },
      { id: 'g2', version: 1, value: { name: '派遣社員', description: '', rules: [] } },
    ],
    'GET /api/admin/menus': () => [
      menuItem('m1', '販売', null),
      menuItem('m2', '受注一覧', 'm1', 'screen', 's1'),
      menuItem('u', 'ポータル', null, 'url', 'https://portal.example/'),
    ],
    'GET /api/admin/screens': () => [{ id: 's1', version: 1, value: { name: '受注一覧', path: '/m1/orders' } }],
    ...routes,
  });

const save = () => userEvent.click(screen.getByRole('button', { name: '保存' }));

it('権限の欄をキーボードで切り替えられる', async () => {
  const app = open('m1', 'Menu:m1', { entries: [{ subject: g1, right: 'view', effect: 'allow' }] });
  const view = await screen.findByRole('button', { name: '営業部の閲覧：許可' });
  view.focus();
  await userEvent.keyboard(' ');
  expect(view).toHaveAccessibleName('営業部の閲覧：拒否');
  await userEvent.keyboard('{Enter}');
  expect(view).toHaveAccessibleName('営業部の閲覧：未設定');
  expect(view).toHaveFocus();

  // フォルダーにも、下の検索画面に引き継ぐ権限をすべて設定できる
  screen.getByRole('button', { name: '営業部の出力：未設定' }).focus();
  await userEvent.keyboard(' ');
  await save();

  await waitFor(() => expect(app.of(`PUT ${PATH}/Menu:m1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Menu:m1`)[0]!.body).toEqual({
    version: 7,
    value: { inherits: true, entries: [{ subject: g1, right: 'export', effect: 'allow' }] },
  });
});

const inherited = [
  { key: 'Menu:m1', label: 'メニュー「販売」', entries: [{ subject: g1, right: 'view', effect: 'deny' }] },
  {
    key: 'Screen:*',
    label: '「全体」',
    entries: [
      { subject: g1, right: 'view', effect: 'allow' },
      { subject: g2, right: 'view', effect: 'allow' },
    ],
  },
];

it('未設定の欄に、近い方から引き継いだ結果を表示する', async () => {
  open('m2', 'Screen:s1', {}, inherited);

  expect(await screen.findByRole('button', { name: '営業部の閲覧：未設定（メニュー「販売」の拒否を引き継ぐ）' })).toBeVisible();
  expect(screen.getByRole('button', { name: '派遣社員の閲覧：未設定（「全体」の許可を引き継ぐ）' })).toBeVisible();
});

it('引き継がないようにすると、引き継いだ結果を出さずに保存する', async () => {
  const app = open('m2', 'Screen:s1', {}, inherited);
  await userEvent.click(await screen.findByLabelText('上のフォルダーと「全体」の設定を引き継ぐ'));
  expect(screen.queryByRole('button', { name: /営業部の閲覧/ })).toBeNull();
  expect(screen.getByText(/ここで「許可」にした人だけが使えます/)).toBeVisible();
  await save();

  await waitFor(() => expect(app.of(`PUT ${PATH}/Screen:s1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Screen:s1`)[0]!.body).toEqual({ version: 7, value: { inherits: false, entries: [] } });
});

it('追加した相手は、未設定のままなら保存しない', async () => {
  const app = open('m1', 'Menu:m1', {});
  await userEvent.selectOptions(await screen.findByLabelText('追加するグループ'), '営業部');
  await userEvent.click(screen.getByRole('button', { name: 'グループを追加' }));
  await userEvent.type(screen.getByLabelText('追加するユーザー ID'), 'U5{Enter}');
  await userEvent.click(screen.getByRole('button', { name: 'U5の閲覧：未設定' }));
  await save();

  await waitFor(() => expect(app.of(`PUT ${PATH}/Menu:m1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/Menu:m1`)[0]!.body).toMatchObject({
    value: { entries: [{ subject: { type: 'user', id: 'U5' }, right: 'view', effect: 'allow' }] },
  });
});

it('個別に設定があるものに、ツリーで印を付ける', async () => {
  open('m1', 'Menu:m1', {});
  const list = within(await screen.findByRole('list', { name: 'メニューの一覧' }));

  await waitFor(() =>
    expect(list.getAllByRole('link').map((x) => x.textContent)).toEqual(['全体利用許可と権限', '販売権限あり', '受注一覧権限あり', 'ポータル']),
  );
});

it('外部の URL では、見えるかどうかだけを決める', async () => {
  open('u', 'Menu:u', { entries: [{ subject: g1, right: 'view', effect: 'allow' }] });

  expect(await screen.findByRole('button', { name: '営業部の閲覧：許可' })).toBeVisible();
  expect(screen.queryByRole('columnheader', { name: '編集' })).toBeNull();
});

it('前の版でボタンだけに付けた権限が残っていれば、消せる', async () => {
  const app = open('m2', 'Screen:s1', {}, [], {
    [`GET ${PATH}/Screen:s1`]: () => ({ version: 7, value: { inherits: true, entries: [] }, inherited: [], button: 'Menu:m2' }),
    [`DELETE ${PATH}/Menu:m2`]: () => undefined,
  });
  await userEvent.click(await screen.findByRole('button', { name: 'ボタンだけの権限を消す' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '消す' }));

  await waitFor(() => expect(app.of(`DELETE ${PATH}/Menu:m2`)).toHaveLength(1));
});
