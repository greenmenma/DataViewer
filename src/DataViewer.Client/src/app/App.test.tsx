import { onlineManager } from '@tanstack/react-query';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App } from './App';
import { session } from '../test/fakeApi';
import type { Session } from './SessionProvider';

const fetchMock = vi.fn<typeof fetch>();

/** 指定した場所と URL で画面を開く。 */
function open(url: string, base = '/') {
  const element = document.createElement('base');
  element.href = `http://localhost:3000${base}`;
  document.head.append(element);
  window.history.replaceState(null, '', url);
  return render(<App />);
}

function respondWith(overrides: Partial<Session> = {}) {
  fetchMock.mockImplementation((url) => {
    const { pathname } = new URL(String(url));
    if (pathname.endsWith('/api/session')) {
      return Promise.resolve(Response.json({ ...session, ...overrides }));
    }
    return Promise.resolve(
      pathname.endsWith('/api/menus/root')
        ? Response.json({ items: [] })
        : Response.json({ code: 'page_not_found' }, { status: 404 }),
    );
  });
}

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal('fetch', fetchMock);
  document.title = '読み込み中';
});

afterEach(() => {
  cleanup();
  document.querySelector('base')?.remove();
  vi.unstubAllGlobals();
});

it('タイトルとヘッダを決まった形で表示する', async () => {
  respondWith();
  open('/');

  expect(await screen.findByRole('heading', { level: 1, name: 'データビュアー - メニュー' })).toBeVisible();
  expect(document.title).toBe('メニュー|データビュアー');
});

it('機密の表示を設定で切り替える', async () => {
  respondWith({ confidentialText: '社外秘' });
  const view = open('/');
  expect(await screen.findByText('社外秘')).toBeVisible();
  view.unmount();

  respondWith({ confidentialText: '社外秘', showConfidential: false });
  render(<App />);
  await screen.findByRole('heading', { level: 1 });
  expect(screen.queryByText('社外秘')).toBeNull();
});

it('フッタにユーザ情報を表示し、空の所属名は「未設定」とする', async () => {
  respondWith({ department: '' });
  open('/');

  const footer = within(await screen.findByRole('contentinfo'));
  for (const [label, value] of [
    ['ユーザー ID', 'U1001'],
    ['表示名', '青木 花子'],
    ['所属名', '未設定'],
  ] as const) {
    expect(footer.getByText(label).nextElementSibling).toHaveTextContent(value);
  }
});

it('長い表示名は全文を確かめられる', async () => {
  const displayName = '長い名前'.repeat(40);
  respondWith({ displayName });
  open('/');

  expect(await screen.findByText(displayName)).toHaveAttribute('title', displayName);
});

it('利用できない画面に本人のユーザー ID を出す', async () => {
  fetchMock.mockResolvedValue(Response.json({ code: 'system_access_denied', userId: 'U9999' }, { status: 403 }));
  open('/');

  expect(await screen.findByText('あなたのユーザー ID：U9999')).toBeVisible();
});

it('ログインの情報からユーザー ID を取り出せないときは、その理由と問い合わせ番号を出す', async () => {
  fetchMock.mockResolvedValue(
    Response.json({ code: 'user_id_missing', traceId: 'ab12cd34', detail: 'ログインの情報からユーザー ID を取り出せません。' }, { status: 403 }),
  );
  open('/');

  expect(await screen.findByRole('heading', { name: 'ユーザー ID を確かめられません' })).toBeVisible();
  expect(screen.getByText('ab12cd34')).toBeVisible();
  expect(screen.queryByText(/許可を依頼してください/)).toBeNull();
});

it('403 のときは利用できない画面だけを表示する', async () => {
  fetchMock.mockResolvedValue(Response.json({ code: 'system_access_denied' }, { status: 403 }));
  open('/sales/orders');

  expect(await screen.findByRole('heading', { name: 'このシステムを利用できません' })).toBeVisible();
  expect(document.title).toBe('利用できません');
  expect(document.body).not.toHaveTextContent('データビュアー');
  expect(screen.queryByRole('link')).toBeNull();
  expect(screen.queryByRole('contentinfo')).toBeNull();
});

it('つながらないときは再試行できる', async () => {
  fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
  open('/');
  const retry = await screen.findByRole('button', { name: 'もう一度読み込む' });
  expect(screen.getByRole('heading', { name: 'サーバーに接続できません' })).toBeVisible();

  respondWith();
  await userEvent.click(retry);

  expect(await screen.findByRole('heading', { name: 'データビュアー - メニュー' })).toBeVisible();
});

it('ブラウザーがオフラインと判断していても、つながらないと表示する', async () => {
  onlineManager.setOnline(false);
  try {
    fetchMock.mockRejectedValue(new TypeError('Failed to fetch'));
    open('/');
    expect(await screen.findByRole('heading', { name: 'サーバーに接続できません' })).toBeVisible();
  } finally {
    onlineManager.setOnline(true);
  }
});

it('サーバーのエラーでは問い合わせ番号を表示する', async () => {
  fetchMock.mockResolvedValue(Response.json({ traceId: '00-abc-01' }, { status: 500 }));
  open('/');

  expect(await screen.findByRole('heading', { name: '画面を表示できません' })).toBeVisible();
  expect(screen.getByText('00-abc-01')).toBeVisible();
});

it('存在しない URL では見つからない画面を表示する', async () => {
  respondWith();
  open('/none/page');

  expect(await screen.findByRole('heading', { name: 'ページが見つかりません' })).toBeVisible();
  expect(document.title).toBe('ページが見つかりません|データビュアー');
});

it('サブフォルダーの下でもリンクが正しい', async () => {
  respondWith();
  open('/DataViewer/none', '/DataViewer/');

  const crumbs = within(await screen.findByRole('navigation', { name: '現在の場所' }));
  const home = crumbs.getByRole('link', { name: 'ホーム' });
  // 末尾の / はあってもなくても同じ画面が開く
  expect(home.getAttribute('href')).toMatch(/^\/DataViewer\/?$/);
  await userEvent.click(home);
  expect(await screen.findByRole('heading', { name: 'データビュアー - メニュー' })).toBeVisible();
  expect(window.location.pathname).toMatch(/^\/DataViewer\/?$/);
});

it('読み込みが長引いたときだけ、読み込み中と表示する', async () => {
  let finish = (_: Response) => {};
  fetchMock.mockReturnValue(new Promise((resolve) => (finish = resolve)));
  open('/');
  expect(screen.queryByText('読み込み中…')).toBeNull();

  expect(await screen.findByText('読み込み中…')).toBeVisible();

  finish(Response.json(session));
  await waitFor(() => expect(screen.queryByText('読み込み中…')).toBeNull());
});
