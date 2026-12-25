import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../test/fakeApi';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 900 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});
afterEach(() => {
  vi.useRealTimers();
  closeApp();
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});

const column = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...rest,
});
const SCREEN = {
  id: 's1', name: '受注の検索', paging: { mode: 'infinite', pageSize: 100 }, showTotals: true, hasKey: true, searchOnOpen: true, rights: ['view'],
  initialSort: [{ column: 'ID', direction: 'desc' }],
  columns: [
    column('ID', '番号'),
    column('PRICE', '金額', { type: 'number', format: '#,##0', aggregate: 'sum' }),
    column('AREA', '地域', { options: 'remote' }),
    column('NOTE', '備考', { visible: false }),
  ],
};
const API = 'POST /api/screens/s1';
const CELL: Record<string, string> = { ID: 'N', PRICE: '1000', AREA: '1', NOTE: '備考' };

// eslint-disable-next-line @typescript-eslint/no-explicit-any
const rowsOf = (total: number) => ({ offset, limit, columns }: any) => {
  const count = Math.max(0, Math.min(limit, total - offset));
  return {
    rows: Array.from({ length: count }, (_, i) => columns.map((x: string) => (x === 'ID' ? `N${offset + i}` : CELL[x]))),
    offset, nextAfter: null, hasMore: offset + count < total,
  };
};

function open(routes: object = {}, total = 1234) {
  return openApp('/orders', {
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '受注の検索', crumbs: [{ name: '営業', path: '/sales' }, { name: '受注の検索', path: '/orders' }] }),
    'GET /api/screens/s1': () => SCREEN,
    'GET /api/screens/s1/options/AREA': () => [{ value: '1', label: '東京' }, { value: '2', label: '大阪' }],
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    'PUT /api/screens/s1/layouts/current': () => undefined,
    [`${API}/rows`]: rowsOf(total),
    [`${API}/count`]: () => ({ count: total }),
    [`${API}/totals`]: () => ({ totals: { PRICE: '9876' } }),
    ...routes,
  });
}

const search = () => userEvent.click(screen.getByRole('button', { name: '検索' }));
const eq = (columnName: string, value: string) => ({ kind: 'condition', column: columnName, operator: 'eq', values: [value] });
const and = (...items: object[]) => ({ kind: 'group', op: 'and', items });

it('開くと管理者が決めた並び順で検索し、選択肢の名前と合計を出す', async () => {
  const app = open();
  expect(await screen.findByText('N0')).toBeVisible();

  expect(app.of(`${API}/rows`)[0]!.body).toEqual({
    filter: and(), sort: SCREEN.initialSort, columns: ['ID', 'PRICE', 'AREA'], offset: 0, limit: 200, after: null,
  });
  expect(await screen.findByText('1,234 件')).toBeVisible();
  expect(await screen.findAllByText('東京')).not.toHaveLength(0);
  expect(screen.getAllByRole('row').at(-1)).toHaveTextContent('合計 9,876');
  expect(within(screen.getByRole('navigation', { name: '現在の場所' })).getByRole('link', { name: '営業' })).toBeVisible();
});

it('条件を入れ子にして検索すると、その条件を送る', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.selectOptions(screen.getByLabelText('比較'), 'と等しい');
  await userEvent.type(screen.getByLabelText('値'), 'A1');
  await userEvent.click(screen.getByRole('button', { name: 'まとまりを追加' }));
  await userEvent.selectOptions(screen.getAllByLabelText('項目')[1]!, '金額');
  await userEvent.type(screen.getAllByLabelText('値')[1]!, '１,０００');
  expect(app.of(`${API}/rows`)).toHaveLength(1);
  expect(screen.getByText('変更した条件は、まだ検索していません')).toBeVisible();

  await search();
  await waitFor(() => expect(app.of(`${API}/rows`)).toHaveLength(2));
  const filter = and(eq('ID', 'A1'), and(eq('PRICE', '1000')));
  expect(app.of(`${API}/rows`)[1]!.body).toMatchObject({ filter });
  expect(app.of(`${API}/count`)[1]!.body).toEqual({ filter });
  expect(screen.queryByText('変更した条件は、まだ検索していません')).toBeNull();
});

