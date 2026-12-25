import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';
import type { ScreenConfig } from './screenTypes';

const PATH = '/api/admin/screens';

const column = (name: string, label: string, patch = {}) => ({
  name,
  label,
  type: 'text',
  dbType: 'nvarchar',
  format: null,
  width: 140,
  visible: true,
  pinned: false,
  filterable: true,
  sortable: true,
  filterExpression: null,
  options: null,
  aggregate: null,
  ...patch,
});

const orders = {
  name: '受注一覧',
  path: '/orders',
  connectionId: 'c1',
  source: { mode: 'sql', schema: null, table: null, withClause: '', sql: 'SELECT NAME FROM T', timeoutSeconds: 30, keyColumns: [] },
  columns: [column('NAME', '名前'), column('AREA', '地区')],
  initialSort: [],
  paging: { mode: 'infinite', pageSize: 100 },
  showTotals: false,
  restrictions: [],
  schemaVersion: 1,
};

const preview = {
  columns: [
    { name: 'NAME', dbType: 'nvarchar', type: 'text', isSupported: true, sortable: true, filterable: true },
    { name: 'AREA', dbType: 'nvarchar', type: 'text', isSupported: true, sortable: true, filterable: true },
    { name: 'PRICE', dbType: 'int', type: 'number', isSupported: true, sortable: true, filterable: true },
  ],
  rows: [['山田商店', '東京', '1200']],
  suggestedKeyColumns: [],
  warnings: ['行を一意にする列がありません。スクロールで続きを読むときに、行が抜けたり重複したりすることがあります。'],
  sql: 'SELECT x.* FROM (SELECT NAME FROM T) x',
  elapsedMilliseconds: 34,
};

afterEach(closeApp);

const open = (routes = {}, value: object = orders, path = '/admin/menus/screen:s1') =>
  openApp(path, {
    'GET /api/admin/menus': () => [],
    [`GET ${PATH}`]: () => [{ id: 's1', version: 3, value }],
    [`PUT ${PATH}/s1`]: (body: object) => ({ id: 's1', ...body, version: 4 }),
    [`POST ${PATH}/preview`]: () => preview,
    'GET /api/admin/connections': () => [{ id: 'c1', version: 1, value: { name: '基幹DB', provider: 'oracle' } }],
    'GET /api/admin/groups': () => [{ id: 'g1', version: 1, value: { name: '派遣社員', description: '', rules: [] } }],
    'GET /api/admin/settings/system': () => ({
      value: { defaultPagingMode: 'infinite', defaultPageSize: 100, defaultTimeoutSeconds: 30 },
      version: 0,
    }),
    ...routes,
  });

const tab = (name: string) => screen.findByRole('tab', { name: new RegExp(`^${name}(（|$)`) });
const goTo = async (name: string) => userEvent.click(await tab(name));
const save = () => userEvent.click(screen.getByRole('button', { name: '保存' }));
const run = async () => userEvent.click(await screen.findByRole('button', { name: '試し実行' }));

async function savedBy(app: ReturnType<typeof open>) {
  await waitFor(() => expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(1));
  return (app.of(`PUT ${PATH}/s1`)[0]!.body as { value: ScreenConfig }).value;
}

it('試し実行で増えた列だけを加え、直した表示名は残す', async () => {
  const app = open();
  await run();
  expect(await screen.findByText('増える列：PRICE')).toBeVisible();

  await userEvent.click(screen.getByRole('button', { name: '列に反映' }));
  await save();

  expect((await savedBy(app)).columns.map((x) => [x.name, x.label, x.type])).toEqual([
    ['NAME', '名前', 'text'],
    ['AREA', '地区', 'text'],
    ['PRICE', 'PRICE', 'number'],
  ]);
});

it('列に反映すると、表示名に DB のコメントを入れ、直した表示名は残す', async () => {
  const commented = {
    ...preview,
    columns: preview.columns.map((x) => ({ ...x, comment: { NAME: '得意先名', AREA: '地域', PRICE: '単価' }[x.name] })),
  };
  const app = open({ [`POST ${PATH}/preview`]: () => commented }, { ...orders, columns: [column('NAME', '名前'), column('AREA', 'AREA')] });
  await run();
  expect(await screen.findByText('表示名を DB のコメントにする列：AREA（地域）')).toBeVisible();

  await userEvent.click(screen.getByRole('button', { name: '列に反映' }));
  await save();

  expect((await savedBy(app)).columns.map((x) => x.label)).toEqual(['名前', '地域', '単価']);
});

