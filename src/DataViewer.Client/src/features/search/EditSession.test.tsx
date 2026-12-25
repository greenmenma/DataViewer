import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../test/fakeApi';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 900 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});
afterEach(() => {
  closeApp();
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const column = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...rest,
});
const EDIT = {
  canEdit: true, canInsert: true, canDelete: true, editableColumns: ['PRICE', 'NAME'], insertColumns: ['ID', 'PRICE', 'NAME'],
  validation: { NAME: { required: false, maxLength: 5, min: null, max: null } }, mode: 'table',
};
const SCREEN = {
  id: 's1', name: '受注の検索', paging: { mode: 'infinite', pageSize: 100 }, showTotals: true, hasKey: true, searchOnOpen: true, rights: ['view', 'edit'],
  initialSort: [],
  columns: [column('ID', '番号'), column('PRICE', '金額', { type: 'number', aggregate: 'sum' }), column('NAME', '名前')],
  edit: EDIT,
};
const API = 'POST /api/screens/s1';

// eslint-disable-next-line @typescript-eslint/no-explicit-any
const rowsOf = (total: number, price = '1000') => ({ offset, limit, columns }: any) => {
  const count = Math.max(0, Math.min(limit, total - offset));
  const ids = Array.from({ length: count }, (_, i) => offset + i);
  return {
    rows: ids.map((i) => columns.map((x: string) => (x === 'ID' ? `N${i}` : x === 'PRICE' ? price : `名前${i}`))),
    rowKeys: ids.map((i) => `key-${i}`),
    rowIds: ids.map((i) => `id-${i}`),
    offset, nextAfter: null, hasMore: offset + count < total,
  };
};

function open(routes: object = {}, screenValue: object = SCREEN) {
  return openApp('/orders', {
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '受注の検索', crumbs: [{ name: '受注の検索', path: '/orders' }] }),
    'GET /api/routes/resolve?path=/home': () => ({ type: 'page', id: 'home', name: 'ホーム', crumbs: [] }),
    'GET /api/screens/s1': () => screenValue,
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    'PUT /api/screens/s1/layouts/current': () => undefined,
    [`${API}/rows`]: rowsOf(50),
    [`${API}/count`]: () => ({ count: 50 }),
    [`${API}/totals`]: () => ({ totals: { PRICE: '50000' } }),
    ...routes,
  });
}

const rowAt = (i: number) => screen.getAllByRole('row').find((x) => x.getAttribute('aria-rowindex') === String(i + 2))!;
const cellAt = (i: number, column: number) => within(rowAt(i)).getAllByRole('gridcell')[column]!;
const start = async () => {
  await screen.findByText('N0');
  await userEvent.click(screen.getByRole('button', { name: '編集開始' }));
};
const editCell = async (i: number, column: number, text: string) => {
  await userEvent.dblClick(cellAt(i, column));
  await userEvent.keyboard(`{Control>}a{/Control}${text}{Enter}`);
};
const saveButton = () => screen.getByRole('button', { name: '保存' });
const savedRow = (clientId: string, values: object | null) => ({ clientId, outcome: 'saved', message: null, conflicts: [], values });

it('編集の権限がなければ編集開始を出さない', async () => {
  open({}, { ...SCREEN, edit: null });
  await screen.findByText('N0');
  expect(screen.queryByRole('button', { name: '編集開始' })).toBeNull();
});

it('保存すると変更だけを送り、成功したら控えを消して値を差し替える', async () => {
  const app = open({
    [`${API}/changes`]: () => ({ rows: [savedRow('id-1', { ID: 'N1', PRICE: '2000', NAME: '名前1' })], reload: false }),
  });
  await start();
  expect(screen.getByText('編集中')).toBeVisible();
  expect(screen.getByText('合計に、保存していない変更は含まれません')).toBeVisible();
  await editCell(1, 1, '2000');
  expect(cellAt(1, 1)).toHaveClass('grid-changed');

  await userEvent.click(saveButton());

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(app.of(`${API}/changes`)[0]!.body).toEqual({
    inserts: [],
    updates: [{ clientId: 'id-1', rowKey: 'key-1', values: { PRICE: '2000' }, original: { PRICE: '1000' } }],
    deletes: [],
  });
  await waitFor(() => expect(cellAt(1, 1)).not.toHaveClass('grid-changed'));
  expect(cellAt(1, 1)).toHaveTextContent('2000');
  expect(await screen.findByText('保存しました（1 行）')).toBeVisible();
  // 合計を計算し直す
  await waitFor(() => expect(app.of(`${API}/totals`)).toHaveLength(2));
});