it('誤った値では検索せず、理由を示す', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.selectOptions(screen.getByLabelText('項目'), '金額');
  await userEvent.type(screen.getByLabelText('値'), 'abc');
  await search();

  expect(screen.getByRole('alert')).toHaveTextContent('「金額」には数値を入力してください。');
  expect(app.of(`${API}/rows`)).toHaveLength(1);
});

it('行を先に表示し、件数と合計は後から出す', async () => {
  let finish = (_: unknown) => {};
  const later = () => new Promise((resolve) => (finish = resolve));
  open({ [`${API}/count`]: later, [`${API}/totals`]: () => problem(504, 'query_timeout', '時間切れ') });

  expect(await screen.findByText('N0')).toBeVisible();
  expect(screen.getByText('件数を計算中')).toBeVisible();
  expect(await screen.findByText('合計を計算できませんでした')).toBeVisible();

  await act(async () => finish({ count: 5 }));
  expect(await screen.findByText('5 件')).toBeVisible();
});

it('続けて検索すると前の要求を取り消し、遅れて届いた結果を使わない', async () => {
  const waiting: ((value: unknown) => void)[] = [];
  const app = open({ [`${API}/rows`]: () => new Promise((resolve) => waiting.push(resolve)) });
  await screen.findByLabelText('値');
  await waitFor(() => expect(waiting).toHaveLength(1));
  await userEvent.type(screen.getByLabelText('値'), 'x');
  await search();
  await waitFor(() => expect(waiting).toHaveLength(2));

  expect(app.of(`${API}/rows`)[0]!.signal?.aborted).toBe(true);
  expect(app.of(`${API}/count`)[1]!.body).toEqual({ filter: and({ ...eq('ID', 'x'), operator: 'contains' }) });
  const block = (text: string) => ({ rows: [[text, '1', '1']], offset: 0, nextAfter: null, hasMore: false });
  await act(async () => waiting[1]!(block('新しい')));
  await act(async () => waiting[0]!(block('古い')));
  expect(screen.getByText('新しい')).toBeVisible();
  expect(screen.queryByText('古い')).toBeNull();
});

it('件数が30万を超えると絞り込みを案内する', async () => {
  open({}, 1_234_567);
  expect(await screen.findByText('1,234,567 件')).toBeVisible();
  expect(screen.getByText('先頭の 300,000 行まで表示します。条件を絞ってください。')).toBeVisible();
  expect(screen.getByRole('grid')).toHaveAttribute('aria-rowcount', '300002');
});

it('結果がなければ、次にすることを案内する', async () => {
  open({}, 0);
  expect(await screen.findByText('0 件')).toBeVisible();
  expect(screen.getByText('当てはまるデータがありません。条件を変えて検索してください。')).toBeVisible();
});

it('同じ名前で保存しようとすると上書きを確かめる', async () => {
  const FILTERS = '/api/screens/s1/filters';
  const app = open({
    [`GET ${FILTERS}`]: () => [{ id: 'f1', name: '今月', filter: and() }],
    [`POST ${FILTERS}`]: () => problem(409, 'name_exists', '「今月」はすでにあります。'),
    [`PUT ${FILTERS}/f1`]: () => undefined,
  });
  await screen.findByText('N0');
  await userEvent.type(screen.getByLabelText('値'), 'A');
  await userEvent.click(screen.getByRole('button', { name: '条件を保存' }));
  await userEvent.type(screen.getByLabelText('名前'), '今月');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await userEvent.click(await screen.findByRole('button', { name: '上書きする' }));
  await waitFor(() => expect(app.of(`PUT ${FILTERS}/f1`)).toHaveLength(1));
  expect(app.of(`PUT ${FILTERS}/f1`)[0]!.body).toMatchObject({ name: '今月', filter: and({ values: ['A'] } as object) });
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
});