it('列の値を、マスタの名前に置き換えて、リンクも付けられる', async () => {
  const app = open();
  await goTo('列');
  await userEvent.click(screen.getByRole('button', { name: 'AREAの詳細' }));
  await userEvent.selectOptions(screen.getByLabelText('AREAの表示の置き換え'), 'sql');
  await userEvent.selectOptions(screen.getByLabelText('AREAの表示を読む接続'), 'c1');
  await userEvent.click(screen.getByLabelText('AREAの表示の SQL'));
  await userEvent.paste('SELECT CODE, NAME FROM AREAS');
  await userEvent.click(screen.getByLabelText('AREAのリンクの URL'));
  await userEvent.paste('https://example.co.jp/{AREA}');
  await userEvent.click(screen.getByLabelText('AREAのリンクを別のタブで開く'));
  await save();

  expect((await savedBy(app)).columns[1]).toMatchObject({
    display: { source: 'sql', connectionId: 'c1', sql: 'SELECT CODE, NAME FROM AREAS' },
    link: { url: 'https://example.co.jp/{AREA}', newTab: false },
  });
});

it('開いたときに検索するかを選べ、初めは検索しない', async () => {
  const app = open();
  await goTo('一覧とガント');
  expect(screen.getByLabelText('開いたときに検索する')).not.toBeChecked();
  await userEvent.click(screen.getByLabelText('開いたときに検索する'));
  await save();

  expect((await savedBy(app)).searchOnOpen).toBe(true);
});

it('キーがないとき、行が抜けるおそれを示す', async () => {
  open();
  await run();

  expect(await screen.findByText(/行を一意にする列がありません/)).toBeVisible();
  expect(screen.getByRole('cell', { name: '山田商店' })).toBeVisible();
  expect(screen.getByText(/34 ミリ秒/)).toBeVisible();
});

it('試し実行の後に定義を変えたら、古い結果は反映できない', async () => {
  open();
  await run();
  await screen.findByText('増える列：PRICE');

  await userEvent.selectOptions(screen.getByLabelText('接続'), '');

  expect(screen.getByRole('button', { name: '列に反映' })).toBeDisabled();
  expect(screen.getByText(/定義が変わりました/)).toBeVisible();
});

it('入力エラーのあるタブに印を付け、最初の誤りを開く', async () => {
  open({
    [`PUT ${PATH}/s1`]: () =>
      problem(400, 'validation_failed', undefined, [{ field: 'columns[1].format', message: '書式は使えません。' }]),
  });
  await goTo('一覧とガント');
  await userEvent.click(screen.getByLabelText('合計の行を表示する'));
  await save();

  const columns = await screen.findByRole('tab', { name: '列（入力の誤りあり）' });
  await waitFor(() => expect(columns).toHaveAttribute('aria-selected', 'true'));
  expect(screen.getByText('書式は使えません。')).toBeVisible();
  expect(screen.getByLabelText('AREAの書式')).toHaveFocus();

  await userEvent.type(screen.getByLabelText('AREAの書式'), '0');
  expect(screen.getByRole('tab', { name: '列' })).toBeVisible();
});

it('SQLと表の指定を切り替えても、書いたSQLは消えない', async () => {
  const app = open();
  await userEvent.click(await screen.findByLabelText('表かビューを選ぶ'));
  await userEvent.type(screen.getByLabelText('表かビューの名前'), 'ORDERS');
  await userEvent.click(screen.getByLabelText('SQL を書く'));
  await save();

  expect((await savedBy(app)).source).toMatchObject({ mode: 'sql', sql: 'SELECT NAME FROM T', table: 'ORDERS' });
});

