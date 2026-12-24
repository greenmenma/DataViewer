import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';
import type { ScreenConfig } from './screenTypes';

const PATH = '/api/admin/screens';

const column = (name: string, type = 'text', patch = {}) => ({
  name, label: name, type, dbType: 'nvarchar', format: null, width: 140, visible: true, pinned: false, filterable: true,
  sortable: true, filterExpression: null, options: null, aggregate: null, editable: true, validation: null, ...patch,
});

const edit = {
  enabled: false, allowInsert: false, allowDelete: false, mode: 'auto', table: null, versionColumn: null,
  insertSql: null, updateSql: null, deleteSql: null, logValues: false, plan: null,
};

const orders = {
  name: '受注一覧',
  path: '/orders',
  connectionId: 'c1',
  source: { mode: 'sql', schema: null, table: null, withClause: '', sql: 'SELECT * FROM ORDERS', timeoutSeconds: 30, keyColumns: ['ORDER_NO'] },
  columns: [column('ORDER_NO', 'number'), column('CUSTOMER'), column('AMOUNT', 'number'), column('TOTAL', 'number')],
  initialSort: [],
  paging: { mode: 'infinite', pageSize: 100 },
  showTotals: false,
  restrictions: [],
  schemaVersion: 1,
  edit,
};

const plan = {
  canEdit: true, table: { schema: null, name: 'ORDERS' },
  columnMap: { ORDER_NO: 'ORDER_NO', CUSTOMER: 'CUSTOMER', AMOUNT: 'AMOUNT', TOTAL: 'TOTAL' },
  readOnlyColumns: ['ORDER_NO', 'TOTAL'], reasons: [], generatedColumns: ['TOTAL'],
};

afterEach(closeApp);

const open = (value: object = orders, routes = {}) =>
  openApp('/admin/menus/screen:s1', {
    'GET /api/admin/menus': () => [],
    [`GET ${PATH}`]: () => [{ id: 's1', version: 3, value }],
    [`PUT ${PATH}/s1`]: (body: object) => ({ id: 's1', ...body, version: 4 }),
    [`POST ${PATH}/update-plan`]: () => ({ plan, sql: ['UPDATE "ORDERS" SET "CUSTOMER" = :v0 WHERE "ORDER_NO" = :k0'] }),
    'GET /api/admin/connections': () => [{ id: 'c1', version: 1, value: { name: '基幹DB', provider: 'oracle' } }],
    'GET /api/admin/groups': () => [],
    ...routes,
  });

const goTo = async (name: string) => userEvent.click(await screen.findByRole('tab', { name: new RegExp(`^${name}(（|$)`) }));

it('編集を許可すると、判定の結果と生成したSQLを示す', async () => {
  const app = open();
  await goTo('編集');
  expect(screen.getByText('「判定する」を押すと、この定義で更新できるかを調べます。')).toBeVisible();

  await userEvent.click(screen.getByRole('checkbox', { name: '一覧での編集を許可する' }));
  await userEvent.click(screen.getByRole('checkbox', { name: '行の削除を許可する' }));
  await userEvent.click(screen.getByRole('button', { name: '判定する' }));

  const result = await screen.findByRole('region', { name: '判定の結果' });
  expect(within(result).getByText('更新できます。更新先：ORDERS')).toBeVisible();
  expect(within(result).getByText('自動で編集できない列：ORDER_NO、TOTAL')).toBeVisible();
  expect(within(result).getByText(/UPDATE "ORDERS" SET/)).toBeVisible();
  expect((app.of(`POST ${PATH}/update-plan`)[0]!.body as ScreenConfig).edit).toMatchObject({ enabled: true, allowDelete: true });

  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  await waitFor(() => expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(1));
  expect((app.of(`PUT ${PATH}/s1`)[0]!.body as { value: ScreenConfig }).value.edit).toMatchObject({ enabled: true, allowDelete: true, mode: 'auto' });
});