it('保存と呼び出しのダイアログは、検索条件のフォームの外に出す', async () => {
  // フォームが入れ子だと、実際のブラウザーでは「保存」でページが読み込み直されて保存されない
  open({ 'GET /api/screens/s1/filters': () => [] });
  await screen.findByText('N0');
  await userEvent.type(screen.getByLabelText('値'), 'A');
  for (const name of ['条件を保存', '条件を呼び出す']) {
    await userEvent.click(screen.getByRole('button', { name }));
    const dialog = await screen.findByRole('dialog');
    expect(dialog.closest('form')).toBeNull();
    await userEvent.click(within(dialog).getByRole('button', { name: /^(キャンセル|閉じる)$/ }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  }
});

it('保存した条件を呼び出すと、その条件で検索する', async () => {
  const app = open({ 'GET /api/screens/s1/filters': () => [{ id: 'f1', name: '今月', filter: and(eq('ID', 'Z')) }] });
  await screen.findByText('N0');
  await userEvent.click(screen.getByRole('button', { name: '条件を呼び出す' }));
  await userEvent.click(await screen.findByRole('button', { name: '今月' }));

  await waitFor(() => expect(app.of(`${API}/rows`)).toHaveLength(2));
  expect(app.of(`${API}/rows`)[1]!.body).toMatchObject({ filter: and(eq('ID', 'Z')) });
  expect(screen.getByLabelText('値')).toHaveValue('Z');
});

async function importFile(text: string) {
  await userEvent.click(screen.getByRole('button', { name: '条件を呼び出す' }));
  await userEvent.upload(await screen.findByLabelText('ファイルから取り込む'), new File([text], 'a.json', { type: 'application/json' }));
}
const file = (filter: object) =>
  JSON.stringify({ app: 'DataViewer', kind: 'filter', schemaVersion: 1, screenName: '受注の検索', name: '今月', filter });

it('取り込んだ条件にない列があれば、除くかやめるかを選べる', async () => {
  const app = open();
  await screen.findByText('N0');
  await importFile(file(and(eq('ID', 'Z'), eq('GONE', '1'))));
  expect(await screen.findByText(/GONE/)).toBeVisible();
  await userEvent.click(screen.getByRole('button', { name: 'やめる' }));
  expect(screen.getByLabelText('値')).toHaveValue('');

  await userEvent.upload(screen.getByLabelText('ファイルから取り込む'), new File([file(and(eq('ID', 'Z'), eq('GONE', '1')))], 'a.json'));
  await userEvent.click(await screen.findByRole('button', { name: '除いて読み込む' }));
  await waitFor(() => expect(app.of(`${API}/rows`)).toHaveLength(2));
  expect(app.of(`${API}/rows`)[1]!.body).toMatchObject({ filter: and(eq('ID', 'Z')) });
});

it('別の種類のファイルや壊れたファイルでは理由を示し、今の条件を残す', async () => {
  open();
  await screen.findByText('N0');
  await userEvent.type(screen.getByLabelText('値'), 'A');
  await importFile('{');
  expect(await screen.findByText(/読み取れません/)).toBeVisible();
  expect(screen.getByLabelText('値')).toHaveValue('A');
});

it('時間切れのとき条件を残して案内する', async () => {
  const app = open();
  await screen.findByText('N0');
  app.routes[`${API}/rows`] = () => problem(504, 'query_timeout', '「基幹DB」の検索が 30 秒以内に終わりませんでした。条件を絞ってください。');
  await userEvent.type(screen.getByLabelText('値'), 'A');
  await search();

  expect(await screen.findByText(/30 秒以内に終わりませんでした。条件を絞ってください。/)).toBeVisible();
  expect(screen.getByLabelText('値')).toHaveValue('A');
});

it('管理者が列を変えたら読み直し、使える条件を残す', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.type(screen.getByLabelText('値'), 'A');
  await userEvent.click(screen.getByRole('button', { name: '条件を追加' }));
  await userEvent.selectOptions(screen.getAllByLabelText('項目')[1]!, '備考');
  await userEvent.type(screen.getAllByLabelText('値')[1]!, 'B');
  const answer = rowsOf(10);
  app.routes['GET /api/screens/s1'] = () => ({ ...SCREEN, columns: SCREEN.columns.slice(0, 2) });
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  app.routes[`${API}/rows`] = (body: any) => (body.columns.length > 2 ? problem(409, 'screen_changed', '変わりました') : answer(body));
  await search();

  expect(await screen.findByText('画面の内容が変わったため、読み込み直しました')).toBeVisible();
  await waitFor(() => expect(app.of(`${API}/rows`).at(-1)!.body).toMatchObject({
    columns: ['ID', 'PRICE'], filter: and({ column: 'ID', values: ['A'] } as object),
  }));
  expect(await screen.findByText('N0')).toBeVisible();
});

it('ページングの画面では前後のページへ移れる', async () => {
  const app = open({ 'GET /api/screens/s1': () => ({ ...SCREEN, paging: { mode: 'page', pageSize: 50 } }) }, 120);
  expect(await screen.findByText('N0')).toBeVisible();
  expect(app.of(`${API}/rows`)[0]!.body).toMatchObject({ offset: 0, limit: 50 });
  expect(screen.getByRole('button', { name: '前へ' })).toBeDisabled();

  await userEvent.click(screen.getByRole('button', { name: '次へ' }));
  expect(await screen.findByText('N50')).toBeVisible();
  const input = screen.getByLabelText('ページ');
  await userEvent.clear(input);
  await userEvent.type(input, '3{Enter}');
  expect(await screen.findByText('N100')).toBeVisible();
  expect(screen.getByRole('button', { name: '次へ' })).toBeDisabled();
  expect(screen.getByRole('grid')).toHaveAttribute('aria-rowcount', '22');
});

it('変換中のEnterでは検索しない', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.type(screen.getByLabelText('値'), 'あ');
  fireEvent.keyDown(screen.getByLabelText('値'), { key: 'Enter', isComposing: true, keyCode: 229 });
  expect(app.of(`${API}/rows`)).toHaveLength(1);
  await userEvent.type(screen.getByLabelText('値'), '{Enter}');
  await waitFor(() => expect(app.of(`${API}/rows`)).toHaveLength(2));
});