it('表の一覧から選べる', async () => {
  const app = open({
    'GET /api/admin/connections/c1/tables': () => [
      { schema: 'SALES', name: 'ORDERS', isView: false },
      { schema: 'SALES', name: 'V_ORDERS', isView: true },
    ],
  });
  await userEvent.click(await screen.findByLabelText('表かビューを選ぶ'));
  await userEvent.type(screen.getByLabelText('表かビューの名前'), 'ord');
  await userEvent.click(screen.getByRole('button', { name: '一覧から探す' }));

  await userEvent.click(await screen.findByRole('button', { name: 'SALES.V_ORDERS（ビュー）' }));
  await save();

  expect(app.of('GET /api/admin/connections/c1/tables')[0]!.url.searchParams.get('search')).toBe('ord');
  expect((await savedBy(app)).source).toMatchObject({ mode: 'table', schema: 'SALES', table: 'V_ORDERS' });
});

it('グループごとに見せない列と行の範囲を設定できる', async () => {
  const app = open();
  await goTo('列と行の制限');
  await userEvent.selectOptions(screen.getByLabelText('制限を加えるグループ'), 'g1');
  await userEvent.click(screen.getByRole('button', { name: '制限を追加' }));

  const panel = screen.getByRole('group', { name: '派遣社員の制限' });
  await userEvent.click(within(within(panel).getByRole('group', { name: '見せない列' })).getByLabelText('地区'));
  await userEvent.click(within(panel).getByLabelText('見られる行の条件'));
  await userEvent.paste('DEPT = :department');
  await save();

  expect((await savedBy(app)).restrictions).toEqual([
    { groupId: 'g1', hiddenColumns: ['AREA'], readOnlyColumns: [], rowFilterSql: 'DEPT = :department' },
  ]);
});

it('列の順番と、固定の選択肢を変えられる', async () => {
  const app = open();
  await goTo('列');
  await userEvent.click(screen.getByRole('button', { name: 'AREAを上へ' }));
  await userEvent.click(screen.getByRole('button', { name: 'AREAの詳細' }));
  await userEvent.selectOptions(screen.getByLabelText('AREAの選択肢'), 'items');
  await userEvent.click(screen.getByLabelText('AREAの選択肢の一覧'));
  await userEvent.paste('13\t東京\n27\t大阪\n99');
  await save();

  const { columns } = await savedBy(app);
  expect(columns.map((x) => x.name)).toEqual(['AREA', 'NAME']);
  expect(columns[0]!.options).toEqual({
    items: [{ value: '13', label: '東京' }, { value: '27', label: '大阪' }, { value: '99', label: '99' }],
    sql: null,
  });
});

it('初期の並び順とページ方式を設定できる', async () => {
  const app = open();
  await goTo('一覧とガント');
  await userEvent.selectOptions(screen.getByLabelText('並び順に加える列'), 'AREA');
  await userEvent.click(screen.getByRole('button', { name: '並び順に追加' }));
  await userEvent.selectOptions(screen.getByLabelText('地区の向き'), 'desc');
  await userEvent.click(screen.getByLabelText('ページを切り替える'));
  await userEvent.clear(screen.getByLabelText('1 ページの行数'));
  await userEvent.type(screen.getByLabelText('1 ページの行数'), '50');
  await save();

  expect(await savedBy(app)).toMatchObject({
    initialSort: [{ column: 'AREA', direction: 'desc' }],
    paging: { mode: 'page', pageSize: 50 },
  });
});