it('入力エラーと失敗では控えを残し、問題のある行とセルに印を付ける', async () => {
  const app = open({
    [`${API}/changes`]: () =>
      Response.json(
        { code: 'validation_failed', detail: '入力の内容を確かめてください。', errors: [{ clientId: 'id-2', column: 'NAME', message: '5 文字以内で入力してください。' }] },
        { status: 422 },
      ),
  });
  await start();
  await editCell(2, 2, 'とても長い名前');
  // 画面でも確定の時に印を付ける
  expect(cellAt(2, 2)).toHaveAttribute('title', '5 文字以内で入力してください。');
  await editCell(3, 1, '9');
  await userEvent.click(saveButton());

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(await screen.findByRole('alert')).toHaveTextContent('入力の内容を確かめてください。 番号 N2・名前：5 文字以内で入力してください。');
  expect(cellAt(2, 2)).toHaveClass('grid-invalid');
  expect(cellAt(3, 1)).toHaveClass('grid-changed');
  // 最初の問題の行へ移る
  expect(cellAt(2, 2)).toHaveAttribute('aria-selected', 'true');
});

it('保存の失敗では理由を出し、控えを残す', async () => {
  open({
    [`${API}/changes`]: () =>
      Response.json(
        {
          code: 'conflict', detail: '保存できなかった行があるため、すべて取り消しました。',
          rows: [{ clientId: 'id-1', outcome: 'failed', message: '保存できませんでした。 管理者に問い合わせ番号 abc を伝えてください。', conflicts: [], values: null }],
        },
        { status: 409 },
      ),
  });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());

  expect(await screen.findByRole('alert')).toHaveTextContent(
    '保存できなかった行があるため、すべて取り消しました。 番号 N1：保存できませんでした。 管理者に問い合わせ番号 abc を伝えてください。',
  );
  expect(rowAt(1)).toHaveClass('grid-row-invalid');
  expect(cellAt(1, 0)).toHaveAttribute('title', '保存できませんでした。 管理者に問い合わせ番号 abc を伝えてください。');
  expect(cellAt(1, 1)).toHaveClass('grid-changed');
});

it('行を追加して保存すると同じ条件で検索し直す', async () => {
  let saved = false;
  const app = open({
    [`${API}/changes`]: () => {
      saved = true;
      return { rows: [savedRow('new:1', { ID: 'N99', PRICE: '7', NAME: null })], reload: true };
    },
    [`${API}/rows`]: (body: object) => rowsOf(saved ? 51 : 50)(body),
    [`${API}/count`]: () => ({ count: saved ? 51 : 50 }),
  });
  await start();
  await userEvent.click(screen.getByRole('button', { name: '行を追加' }));
  // 追加した行の最初の入力できる列を選ぶ
  expect(cellAt(0, 0)).toHaveAttribute('aria-selected', 'true');
  await userEvent.keyboard('N99{Tab}7{Enter}');
  await userEvent.click(saveButton());

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(app.of(`${API}/changes`)[0]!.body).toEqual({
    inserts: [{ clientId: 'new:1', values: { ID: 'N99', PRICE: '7' }, original: {} }], updates: [], deletes: [],
  });
  expect(await screen.findByText('51 件')).toBeVisible();
  expect(screen.getByText('編集中')).toBeVisible();
});

it('行を削除する印を付け、取り消せる', async () => {
  const app = open({ [`${API}/changes`]: () => ({ rows: [savedRow('id-1', null)], reload: false }) });
  await start();
  await userEvent.click(cellAt(1, 0));
  await userEvent.click(screen.getByRole('button', { name: '行を削除' }));
  expect(rowAt(1)).toHaveClass('grid-row-delete');
  await userEvent.click(screen.getByRole('button', { name: '削除を取り消す' }));
  expect(rowAt(1)).not.toHaveClass('grid-row-delete');
  await userEvent.click(screen.getByRole('button', { name: '行を削除' }));
  await userEvent.click(saveButton());
  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(app.of(`${API}/changes`)[0]!.body).toMatchObject({ deletes: [{ clientId: 'id-1', rowKey: 'key-1', values: {}, original: { PRICE: '1000', NAME: '名前1' } }] });
  // 件数が変わるので検索し直す
  await waitFor(() => expect(app.of(`${API}/count`)).toHaveLength(2));
});