it('見られなくなった画面の内容は残さない', async () => {
  const app = open();
  await screen.findByText('N0');
  app.routes['GET /api/screens/s1'] = () => problem(403, 'permission_denied');
  app.routes[`${API}/rows`] = () => problem(403, 'permission_denied', '権限がありません。');
  await search();
  expect(await screen.findByRole('heading', { name: /権限/ })).toBeVisible();
  expect(screen.queryByText('N0')).toBeNull();
});

const LAYOUT = 'PUT /api/screens/s1/layouts/current';
const boxes = () => within(screen.getByRole('list', { name: '列の並び', hidden: true }));
const labels = () => boxes().getAllByRole('checkbox', { hidden: true }).map((x) => x.closest('label')!.textContent);
const heads = () => screen.getAllByRole('columnheader').map((x) => x.querySelector('.grid-head-label')!.textContent);

it('続けて変更しても、最後の変更から1秒後に1回だけ保存する', async () => {
  const app = open();
  await screen.findByText('N0');
  vi.useFakeTimers({ shouldAdvanceTime: true });
  const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
  await user.click(boxes().getByRole('button', { name: '「番号」を下へ', hidden: true }));
  await act(() => vi.advanceTimersByTimeAsync(700));
  await user.click(boxes().getByRole('checkbox', { name: '地域', hidden: true }));
  await act(() => vi.advanceTimersByTimeAsync(700));
  expect(app.of(LAYOUT)).toHaveLength(0);
  await act(() => vi.advanceTimersByTimeAsync(500));

  expect(app.of(LAYOUT)).toHaveLength(1);
  expect(app.of(LAYOUT)[0]!.body).toEqual({
    columns: [['PRICE', true], ['ID', true], ['AREA', false], ['NOTE', false]].map(([name, visible]) => ({ name, visible, width: 100 })),
    sort: SCREEN.initialSort,
  });
});

it('画面を離れるときは待たずに保存する', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.click(screen.getByRole('columnheader', { name: /^金額/ }));
  expect(app.of(LAYOUT)).toHaveLength(0);
  app.unmount();
  expect(app.of(LAYOUT)).toHaveLength(1);
  expect(app.of(LAYOUT)[0]!.body).toMatchObject({ sort: [{ column: 'PRICE', direction: 'asc' }] });
});

it('初期状態に戻しても、名前付きの設定は残る', async () => {
  const layout = { columns: ['AREA', 'ID', 'PRICE', 'NOTE'].map((name) => ({ name, visible: name !== 'NOTE', width: 150 })), sort: [] };
  const app = open({
    'GET /api/screens/s1/layouts': () => ({ current: layout, saved: [{ id: 'l1', name: '印刷用', layout }] }),
    'DELETE /api/screens/s1/layouts/current': () => undefined,
  });
  await screen.findByText('N0');
  expect(heads()[0]).toBe('地域');

  await userEvent.click(screen.getByRole('button', { name: '初期状態に戻す', hidden: true }));
  await waitFor(() => expect(heads()).toEqual(['番号', '金額', '地域']));
  await waitFor(() => expect(app.of('DELETE /api/screens/s1/layouts/current')).toHaveLength(1));
  await userEvent.click(screen.getByRole('button', { name: '表示設定を呼び出す', hidden: true }));
  await userEvent.click(await screen.findByRole('button', { name: '印刷用' }));
  await waitFor(() => expect(heads()[0]).toBe('地域'));
});