it('接続できず確かめられないときは、確認してから保存する', async () => {
  const app = open({
    [`PUT ${PATH}/s1`]: (body: object, url: URL) =>
      url.searchParams.get('unchecked') === 'true'
        ? { id: 's1', ...body, version: 4 }
        : problem(409, 'definition_unchecked', '基幹DBに接続できません。'),
  });
  await userEvent.type(await screen.findByRole('textbox', { name: '名前' }), '2');
  await save();

  const dialog = await screen.findByRole('dialog', { name: 'SQL を確かめられませんでした' });
  expect(dialog).toHaveTextContent('基幹DBに接続できません。');
  await userEvent.click(within(dialog).getByRole('button', { name: '確かめずに保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(2));
});

it('タブを矢印キーで移動できる', async () => {
  open();
  (await tab('検索の定義')).focus();
  await userEvent.keyboard('{ArrowRight}');
  expect(await tab('列')).toHaveFocus();
  expect(screen.getByRole('tabpanel', { name: '列' })).toBeVisible();
  await userEvent.keyboard('{End}');
  expect(await tab('編集')).toHaveAttribute('aria-selected', 'true');
});

it('新しい検索画面はシステムの設定の既定で始まる', async () => {
  open(
    {
      'GET /api/admin/settings/system': () => ({
        value: { defaultPagingMode: 'page', defaultPageSize: 50, defaultTimeoutSeconds: 60 },
        version: 1,
      }),
    },
    orders,
    '/admin/menus/new?kind=screen',
  );

  expect(await screen.findByLabelText('制限時間（秒）')).toHaveValue('60');
  await goTo('一覧とガント');
  expect(screen.getByRole('radio', { name: 'ページを切り替える' })).toBeChecked();
  expect(screen.getByLabelText('1 ページの行数')).toHaveValue('50');
});

it('接続の DB によって文字の検索で大文字と小文字を区別するかを示す', async () => {
  open();

  expect(await screen.findByText('Oracle では、文字の検索で大文字と小文字を区別します（「abc を含む」で「ABC」は出ません）。')).toBeVisible();
});

const many = { ...orders, columns: Array.from({ length: 12 }, (_, i) => column(`C${i + 1}`, `項目${i + 1}`)) };
const namesOf = (value: ScreenConfig) => value.columns.map((x) => x.name);

it('列をドラッグして、離れた場所へ並べ替えられる', async () => {
  const app = open({}, many);
  await goTo('列');
  const rowOf = (name: string) => screen.getByLabelText(`${name}の表示名`).closest('tr')!;
  const dataTransfer = { setData: vi.fn(), setDragImage: vi.fn() };
  fireEvent.dragStart(rowOf('C12').querySelector('.drag-handle')!, { dataTransfer });
  // jsdom の要素は高さが 0 のため、下半分に落とした扱いになる
  fireEvent.dragOver(rowOf('C1'), { dataTransfer, clientY: 1 });
  expect(rowOf('C1')).toHaveClass('drop-after');
  fireEvent.drop(rowOf('C1'), { dataTransfer });
  await save();

  expect(namesOf(await savedBy(app))).toEqual(['C1', 'C12', ...Array.from({ length: 10 }, (_, i) => `C${i + 2}`)]);
});

it('列を絞り込み、見つかった列だけの表示をまとめて切り替える', async () => {
  const app = open({}, many);
  await goTo('列');
  await userEvent.type(screen.getByLabelText('列を絞り込む'), '項目１{Enter}');
  // 1、10、11、12
  expect(screen.getByText('12 列のうち 4 列')).toBeVisible();
  expect(screen.queryByLabelText('C2の表示名')).toBeNull();
  expect(screen.getByRole('button', { name: 'C10を上へ' })).toBeDisabled();
  expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(0);

  await userEvent.click(screen.getByLabelText('見つかった列の表示をまとめて切り替える'));
  await userEvent.clear(screen.getByLabelText('列を絞り込む'));
  expect(screen.getByLabelText('すべての列の表示をまとめて切り替える')).toBePartiallyChecked();
  await save();

  expect((await savedBy(app)).columns.filter((x) => !x.visible).map((x) => x.name)).toEqual(['C1', 'C10', 'C11', 'C12']);
});

it('絞り込んでいても、誤りのある列は隠さない', async () => {
  open({ [`PUT ${PATH}/s1`]: () => Response.json({ code: 'validation_failed', errors: [{ field: 'columns[1].label', message: '表示名を入力してください。' }] }, { status: 422 }) }, many);
  await goTo('列');
  await userEvent.type(screen.getByLabelText('C2の表示名'), 'x');
  await userEvent.type(screen.getByLabelText('列を絞り込む'), 'C5');
  expect(screen.queryByLabelText('C2の表示名')).toBeNull();
  await save();

  expect(await screen.findByText('表示名を入力してください。')).toBeVisible();
  expect(screen.getByLabelText('C2の表示名')).toBeInvalid();
});
