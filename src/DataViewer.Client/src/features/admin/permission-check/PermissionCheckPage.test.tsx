import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const EVALUATE = 'POST /api/admin/permissions/evaluate';
const no = (reason: string) => ({ isAllowed: false, reason });
const yes = (reason: string) => ({ isAllowed: true, reason });

afterEach(closeApp);

it('権限の確認に理由を表示する', async () => {
  const app = openApp('/admin/permission-check', {
    [EVALUATE]: () => ({
      userId: 'U1002',
      displayName: '田中 美咲',
      department: '営業部',
      isComplete: false,
      system: yes('グループ「営業部」で許可'),
      administrator: no('許可がない'),
      groups: [
        { id: 'g1', name: '営業部', state: 'member', reason: '属性の条件に一致' },
        { id: 'g2', name: '派遣社員', state: 'unknown', reason: '人事DB に接続できません' },
      ],
      directoryNote: 'ドメインに接続できません',
      menus: [
        { id: 'm1', name: '販売', depth: 0, view: no('グループ「派遣社員」を判定できないため拒否'), rights: null },
        { id: 'm2', name: '受注一覧', depth: 1, view: yes('個人への許可'), rights: ['view', 'edit'] },
      ],
    }),
  });
  await userEvent.type(await screen.findByLabelText('ユーザー ID'), 'u1002{Enter}');

  expect(await screen.findByText('グループ「営業部」で許可')).toBeVisible();
  expect(app.of(EVALUATE)[0]!.body).toEqual({ userId: 'u1002' });
  expect(screen.getByRole('row', { name: '派遣社員 判定できない 人事DB に接続できません' })).toBeVisible();
  expect(screen.getByRole('row', { name: '販売 見えない グループ「派遣社員」を判定できないため拒否' })).toBeVisible();
  expect(screen.getByRole('row', { name: /^受注一覧 見える 個人への許可\s*できること：閲覧、編集$/ })).toBeVisible();
  expect(screen.getByText(/氏名や所属の一部を取得できませんでした/)).toBeVisible();
  expect(screen.getByText(/ドメインに接続できません/)).toBeVisible();
});

it('入力の誤りを欄に表示する', async () => {
  openApp('/admin/permission-check', {
    [EVALUATE]: () => problem(400, 'validation_failed', '', [{ field: 'userId', message: '確認するユーザー ID を入力してください。' }]),
  });
  await userEvent.click(await screen.findByRole('button', { name: '確認' }));

  expect(await screen.findByText('確認するユーザー ID を入力してください。')).toBeVisible();
});

it('すぐに反映できる', async () => {
  const app = openApp('/admin/permission-check', { 'POST /api/admin/permissions/cache/clear': () => undefined });
  await userEvent.click(await screen.findByRole('button', { name: 'すぐに反映' }));

  await waitFor(() => expect(app.of('POST /api/admin/permissions/cache/clear')).toHaveLength(1));
  expect(within(screen.getByRole('status')).getByText(/次の操作から/)).toBeVisible();
});