it('最後の1列は隠せない', async () => {
  open();
  await screen.findByText('N0');
  const box = (name: string) => boxes().getByRole('checkbox', { name, hidden: true });
  await userEvent.click(box('番号'));
  await userEvent.click(box('金額'));
  expect(box('地域')).toBeDisabled();
});

it('列を表示に変えてもスクロール位置が変わらない', async () => {
  const app = open();
  await screen.findByText('N0');
  await screen.findByText('1,234 件');
  const grid = screen.getByRole('grid');
  grid.scrollTop = 9000;
  fireEvent.scroll(grid);
  expect(await screen.findByText('N300')).toBeVisible();

  await userEvent.click(boxes().getByRole('checkbox', { name: '備考', hidden: true }));
  await waitFor(() => expect(app.of(`${API}/rows`).at(-1)!.body).toMatchObject({ columns: ['ID', 'PRICE', 'AREA', 'NOTE'], offset: 200 }));
  expect(grid.scrollTop).toBe(9000);
  expect(grid).toHaveAttribute('aria-rowcount', '1236');
  expect(app.of(`${API}/count`)).toHaveLength(1);
});

it('ボタンだけで列を並べ替えられる', async () => {
  const app = open();
  await screen.findByText('N0');
  await userEvent.click(boxes().getByRole('button', { name: '「地域」を上へ', hidden: true }));
  expect(labels()).toEqual(['番号', '地域', '金額', '備考']);
  expect(heads()).toEqual(['番号', '地域', '金額']);
  // 並びを変えただけなら、取り直さない
  expect(app.of(`${API}/rows`)).toHaveLength(1);
});

it('開いたときに検索しない画面では、「検索」を押すまで DB に問い合わせない', async () => {
  const app = open({ 'GET /api/screens/s1': () => ({ ...SCREEN, searchOnOpen: false, rights: ['view', 'export'] }) });
  expect(await screen.findByText(/条件を入れて「検索」を押してください/)).toBeVisible();
  expect(app.of(`${API}/rows`)).toHaveLength(0);
  expect(app.of(`${API}/count`)).toHaveLength(0);
  expect(app.of(`${API}/totals`)).toHaveLength(0);
  expect(screen.queryByRole('button', { name: '出力' })).toBeNull();

  await search();
  expect(await screen.findByText('N0')).toBeVisible();
  expect(await screen.findByText('1,234 件')).toBeVisible();
  expect(screen.getByRole('button', { name: '出力' })).toBeVisible();
});

it('値を表示名に置き換え、見せていない列の値も使ってリンクにする', async () => {
  const columns = [
    column('ID', '番号', { link: { url: 'https://example.co.jp/{AREA}/{NOTE}', newTab: true } }),
    column('PRICE', '担当'),
    column('AREA', '地域', { visible: false }),
    column('NOTE', '備考', { visible: false }),
  ];
  const app = open({
    'GET /api/screens/s1': () => ({ ...SCREEN, showTotals: false, columns }),
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    [`${API}/rows`]: (body: any) => ({ ...rowsOf(3)(body), labels: { PRICE: { 1000: '青木 花子' } } }),
  }, 3);

  const link = await screen.findByRole('link', { name: 'N0' });
  expect(link).toHaveAttribute('href', 'https://example.co.jp/1/%E5%82%99%E8%80%83');
  expect(link).toHaveAttribute('target', '_blank');
  expect(link).toHaveAttribute('rel', 'noopener noreferrer');
  expect(screen.getAllByRole('gridcell', { name: '青木 花子' })).toHaveLength(3);
  expect((app.of(`${API}/rows`)[0]!.body as { columns: string[] }).columns).toEqual(['ID', 'PRICE', 'AREA', 'NOTE']);
  expect(screen.queryByRole('columnheader', { name: '備考' })).toBeNull();
});
