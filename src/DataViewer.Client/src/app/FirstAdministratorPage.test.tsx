import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem, session } from '../test/fakeApi';

const SETUP = 'GET /api/setup';
const CLAIM = 'POST /api/setup/administrator';

afterEach(closeApp);

/** 利用を許可されていない人として開く。管理者になった後はセッションを返す。 */
function openDenied(canClaimAdministrator: boolean, claim: () => unknown = () => undefined) {
  let isClaimed = false;
  return openApp('/', {
    'GET /api/session': () => (isClaimed ? session : problem(403, 'system_access_denied')),
    'GET /api/menus/root': () => ({ items: [] }),
    [SETUP]: () => ({ canClaimAdministrator, userId: 'U2001', csrfToken: 'setup-token' }),
    [CLAIM]: () => {
      const result = claim();
      isClaimed = result === undefined;
      return result;
    },
  });
}

it('管理者になれるときはボタンを出す', async () => {
  openDenied(true);

  expect(await screen.findByRole('heading', { name: 'まだ管理者がいません' })).toBeInTheDocument();
  expect(screen.getByText(/ユーザー ID：U2001/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: '管理者になる' })).toBeInTheDocument();
});

it('管理者になれないときは今までの画面', async () => {
  openDenied(false);

  expect(await screen.findByRole('heading', { name: 'このシステムを利用できません' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: '管理者になる' })).not.toBeInTheDocument();
});

it('押すとトークンを付けて送り、そのまま使い始められる', async () => {
  const app = openDenied(true);

  await userEvent.click(await screen.findByRole('button', { name: '管理者になる' }));

  await waitFor(() => expect(app.of(CLAIM)).toHaveLength(1));
  expect(app.of(CLAIM)[0]!.headers).toMatchObject({ 'X-CSRF-TOKEN': 'setup-token' });
  expect(await screen.findByRole('link', { name: '設定を開く' })).toBeInTheDocument();
});

it('先を越されたら知らせる', async () => {
  openDenied(true, () => problem(409, 'administrator_exists', 'ほかの人が先に管理者になりました。'));

  await userEvent.click(await screen.findByRole('button', { name: '管理者になる' }));

  expect(await screen.findByText('ほかの人が先に管理者になりました。')).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'このシステムを利用できません' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: '管理者になる' })).not.toBeInTheDocument();
});

it('拒否が残っていてなれないときは理由を出す', async () => {
  openDenied(true, () => problem(409, 'administrator_blocked', '利用許可か設定画面の権限で、あなたが拒否されているため、管理者になれません。'));

  await userEvent.click(await screen.findByRole('button', { name: '管理者になる' }));

  expect(await screen.findByText(/拒否されているため、管理者になれません/)).toBeInTheDocument();
  expect(screen.queryByText('ほかの人が先に管理者になりました。')).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: '管理者になる' })).not.toBeInTheDocument();
});
