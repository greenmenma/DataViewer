import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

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

const screenItem = (id: string, name: string, path: string) => ({
  id,
  version: 1,
  value: {
    name,
    path,
    connectionId: 'c1',
    source: { mode: 'sql', schema: null, table: null, withClause: '', sql: 'SELECT 1', timeoutSeconds: 30, keyColumns: [] },
    columns: [],
    initialSort: [],
    paging: { mode: 'infinite', pageSize: 100 },
    showTotals: false,
    restrictions: [],
    schemaVersion: 1,
  },
});

const screens: ReturnType<typeof screenItem>[] = [];

/** 「販売」の下に置いた検索画面と、どこにも置いていない検索画面がある状態。 */
const withScreens = {
  [`GET ${PATH}`]: () => [
    ...menus,
    { ...menu('s', '受注一覧', 'a', 2), value: { ...menu('s', '受注一覧', 'a', 2).value, linkType: 'screen', target: 's1' } },
  ],
  'GET /api/admin/screens': () => [screenItem('s1', '受注一覧', '/a/list'), screenItem('s2', '棚卸', '/stock')],
};

afterEach(closeApp);

const open = (id: string, routes = {}) =>
  openApp(`/admin/menus/${id}`, {
    [`GET ${PATH}`]: () => menus,
    'GET /api/admin/icons': () => [{ id: 'i1', name: '箱.png' }],
    'GET /api/admin/screens': () => screens,
    [`PUT ${PATH}/${id}/position`]: () => ({}),
    ...routes,
  });

const move = async (name: string) => userEvent.click(await screen.findByRole('button', { name }));

it('階層の順に一覧を並べる', async () => {
  open('a');
  const list = within(await screen.findByRole('list', { name: 'メニューの一覧' }));

  expect(list.getAllByRole('link').map((x) => x.textContent)).toEqual(['全体利用許可と権限', '販売', '受注', '出荷', '生産', 'ポータル']);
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
  expect(dialog.getByText(/下にある 2 個/)).toBeVisible();

  await userEvent.click(dialog.getByRole('button', { name: '削除' }));
  await waitFor(() => expect(app.of(`DELETE ${PATH}/a`)).toHaveLength(1));
  expect(app.of(`DELETE ${PATH}/a`)[0]!.url.search).toBe('?version=1');
});

it('フォルダーを選んで追加すると、その下に入り、URL の親の部分は変えられない', async () => {
  const app = open('a', { [`POST ${PATH}`]: ({ value }: { value: object }) => ({ id: 'n', version: 1, value: { ...menus[0]!.value, ...value } }) });
  const tools = within(await screen.findByRole('group', { name: '「販売」の下に追加' }));
  await userEvent.click(tools.getByRole('link', { name: '＋ フォルダー' }));
  const target = await screen.findByLabelText('URL');
  expect(target).toHaveValue('');
  expect(screen.getByText('/a/')).toBeVisible();
  // 先頭の「/」は、親の部分と重なるため入れない
  await userEvent.type(target, '/returns');
  await userEvent.type(screen.getByLabelText('名前'), '返品');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`POST ${PATH}`)).toHaveLength(1));
  expect(app.of(`POST ${PATH}`)[0]!.body).toMatchObject({ value: { parentId: 'a', name: '返品', target: '/a/returns', linkType: 'page' } });
});

it('親の URL から始まらない前からの URL は、選んだときだけ合わせる', async () => {
  const app = open('a1', {
    [`GET ${PATH}`]: () => menus.map((x) => (x.id === 'a1' ? menu('a1', '受注', 'a', 0, '/old/orders') : x)),
    [`PUT ${PATH}/a1`]: (body: object) => ({ id: 'a1', ...body, version: 2 }),
  });
  expect(await screen.findByLabelText('URL')).toHaveAttribute('readonly');
  await userEvent.click(screen.getByRole('button', { name: '親の URL に合わせる' }));
  expect(screen.getByLabelText('URL')).toHaveValue('orders');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/a1`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}/a1`)[0]!.body).toMatchObject({ value: { target: '/a/orders' } });
});

it('検索画面もツリーに並び、置いていない画面も分けて並ぶ', async () => {
  open('s', withScreens);
  const list = within(await screen.findByRole('list', { name: 'メニューの一覧' }));
  expect(list.getByRole('link', { name: '受注一覧' })).toHaveAttribute('aria-current', 'page');
  expect(within(list.getByRole('list', { name: 'メニューにない検索画面' })).getByRole('link', { name: '棚卸' })).toBeVisible();

  const sections = within(screen.getByRole('navigation', { name: '設定の区分' }));
  expect(sections.getAllByRole('link').map((x) => x.textContent)).toEqual(['検索画面', 'ボタンの見た目', '権限']);
  expect(screen.getByLabelText('URL')).toHaveValue('list');
  await userEvent.click(sections.getByRole('link', { name: 'ボタンの見た目' }));
  expect(await screen.findByRole('figure', { name: '見本' })).toBeVisible();
});

it('フォルダーの下に、検索画面とボタンを一度に作れる', async () => {
  const app = open('new?kind=screen&parent=a', {
    ...withScreens,
    'GET /api/admin/settings/system': () => ({ version: 0, value: { defaultPagingMode: 'page', defaultPageSize: 50, defaultTimeoutSeconds: 60 } }),
    'POST /api/admin/screens': ({ value }: { value: object }) => ({ id: 's9', version: 1, value, menuId: 'm9' }),
  });
  await userEvent.type(await screen.findByLabelText('名前'), '返品一覧');
  await userEvent.type(screen.getByLabelText('URL'), 'returns');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of('POST /api/admin/screens')).toHaveLength(1));
  const call = app.of('POST /api/admin/screens')[0]!;
  expect(Object.fromEntries(call.url.searchParams)).toEqual({ place: 'true', parentId: 'a' });
  expect(call.body).toMatchObject({ value: { name: '返品一覧', path: '/a/returns', searchOnOpen: false } });
});