it('未保存のまま再検索や画面の移動をするときは確かめる', async () => {
  const app = open();
  await start();
  await editCell(1, 1, '5');

  await userEvent.click(screen.getByRole('button', { name: '検索' }));
  const dialog = await screen.findByRole('dialog', { name: '保存していない変更があります' });
  await userEvent.click(within(dialog).getByRole('button', { name: '編集を続ける' }));
  expect(app.of(`${API}/count`)).toHaveLength(1);
  expect(cellAt(1, 1)).toHaveClass('grid-changed');

  await userEvent.click(screen.getByRole('button', { name: '検索' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '変更を破棄して検索' }));
  await waitFor(() => expect(app.of(`${API}/count`)).toHaveLength(2));
  expect(screen.getByText('編集中')).toBeVisible();
  await waitFor(() => expect(cellAt(1, 1)).not.toHaveClass('grid-changed'));
});

it('保存中は保存をもう一度押せない', async () => {
  let finish = () => {};
  const app = open({
    [`${API}/changes`]: () =>
      new Promise((resolve) => {
        finish = () => resolve({ rows: [savedRow('id-1', { ID: 'N1', PRICE: '5', NAME: '名前1' })], reload: false });
      }),
  });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());
  expect(screen.getByRole('button', { name: '保存しています…' })).toBeDisabled();
  expect(screen.getByRole('button', { name: '編集終了' })).toBeDisabled();
  await act(async () => finish());
  expect(app.of(`${API}/changes`)).toHaveLength(1);
  await waitFor(() => expect(saveButton()).toBeDisabled());
});

it('編集終了で参照のみに戻り、もう一度開始できる', async () => {
  open();
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(screen.getByRole('button', { name: '編集終了' }));
  const dialog = await screen.findByRole('dialog', { name: '保存していない変更があります' });
  await userEvent.click(within(dialog).getByRole('button', { name: '変更を破棄して終了' }));

  expect(screen.queryByText('編集中')).toBeNull();
  expect(cellAt(1, 1)).not.toHaveClass('grid-changed');
  await userEvent.dblClick(cellAt(1, 1));
  expect(screen.queryByRole('textbox', { name: '金額' })).toBeNull();

  await userEvent.click(screen.getByRole('button', { name: '編集開始' }));
  expect(screen.getByText('編集中')).toBeVisible();
});

it('認証が切れても未保存の変更を残す', async () => {
  open({ [`${API}/changes`]: () => problem(401, 'unauthenticated') });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());

  expect(await screen.findByRole('dialog', { name: 'ログインの有効期限が切れました' })).toBeVisible();
  expect(screen.getByText(/入力した内容は残っています/)).toBeVisible();
  await userEvent.click(screen.getByRole('button', { name: '閉じる' }));
  expect(cellAt(1, 1)).toHaveClass('grid-changed');
  expect(saveButton()).toBeEnabled();
});

it('未保存のまま別の画面へ移るときは確かめる', async () => {
  open();
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(screen.getByRole('link', { name: 'ホーム' }));
  const dialog = await screen.findByRole('dialog', { name: '保存していない変更があります' });
  expect(within(dialog).getByRole('button', { name: '変更を破棄して移動' })).toBeVisible();
  await userEvent.click(within(dialog).getByRole('button', { name: '編集を続ける' }));
  expect(cellAt(1, 1)).toHaveClass('grid-changed');
});

it('読み直して行の印が変わっても、控えと行の結び付きを保つ', async () => {
  let call = 0;
  const app = open({
    // 行の印は、本物と同じく読むたびに違う文字になる
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: (body: any) => {
      call += 1;
      const block = rowsOf(50)(body);
      return { ...block, rowKeys: block.rowKeys.map((x) => `${x}@${call}`) };
    },
    [`${API}/changes`]: () => ({ rows: [savedRow('id-1', null)], reload: false }),
  });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(screen.getByRole('columnheader', { name: /^番号/ }));
  await waitFor(() => expect(call).toBeGreaterThan(1));

  await waitFor(() => expect(cellAt(1, 1)).toHaveClass('grid-changed'));
  expect(cellAt(1, 1)).toHaveTextContent('5');
  await editCell(1, 2, '新');
  await userEvent.click(saveButton());

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(app.of(`${API}/changes`)[0]!.body).toEqual({
    inserts: [],
    updates: [{ clientId: 'id-1', rowKey: 'key-1@1', values: { PRICE: '5', NAME: '新' }, original: { PRICE: '1000', NAME: '名前1' } }],
    deletes: [],
  });
});

