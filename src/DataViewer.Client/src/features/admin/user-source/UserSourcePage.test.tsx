import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const PATH = '/api/admin/user-source';
const saved = {
  version: 3,
  value: { items: [{ connectionId: 'c1', sql: 'SELECT NAME FROM E WHERE ID = :userId', mapping: { NAME: 'displayName', POSITION: '役職' } }] },
};

afterEach(closeApp);

const open = (routes = {}) =>
  openApp('/admin/user-source', {
    [`GET ${PATH}`]: () => saved,
    [`PUT ${PATH}`]: () => ({ version: 4 }),
    'GET /api/admin/connections': () => [
      { id: 'c1', version: 1, value: { name: '人事DB', provider: 'postgreSql' } },
      { id: 'c2', version: 1, value: { name: '販売DB', provider: 'sqlServer' } },
    ],
    ...routes,
  });

it('取得元を追加して、列と属性の対応を保存できる', async () => {
  const app = open();
  await userEvent.click(await screen.findByRole('button', { name: '取得元を追加' }));
  const second = within(screen.getByRole('group', { name: '取得元 2' }));
  await userEvent.selectOptions(second.getByLabelText('接続'), '販売DB');
  await userEvent.type(await second.findByLabelText('SQL'), 'SELECT DEPT FROM D WHERE ID = :userId');
  await userEvent.type(second.getByLabelText('列名'), 'DEPT');
  await userEvent.selectOptions(second.getByLabelText('属性'), '所属名');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`PUT ${PATH}`)).toHaveLength(1));
  expect(app.of(`PUT ${PATH}`)[0]!.body).toEqual({
    version: 3,
    value: {
      items: [
        saved.value.items[0],
        { connectionId: 'c2', sql: 'SELECT DEPT FROM D WHERE ID = :userId', mapping: { DEPT: 'department' } },
      ],
    },
  });
});

it('同じ列を二度使うと、保存せずに知らせる', async () => {
  const app = open();
  await userEvent.click(await screen.findByRole('button', { name: '列を追加' }));
  await userEvent.type(screen.getAllByLabelText('列名')[2]!, 'name');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  expect(await screen.findByText('列「name」が重複しています。')).toBeVisible();
  expect(app.of(`PUT ${PATH}`)).toHaveLength(0);
});

it('保存する前に、ユーザー ID を入れて試せる', async () => {
  const app = open({
    [`POST ${PATH}/preview`]: () => ({
      userId: 'U1002',
      displayName: '田中 美咲',
      department: '',
      attributes: [{ name: '役職', value: '主任' }],
      sources: [{ columns: ['NAME', 'POSITION'], isFound: true, error: null }],
    }),
  });
  await userEvent.type(await screen.findByLabelText('ユーザー ID'), 'U1002{Enter}');

  expect(await screen.findByText('田中 美咲')).toBeVisible();
  expect(screen.getByText('主任')).toBeVisible();
  expect(app.of(`POST ${PATH}/preview`)[0]!.body).toEqual({ config: saved.value, userId: 'U1002' });
  expect(app.of(`PUT ${PATH}`)).toHaveLength(0);
});