it('自動で判定できないとき、理由と別の方法を示す', async () => {
  open(orders, {
    [`POST ${PATH}/update-plan`]: () => ({
      plan: { ...plan, canEdit: false, table: null, reasons: ['複数の表（ORDERS、CUSTOMERS）の列が含まれています。更新先の表を指定してください。'] },
      sql: [],
    }),
  });
  await goTo('編集');
  await userEvent.click(screen.getByRole('checkbox', { name: '一覧での編集を許可する' }));
  await userEvent.click(screen.getByRole('button', { name: '判定する' }));

  const result = await screen.findByRole('region', { name: '判定の結果' });
  expect(within(result).getByText(/複数の表/)).toBeVisible();
  expect(within(result).getByText('「更新先の表を指定する」か「更新の SQL を書く」に切り替えると、更新できるようになります。')).toBeVisible();

  await userEvent.click(screen.getByRole('radio', { name: '更新先の表を指定する' }));
  expect(screen.getByRole('textbox', { name: '更新先の表' })).toBeVisible();
  await userEvent.click(screen.getByRole('radio', { name: '更新の SQL を書く' }));
  expect(screen.getByText(/:old_列名/)).toBeVisible();
});

it('キーがないと編集を許可できず、理由を示す', async () => {
  open({ ...orders, source: { ...orders.source, keyColumns: [] } });
  await goTo('編集');

  expect(screen.getByRole('checkbox', { name: '一覧での編集を許可する' })).toBeDisabled();
  expect(screen.getByText('「検索の定義」で行を一意にする列を選ぶと、編集を許可できます。')).toBeVisible();
});

it('自動で編集できない列は理由を示して選べない', async () => {
  open({ ...orders, edit: { ...edit, enabled: true, plan } });
  await goTo('列');

  for (const name of ['ORDER_NO', 'TOTAL', 'CUSTOMER']) {
    await userEvent.click(screen.getByRole('button', { name: `${name}の詳細` }));
  }

  expect(screen.getByRole('checkbox', { name: 'ORDER_NOを編集できる' })).toBeDisabled();
  expect(screen.getByText('行を一意にする列は、行を追加するときだけ入力できます。')).toBeVisible();
  expect(screen.getByRole('checkbox', { name: 'TOTALを編集できる' })).toBeDisabled();
  expect(screen.getByText('計算列や自動採番など、DB が値を決める列です。')).toBeVisible();
  expect(screen.getByRole('checkbox', { name: 'CUSTOMERを編集できる' })).toBeEnabled();
});

it('列ごとに必須と文字数と範囲を設定できる', async () => {
  const app = open({ ...orders, edit: { ...edit, enabled: true, plan } });
  await goTo('列');
  for (const name of ['CUSTOMER', 'AMOUNT']) {
    await userEvent.click(screen.getByRole('button', { name: `${name}の詳細` }));
  }

  await userEvent.click(screen.getByRole('checkbox', { name: 'CUSTOMERは入力が必須' }));
  await userEvent.type(screen.getByRole('textbox', { name: 'CUSTOMERの最大文字数' }), '20');
  // 文字の列には範囲がない
  expect(screen.queryByRole('textbox', { name: 'CUSTOMERの最小' })).toBeNull();
  await userEvent.type(screen.getByRole('textbox', { name: 'AMOUNTの最小' }), '0');
  await userEvent.type(screen.getByRole('textbox', { name: 'AMOUNTの最大' }), '1000');
  await userEvent.click(screen.getByRole('checkbox', { name: 'AMOUNTを編集できる' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(1));
  const saved = (app.of(`PUT ${PATH}/s1`)[0]!.body as { value: ScreenConfig }).value.columns;
  expect(saved[1]!.validation).toEqual({ required: true, maxLength: 20, min: null, max: null });
  expect(saved[2]!).toMatchObject({ editable: false, validation: { required: false, maxLength: null, min: '0', max: '1000' } });
});

it('判定の後に定義を変えたら、古い判定の結果は出さない', async () => {
  open({ ...orders, edit: { ...edit, enabled: true } });
  await goTo('編集');
  await userEvent.click(screen.getByRole('button', { name: '判定する' }));
  expect(await screen.findByRole('region', { name: '判定の結果' })).toBeVisible();

  await userEvent.click(screen.getByRole('checkbox', { name: '行の追加を許可する' }));

  expect(screen.queryByRole('region', { name: '判定の結果' })).toBeNull();
});