it('保存中はセルを編集できない', async () => {
  let finish = () => {};
  open({
    [`${API}/changes`]: () =>
      new Promise((resolve) => {
        finish = () => resolve({ rows: [savedRow('id-1', { ID: 'N1', PRICE: '5', NAME: '名前1' })], reload: false });
      }),
  });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());

  // 選んでいないセルを選んでから打つ
  await userEvent.click(cellAt(3, 1));
  await userEvent.keyboard('9{Enter}');
  expect(cellAt(3, 1)).not.toHaveClass('grid-changed');
  expect(cellAt(3, 1)).toHaveTextContent('1000');
  expect(screen.getAllByRole('status').some((x) => x.textContent === '保存しています。')).toBe(true);
  await act(async () => finish());
});

it('削除した行が競合したら、削除をやめるか、そのまま削除するかを選ぶ', async () => {
  let attempt = 0;
  const app = open({
    [`${API}/changes`]: () => {
      attempt += 1;
      if (attempt > 1) return { rows: [savedRow('id-1', null)], reload: false };
      return Response.json(
        {
          code: 'conflict', detail: '保存できなかった行があるため、すべて取り消しました。',
          rows: [{ clientId: 'id-1', outcome: 'conflict', message: 'ほかの人が変更しました。', conflicts: [{ name: 'NAME', original: '名前1', current: '相手', yours: null }], values: null }],
        },
        { status: 409 },
      );
    },
  });
  await start();
  await userEvent.click(cellAt(1, 0));
  await userEvent.click(screen.getByRole('button', { name: '行を削除' }));
  await userEvent.click(saveButton());

  const dialog = await screen.findByRole('dialog', { name: 'ほかの人が先に変更していました' });
  const row = within(dialog).getByRole('group', { name: '番号 N1' });
  expect(within(row).getByRole('cell', { name: '（削除する）' })).toBeVisible();
  await userEvent.click(within(row).getByRole('radio', { name: 'そのまま削除する' }));
  await userEvent.click(within(dialog).getByRole('button', { name: 'この内容で保存' }));

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(2));
  expect(app.of(`${API}/changes`)[1]!.body).toMatchObject({ deletes: [{ clientId: 'id-1', original: { PRICE: '1000', NAME: '相手' } }] });
});

it('追加だけを許された人には、既存の行を編集できない理由を伝える', async () => {
  // 行の印は返らない
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const rows = (body: any) => ({ ...rowsOf(50)(body), rowKeys: undefined, rowIds: undefined });
  open({ [`${API}/rows`]: rows }, { ...SCREEN, edit: { ...EDIT, canEdit: false, canDelete: false } });
  await start();
  await userEvent.click(cellAt(3, 1));
  await userEvent.keyboard('9');
  expect(screen.getAllByRole('status').some((x) => x.textContent === 'この行は編集できません。')).toBe(true);
});

const UNKNOWN = () =>
  Response.json(
    { code: 'commit_unknown', detail: '保存できたかどうか分かりません。一覧を読み込み直して確かめてください。（問い合わせ番号 abc）' },
    { status: 500 },
  );

it('保存できたか分からないときは、そのまま送り直さず、読み込み直して確かめられる', async () => {
  let saved = false;
  const app = open({
    [`${API}/changes`]: () => {
      saved = true;
      return UNKNOWN();
    },
    [`${API}/rows`]: (body: object) => rowsOf(saved ? 51 : 50)(body),
    [`${API}/count`]: () => ({ count: saved ? 51 : 50 }),
  });
  await start();
  await userEvent.click(screen.getByRole('button', { name: '行を追加' }));
  await userEvent.keyboard('N99{Tab}7{Enter}');
  await userEvent.click(saveButton());

  const dialog = await screen.findByRole('dialog', { name: '保存できたかどうか分かりません' });
  await userEvent.click(within(dialog).getByRole('button', { name: '読み込み直して確かめる' }));

  // 控えを捨てて同じ条件で読み直す（確定していれば、追加した行が一覧に出る）
  expect(await screen.findByText('51 件')).toBeVisible();
  expect(screen.getByText("変更はありません")).toBeVisible();
  expect(app.of(`${API}/changes`)).toHaveLength(1);
});

