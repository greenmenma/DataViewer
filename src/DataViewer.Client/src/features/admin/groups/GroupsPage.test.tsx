import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const PATH = '/api/admin/groups';
const groups = [
  { id: 'g1', version: 2, value: { name: '営業部', description: '', rules: [{ kind: 'users', userIds: ['U1001'] }] } },
  { id: 'g2', version: 1, value: { name: '派遣社員', description: '', rules: [] } },
];

afterEach(closeApp);

const open = (path: string, routes = {}) =>
  openApp(`/admin/groups/${path}`, {
    [`GET ${PATH}`]: () => groups,
    'GET /api/admin/connections': () => [{ id: 'c1', version: 1, value: { name: '人事DB', provider: 'postgreSql' } }],
    'GET /api/admin/user-source': () => ({ version: 1, value: { items: [{ connectionId: 'c1', sql: '', mapping: { POSITION: '役職' } }] } }),
    ...routes,
  });

const add = (name: string) => userEvent.click(screen.getByRole('button', { name }));
const rule = (n: number) => within(screen.getByRole('group', { name: new RegExp(`^決め方 ${n}：`) }));

it('五種類の規則を追加して保存できる', async () => {
  const app = open('new', { [`POST ${PATH}`]: ({ value }: { value: object }) => ({ id: 'n', version: 1, value }) });
  await userEvent.type(await screen.findByLabelText('名前'), '全種類');

  await add('SQL（1 人ずつ）');
  await userEvent.selectOptions(rule(1).getByLabelText('接続'), '人事DB');
  await userEvent.type(await rule(1).findByLabelText('SQL'), 'SELECT 1 FROM A WHERE ID = :userId');
  await add('SQL（一覧）');
  await userEvent.selectOptions(rule(2).getByLabelText('接続'), '人事DB');
  await userEvent.type(await rule(2).findByLabelText('SQL'), 'SELECT ID FROM B');
  await add('属性の条件');
  await userEvent.selectOptions(rule(3).getByLabelText('項目'), '役職');
  await userEvent.selectOptions(rule(3).getByLabelText('比較'), 'を含む');
  await userEvent.type(rule(3).getByLabelText('値'), '部長');
  await add('ユーザーの指定');
  fireEvent.change(rule(4).getByLabelText('ユーザー ID'), { target: { value: 'U1\nU2, U3\n' } });
  await add('他のグループ');
  await userEvent.click(rule(5).getByRole('checkbox', { name: '営業部' }));
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(app.of(`POST ${PATH}`)).toHaveLength(1));
  expect(app.of(`POST ${PATH}`)[0]!.body).toEqual({
    value: {
      name: '全種類',
      description: '',
      rules: [
        { kind: 'sqlPerUser', connectionId: 'c1', sql: 'SELECT 1 FROM A WHERE ID = :userId' },
        { kind: 'sqlList', connectionId: 'c1', sql: 'SELECT ID FROM B' },
        {
          kind: 'attribute',
          condition: { kind: 'group', op: 'and', items: [{ kind: 'condition', column: '役職', operator: 'contains', values: ['部長'] }] },
        },
        { kind: 'users', userIds: ['U1', 'U2', 'U3'] },
        { kind: 'groups', groupIds: ['g1'] },
      ],
    },
  });
});

it('使用中のグループを削除しようとすると、使っている場所を表示する', async () => {
  open('g1', { [`DELETE ${PATH}/g1`]: () => problem(409, 'in_use', '使用中のため削除できません：利用許可、メニュー「販売」の権限') });
  await userEvent.click(await screen.findByRole('button', { name: '削除' }));
  await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: '削除' }));

  expect(await screen.findByText(/メニュー「販売」の権限/)).toBeVisible();
});

it('保存する前の内容で所属者を確かめられる', async () => {
  const app = open('g1', {
    [`POST ${PATH}/members/preview`]: () => ({
      members: ['U1001', 'U1002'],
      hasMore: false,
      notes: ['「属性の条件」の所属者は一覧にできません。'],
      user: { userId: 'U1003', state: 'notMember', reason: 'どの決め方にも当てはまりません' },
    }),
  });
  await userEvent.type(await screen.findByLabelText('調べるユーザー ID'), 'u1003');
  await userEvent.click(screen.getByRole('button', { name: '所属者を確認' }));

  expect(await screen.findByText('U1002')).toBeVisible();
  expect(screen.getByText('「属性の条件」の所属者は一覧にできません。')).toBeVisible();
  expect(screen.getByText(/どの決め方にも当てはまりません/)).toBeVisible();
  expect(app.of(`POST ${PATH}/members/preview`)[0]!.body).toEqual({ id: 'g1', value: groups[0]!.value, userId: 'u1003' });
});

it('決め方の誤りを、その欄に表示する', async () => {
  open('g1', {
    [`PUT ${PATH}/g1`]: () =>
      problem(400, 'validation_failed', '', [{ field: 'rules[0].userIds', message: 'ユーザー ID を入力してください。' }]),
  });
  fireEvent.change(await screen.findByLabelText('ユーザー ID'), { target: { value: '' } });
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  expect(await screen.findByText('ユーザー ID を入力してください。')).toBeVisible();
  expect(screen.getByLabelText('ユーザー ID')).toHaveAttribute('aria-invalid', 'true');
});

it('追加した直後は、追加したグループを開いたままにする', async () => {
  const items = [...groups];
  open('new', {
    // 一覧の読み直しは、保存の応答より遅れて届く
    [`GET ${PATH}`]: async () => {
      const now = [...items];
      await new Promise((resolve) => setTimeout(resolve, 50));
      return now;
    },
    [`POST ${PATH}`]: ({ value }: { value: (typeof groups)[0]['value'] }) => {
      items.push({ id: 'n', version: 1, value });
      return items.at(-1);
    },
  });
  await userEvent.type(await screen.findByLabelText('名前'), '総務部');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  const link = await screen.findByRole('link', { name: '総務部' });
  await waitFor(() => expect(link).toHaveAttribute('aria-current', 'page'));
  expect(window.location.pathname).toBe('/admin/groups/n');
});

it('新しいグループを開くと名前の欄にフォーカスがある', async () => {
  open('new');

  const name = await screen.findByLabelText('名前');
  await waitFor(() => expect(document.activeElement).toBe(name));
});

it('決め方を追加したら増えた欄にフォーカスを移す', async () => {
  open('g1');
  await screen.findByLabelText('名前');
  await add('ユーザーの指定');

  await waitFor(() => expect(document.activeElement).toBe(rule(2).getByLabelText('ユーザー ID', { exact: true })));
});

it('グループがないときは追加の方法を案内する', async () => {
  open('', { [`GET ${PATH}`]: () => [] });

  expect(await screen.findByText('「グループを追加」から、所属や役職などでユーザーをまとめると、権限をまとめて設定できます。')).toBeVisible();
});
