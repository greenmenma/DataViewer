import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const PATH = '/api/admin/menus';

const menu = (id: string, name: string, parentId: string | null, sortOrder: number, target = `/${id}`) => ({
  id,
  version: 1,
  value: {
    parentId,
    sortOrder,
    name,
    description: '',
    backColor: '#2f7d5b',
    foreColor: '#ffffff',
    iconId: 'builtin:folder',
    linkType: target.startsWith('/') ? 'page' : 'url',
    target,
  },
});

const menus = [
  menu('a', '販売', null, 0),
  menu('a1', '受注', 'a', 0),
  menu('a2', '出荷', 'a', 1),
  menu('b', '生産', null, 1),
  menu('u', 'ポータル', null, 2, 'https://portal.example/'),
];

afterEach(closeApp);

const open = (id: string, routes = {}) =>
  openApp(`/admin/menus/${id}`, {
    [`GET ${PATH}`]: () => menus,
    'GET /api/admin/icons': () => [{ id: 'i1', name: '箱.png' }],
    [`PUT ${PATH}/${id}/position`]: () => ({}),
    ...routes,
  });

const move = async (name: string) => userEvent.click(await screen.findByRole('button', { name }));

it('階層の順に一覧を並べる', async () => {
  open('a');
  const list = within(await screen.findByRole('list', { name: 'メニューの一覧' }));

  expect(list.getAllByRole('link').map((x) => x.textContent)).toEqual(['販売', '受注', '出荷', '生産', 'ポータル']);
});

it.each([
  ['b', '上へ', { parentId: null, index: 0 }],
  ['a', '下へ', { parentId: null, index: 1 }],
  ['b', '中へ', { parentId: 'a', index: 2 }],
  ['a1', '外へ', { parentId: null, index: 1 }],
])('ボタン操作で並べ替えと階層の移動ができる：%s を%s', async (id, button, expected) => {
  const app = open(id);
  await move(button);

  await waitFor(() => expect(app.of(`PUT ${PATH}/${id}/position`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/${id}/position`)[0]!.body).toEqual({ ...expected, version: 1 });
});

it('動かせない方向のボタンは押せない', async () => {
  open('a');
  expect(await screen.findByRole('button', { name: '上へ' })).toBeDisabled();
  expect(screen.getByRole('button', { name: '中へ' })).toBeDisabled();
  expect(screen.getByRole('button', { name: '外へ' })).toBeDisabled();
  expect(screen.getByRole('button', { name: '下へ' })).toBeEnabled();
});

it('外部リンクの下には入れられない', async () => {
  open('x', { [`GET ${PATH}`]: () => [...menus, menu('x', '後ろ', null, 3)] });
  expect(await screen.findByRole('button', { name: '中へ' })).toBeDisabled();
});

it('入力すると見本がすぐ変わる', async () => {
  open('b');
  const name = await screen.findByLabelText('名前');
  await userEvent.clear(name);
  await userEvent.type(name, '製造');
  await userEvent.click(screen.getByRole('radio', { name: '工場' }));

  const preview = screen.getByRole('figure', { name: '見本' });
  expect(preview).toHaveTextContent('製造');
  expect(preview.querySelector('[data-icon]')).toHaveAttribute('data-icon', 'factory');
});

it('色の対比が足りないと警告する', async () => {
  open('b', { [`GET ${PATH}`]: () => menus.map((x) => (x.id === 'b' ? { ...x, value: { ...x.value, backColor: '#eeeeee' } } : x)) });

  expect(await screen.findByText(/文字が読みにくい色の組み合わせです/)).toBeVisible();
});

it('削除の確認に、一緒に消える数を表示する', async () => {
  const app = open('a', { [`DELETE ${PATH}/a`]: () => undefined });
  await userEvent.click(await screen.findByRole('button', { name: '削除' }));
  const dialog = within(await screen.findByRole('dialog'));
  expect(dialog.getByText(/下位のメニュー 2 個/)).toBeVisible();

  await userEvent.click(dialog.getByRole('button', { name: '削除' }));
  await waitFor(() => expect(app.of(`DELETE ${PATH}/a`)).toHaveLength(1));
  expect(app.of(`DELETE ${PATH}/a`)[0]!.url.search).toBe('?version=1');
});

it('下位に追加すると、親と URL の先頭が決まっている', async () => {
  const app = open('a', { [`POST ${PATH}`]: ({ value }: { value: object }) => ({ id: 'n', version: 1, value: { ...menus[0]!.value, ...value } }) });
  await userEvent.click(await screen.findByRole('link', { name: '下位に追加' }));
  const target = await screen.findByLabelText('URL');
  expect(target).toHaveValue('/a/');
  await userEvent.type(target, 'returns');
  await userEvent.type(screen.getByLabelText('名前'), '返品');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`POST ${PATH}`)).toHaveLength(1));
  expect(app.of(`POST ${PATH}`)[0]!.body).toMatchObject({ value: { parentId: 'a', name: '返品', target: '/a/returns', linkType: 'page' } });
});

it('画像を登録すると、そのまま選ばれる', async () => {
  const icons = [{ id: 'i1', name: '箱.png' }];
  const app = open('b', {
    'GET /api/admin/icons': () => icons,
    'POST /api/admin/icons': () => {
      icons.push({ id: 'i2', name: '車.png' });
      return icons[1];
    },
  });
  await userEvent.upload(await screen.findByLabelText('画像を登録'), new File(['x'], '車.png', { type: 'image/png' }));

  expect(await screen.findByRole('radio', { name: '車.png' })).toBeChecked();
  expect((app.of('POST /api/admin/icons')[0]!.body as FormData).get('file')).toBeInstanceOf(File);
});

it('メニューのリンク先に検索画面を選べる', async () => {
  const app = open('a1', {
    'GET /api/admin/screens': () => [{ id: 's1', version: 1, value: { name: '受注一覧', path: '/orders' } }],
    [`PUT ${PATH}/a1`]: (body: object) => ({ id: 'a1', ...body, version: 2 }),
  });
  await userEvent.selectOptions(await screen.findByLabelText('開くもの'), '検索画面');
  await userEvent.selectOptions(screen.getByLabelText('検索画面'), '受注一覧');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/a1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/a1`)[0]!.body).toMatchObject({ value: { linkType: 'screen', target: 's1' } });
});