it('保存できたか分からないまま変更を残したら、次の保存の前に二重になるおそれを確かめる', async () => {
  const app = open({ [`${API}/changes`]: UNKNOWN });
  await start();
  await userEvent.click(screen.getByRole('button', { name: '行を追加' }));
  await userEvent.keyboard('N99{Tab}7{Enter}');
  await userEvent.click(saveButton());
  await userEvent.click(within(await screen.findByRole('dialog', { name: '保存できたかどうか分かりません' })).getByRole('button', { name: '変更を残す' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('保存できたかどうか分かりません');

  await userEvent.click(saveButton());
  const dialog = await screen.findByRole('dialog', { name: '前の保存が確定しているかもしれません' });
  await userEvent.click(within(dialog).getByRole('button', { name: 'やめる' }));

  expect(app.of(`${API}/changes`)).toHaveLength(1);
});

it('通信が途中で切れたときも、保存できたか分からないとして扱う', async () => {
  open({
    [`${API}/changes`]: () => {
      throw new TypeError('Failed to fetch');
    },
  });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());

  expect(await screen.findByRole('dialog', { name: '保存できたかどうか分かりません' })).toBeVisible();
});

it('保存して同じ条件で読み直しても、選んでいたセルを保つ', async () => {
  const app = open({ [`${API}/changes`]: () => ({ rows: [savedRow('id-3', { PRICE: '5' })], reload: true }) });
  await start();
  await editCell(3, 1, '5');
  // 入力を確定すると、1 つ下のセルに移る
  expect(cellAt(4, 1)).toHaveAttribute('aria-selected', 'true');
  await userEvent.click(saveButton());
  await screen.findByText('保存しました（1 行）');
  await waitFor(() => expect(app.of(`${API}/rows`).length).toBeGreaterThan(1));

  // 数千行目で作業していても、場所を見失わない
  expect(await screen.findByText('N4')).toBeVisible();
  expect(cellAt(4, 1)).toHaveAttribute('aria-selected', 'true');
});

it('まだ読み込んでいない行へ移っても、読み込んだら行を削除できる', async () => {
  open({ [`${API}/rows`]: rowsOf(5000), [`${API}/count`]: () => ({ count: 5000 }) });
  await start();
  await userEvent.click(cellAt(0, 1));
  await userEvent.keyboard('{Control>}{End}{/Control}');

  await screen.findByText('N4999');
  await waitFor(() => expect(screen.getByRole('button', { name: '行を削除' })).toBeEnabled());
});

it.each([
  ['途中の機器の時間切れ', () => new Response('<html>Gateway Timeout</html>', { status: 504 })],
  ['途中で切れた応答', () => new Response('{"rows":[', { status: 200, headers: { 'Content-Type': 'application/json' } })],
])('%sのときも、保存できたか分からないとして扱う', async (_, respond) => {
  open({ [`${API}/changes`]: respond });
  await start();
  await editCell(1, 1, '5');
  await userEvent.click(saveButton());

  expect(await screen.findByRole('dialog', { name: '保存できたかどうか分かりません' })).toBeVisible();
});

it('二重になるおそれを承知して保存し、ログインし直して送り直すときは、もう一度は確かめない', async () => {
  let count = 0;
  const app = open({
    [`${API}/changes`]: () => {
      count++;
      if (count === 1) return UNKNOWN();
      if (count === 2) return problem(401, 'unauthorized', 'ログインしてください');
      return { rows: [savedRow('new:1', null)], reload: true };
    },
  });
  await start();
  await userEvent.click(screen.getByRole('button', { name: '行を追加' }));
  await userEvent.keyboard('N99{Tab}7{Enter}');
  await userEvent.click(saveButton());
  await userEvent.click(within(await screen.findByRole('dialog', { name: '保存できたかどうか分かりません' })).getByRole('button', { name: '変更を残す' }));
  await userEvent.click(saveButton());
  await userEvent.click(within(await screen.findByRole('dialog', { name: '前の保存が確定しているかもしれません' })).getByRole('button', { name: 'それでも保存する' }));
  await userEvent.click(within(await screen.findByRole('dialog', { name: 'ログインの有効期限が切れました' })).getByRole('button', { name: 'もう一度保存' }));

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(3));
  expect(screen.queryByRole('dialog', { name: '前の保存が確定しているかもしれません' })).toBeNull();
});

it('行を追加して保存したら、行の位置がずれるため選択を外す', async () => {
  let saved = false;
  const app = open({
    [`${API}/changes`]: () => {
      saved = true;
      return { rows: [savedRow('new:1', null)], reload: true };
    },
    [`${API}/rows`]: (body: object) => rowsOf(saved ? 51 : 50)(body),
    [`${API}/count`]: () => ({ count: saved ? 51 : 50 }),
  });
  await start();
  await userEvent.click(screen.getByRole('button', { name: '行を追加' }));
  await userEvent.keyboard('N99{Tab}7{Enter}');
  await userEvent.click(cellAt(3, 1));
  await userEvent.click(saveButton());
  await screen.findByText('51 件');
  await waitFor(() => expect(app.of(`${API}/rows`).length).toBeGreaterThan(1));

  // 追加した行が先頭から消えて詰まるため、同じ位置は別の行になる
  expect(screen.getAllByRole('gridcell').filter((x) => x.getAttribute('aria-selected') === 'true')).toHaveLength(0);
});

it('置き換えて見せている列を変えて保存すると、読み直して新しい値の文字を出す', async () => {
  let saved = false;
  const app = open({
    [`${API}/changes`]: () => {
      saved = true;
      return { rows: [savedRow('id-1', { ID: 'N1', PRICE: '1000', NAME: 'B' })], reload: false };
    },
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: (body: any) => {
      const block = rowsOf(3)(body);
      const name = body.columns.indexOf('NAME');
      const rows = block.rows.map((row, i) => row.map((x: string, c: number) => (c === name ? (saved && i === 1 ? 'B' : 'A') : x)));
      return { ...block, rows, labels: { NAME: saved ? { A: '東京商店', B: '大阪商店' } : { A: '東京商店' } } };
    },
  });
  await start();
  expect(cellAt(1, 2)).toHaveTextContent('東京商店');
  await editCell(1, 2, 'B');
  await userEvent.click(saveButton());

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  await waitFor(() => expect(cellAt(1, 2)).toHaveTextContent('大阪商店'));
});

it('選択肢と置き換えの両方がある列では、行にまだない値を選んでも選択肢の表示名を出す', async () => {
  const columns = SCREEN.columns.map((x) =>
    x.name === 'NAME' ? { ...x, options: [{ value: 'A', label: '東京' }, { value: 'B', label: '大阪' }] } : x);
  open({
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: (body: any) => {
      const block = rowsOf(3)(body);
      const name = body.columns.indexOf('NAME');
      return { ...block, rows: block.rows.map((row) => row.map((x: string, c: number) => (c === name ? 'A' : x))), labels: { NAME: { A: '東京商店' } } };
    },
  }, { ...SCREEN, columns });
  await start();
  expect(cellAt(1, 2)).toHaveTextContent('東京商店');
  await userEvent.dblClick(cellAt(1, 2));
  await userEvent.selectOptions(within(cellAt(1, 2)).getByRole('combobox'), 'B');
  await userEvent.keyboard('{Enter}');

  await waitFor(() => expect(cellAt(1, 2)).toHaveTextContent('大阪'));
});

it('入力中のセルも、Ctrl+S で確定してから保存する', async () => {
  const app = open({
    [`${API}/changes`]: () => ({ rows: [savedRow('id-1', { ID: 'N1', PRICE: '2000', NAME: '名前1' })], reload: false }),
  });
  await start();
  await userEvent.dblClick(cellAt(1, 1));
  await userEvent.keyboard('{Control>}a{/Control}2000{Control>}s{/Control}');

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(1));
  expect(app.of(`${API}/changes`)[0]!.body).toMatchObject({ updates: [{ clientId: 'id-1', values: { PRICE: '2000' } }] });
  // 続けてキーボードで操作できる
  expect(document.activeElement?.closest('[role="grid"]')).not.toBeNull();
});