it('フォルダーを消すと定義も消える検索画面を、確認で示す', async () => {
  open('a', withScreens);
  await userEvent.click(await screen.findByRole('button', { name: '削除' }));

  const dialog = within(await screen.findByRole('dialog'));
  expect(dialog.getByText('下にある 3 個も一緒に消えます。')).toBeVisible();
  expect(dialog.getByText('検索画面の定義も消えます：受注一覧')).toBeVisible();
});

it('置いていない検索画面を、メニューに置ける', async () => {
  const app = open('screen:s2', { ...withScreens, [`POST ${PATH}`]: ({ value }: { value: object }) => ({ id: 'n', version: 1, value }) });
  await userEvent.click(await screen.findByRole('button', { name: 'メニューに置く' }));

  await waitFor(() => expect(app.of(`POST ${PATH}`)).toHaveLength(1));
  expect(app.of(`POST ${PATH}`)[0]!.body).toMatchObject({ value: { parentId: null, name: '棚卸', linkType: 'screen', target: 's2' } });
});

it.each([
  ['/admin/screens/s1', '/admin/menus/s'],
  ['/admin/screens/s2', '/admin/menus/screen%3As2'],
  ['/admin/permissions/Screen:s1', '/admin/menus/s/permissions'],
  ['/admin/permissions/Menu:a', '/admin/menus/a/permissions'],
  ['/admin/permissions/Screen:*', '/admin/menus/all'],
  ['/admin/access', '/admin/menus/all'],
])('まとめる前の URL は、今の場所へ移る：%s', async (before, after) => {
  openApp(before, withScreens);
  await waitFor(() => expect(window.location.pathname).toBe(after));
});

const leave = async () => {
  await userEvent.type(await screen.findByLabelText('名前'), '2');
  await userEvent.click(screen.getByRole('link', { name: '生産' }));
  return within(await screen.findByRole('dialog', { name: '保存していない変更があります' }));
};

it('移動の前に、保存してから移れる', async () => {
  const app = open('a', { [`PUT ${PATH}/a`]: (body: object) => ({ id: 'a', ...body, version: 2 }) });
  await userEvent.click((await leave()).getByRole('button', { name: '保存して移動' }));

  await waitFor(() => expect(window.location.pathname).toBe('/admin/menus/b'));
  expect(app.of(`PUT ${PATH}/a`)).toHaveLength(1);
  expect(app.of(`PUT ${PATH}/a`)[0]!.body).toMatchObject({ value: { name: '販売2' } });
});

it('保存できなければ移らず、誤りを示す', async () => {
  open('a', { [`PUT ${PATH}/a`]: () => problem(400, 'validation_failed', undefined, [{ field: 'name', message: '名前が長すぎます。' }]) });
  await userEvent.click((await leave()).getByRole('button', { name: '保存して移動' }));

  expect(await screen.findByText('名前が長すぎます。')).toBeVisible();
  expect(window.location.pathname).toBe('/admin/menus/a');
  expect(screen.getByLabelText('名前')).toHaveValue('販売2');
});

it('変更を破棄して移ることも、とどまることもできる', async () => {
  const app = open('a');
  await userEvent.click((await leave()).getByRole('button', { name: '編集を続ける' }));
  expect(window.location.pathname).toBe('/admin/menus/a');

  await userEvent.click(screen.getByRole('link', { name: '生産' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '変更を破棄して移動' }));
  await waitFor(() => expect(window.location.pathname).toBe('/admin/menus/b'));
  expect(app.of(`PUT ${PATH}/a`)).toHaveLength(0);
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

it('すでにある検索画面を開くボタンも作れる', async () => {
  const app = open('new?kind=link&parent=b', { ...withScreens, [`POST ${PATH}`]: ({ value }: { value: object }) => ({ id: 'n', version: 1, value }) });
  await userEvent.selectOptions(await screen.findByLabelText('検索画面'), '受注一覧');
  expect(screen.getByLabelText('名前')).toHaveValue('受注一覧');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`POST ${PATH}`)).toHaveLength(1));
  expect(app.of(`POST ${PATH}`)[0]!.body).toMatchObject({ value: { parentId: 'b', name: '受注一覧', linkType: 'screen', target: 's1' } });
});

it('検索画面の一覧を読めないときは、削除できるツリーを出さずに失敗を知らせる', async () => {
  open('a', { ...withScreens, 'GET /api/admin/screens': () => problem(500, 'error') });

  expect(await screen.findByRole('button', { name: /再試行|もう一度|再読み込み/ })).toBeVisible();
  expect(screen.queryByRole('button', { name: '削除' })).toBeNull();
});

it('項目が多いときは名前で絞り込め、見つけた項目の上のフォルダーも見せる', async () => {
  const more = Array.from({ length: 8 }, (_, i) => menu(`m${i}`, `業務${i}`, null, i + 10));
  open('b', { [`GET ${PATH}`]: () => [...menus, ...more] });
  await userEvent.type(await screen.findByLabelText('メニューの一覧を絞り込む'), '受注');

  const list = within(screen.getByRole('list', { name: 'メニューの一覧' }));
  expect(list.getAllByRole('link').map((x) => x.querySelector('span')!.textContent)).toEqual(['全体', '販売', '受注']);
  expect(list.getByRole('link', { name: /受注/ }).closest('li')).toHaveAttribute('draggable', 'false');
});
