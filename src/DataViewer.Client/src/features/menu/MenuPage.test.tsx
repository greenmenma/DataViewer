import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem, session } from '../../test/fakeApi';

const RESOLVE = 'GET /api/routes/resolve';

const item = (id: string, name: string, target: string, linkType = 'page') => ({
  id,
  name,
  description: `${name}の説明`,
  backColor: '#2f7d5b',
  foreColor: '#ffffff',
  iconId: 'builtin:folder',
  linkType,
  target,
});

const root = { 'GET /api/menus/root': () => ({ items: [item('sales', '販売', '/sales'), item('p', 'ポータル', 'https://portal.example/', 'url')] }) };

const sales = {
  [RESOLVE]: (_: unknown, url: URL) =>
    url.searchParams.get('path') === '/sales'
      ? { type: 'menu', id: 'sales', name: '販売', crumbs: [{ name: '販売', path: '/sales' }] }
      : { type: 'menu', id: 'orders', name: '受注', crumbs: [{ name: '販売', path: '/sales' }, { name: '受注', path: '/sales/受注' }] },
  'GET /api/menus/sales': () => ({ items: [item('orders', '受注', '/sales/受注')] }),
  'GET /api/menus/orders': () => ({ items: [] }),
};

afterEach(closeApp);

it('URL に応じたメニューとパンくずを表示する', async () => {
  const app = openApp('/', { ...root, ...sales });
  await userEvent.click(await screen.findByRole('link', { name: /^販売/ }));

  expect(await screen.findByRole('heading', { level: 1, name: 'データビュアー - 販売' })).toBeVisible();
  await userEvent.click(await screen.findByRole('link', { name: /^受注/ }));

  expect(await screen.findByRole('heading', { level: 1, name: 'データビュアー - 受注' })).toBeVisible();
  expect(document.title).toBe('受注|データビュアー');
  expect(app.of(RESOLVE).at(-1)!.url.searchParams.get('path')).toBe('/sales/受注');
  const crumbs = within(screen.getByRole('navigation', { name: '現在の場所' }));
  expect(crumbs.getAllByRole('link').map((x) => x.textContent)).toEqual(['ホーム', '販売']);
  expect(crumbs.getByText('受注')).toHaveAttribute('aria-current', 'page');
});

it('見られない URL では権限がない画面を表示する', async () => {
  openApp('/secret', { [RESOLVE]: () => problem(403, 'permission_denied') });

  expect(await screen.findByRole('heading', { name: 'この画面を表示する権限がありません' })).toBeVisible();
  expect(document.title).toBe('権限がありません|データビュアー');
});

it('外部リンクは別のタブで開く', async () => {
  openApp('/', root);
  const link = await screen.findByRole('link', { name: /ポータル.*別のタブで開きます/ });

  expect(link).toHaveAttribute('href', 'https://portal.example/');
  expect(link).toHaveAttribute('target', '_blank');
  expect(link).toHaveAttribute('rel', 'noopener noreferrer');
});

it('管理者にだけ設定のボタンを表示する', async () => {
  const view = openApp('/', root);
  expect(await screen.findByRole('link', { name: /^設定/ })).toHaveAttribute('href', '/admin/system');
  view.unmount();
  closeApp();

  openApp('/', { ...root, 'GET /api/session': () => ({ ...session, isAdministrator: false }) });
  await screen.findByRole('link', { name: /^販売/ });
  expect(screen.queryByRole('link', { name: /^設定/ })).toBeNull();
});

it('メニューがないときは、次にすることを案内する', async () => {
  openApp('/', { 'GET /api/menus/root': () => ({ items: [] }) });

  expect(await screen.findByRole('heading', { name: '表示できるメニューがありません' })).toBeVisible();
  expect(screen.getByRole('link', { name: 'メニューを登録する' })).toHaveAttribute('href', '/admin/menus/new');
  // 案内の枠の中に設定への入り口を置き、ボタンの列は出さない
  expect(screen.getByRole('link', { name: '設定を開く' })).toHaveAttribute('href', '/admin/system');
  expect(document.querySelector('ul.menus')).toBeNull();
});

it('登録した画像をアイコンに使う', async () => {
  openApp('/', { 'GET /api/menus/root': () => ({ items: [{ ...item('a', 'A', '/a'), iconId: 'asset:123' }] }) });
  const link = await screen.findByRole('link', { name: /^A/ });

  await waitFor(() => expect(link.querySelector('img')).toHaveAttribute('src', 'api/icons/123'));
});

it('見られなくなった画面は、以前の内容を残さない', async () => {
  const app = openApp('/sales', { ...root, ...sales });
  await userEvent.click(await screen.findByRole('link', { name: 'ホーム' }));
  app.routes[RESOLVE] = () => problem(403, 'permission_denied');
  await userEvent.click(await screen.findByRole('link', { name: /^販売/ }));

  expect(await screen.findByRole('heading', { name: 'この画面を表示する権限がありません' })).toBeVisible();
});
