import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../test/fakeApi';

afterEach(closeApp);

it('保存以外でログインの期限が切れたときも、ログインし直す方法を帯で知らせる', async () => {
  openApp('/admin/system', {
    'GET /api/admin/settings/system': () => problem(401, 'unauthenticated', 'ログインしてください。'),
  });

  const band = await screen.findByRole('alert', { name: 'ログインの有効期限が切れました' });
  expect(band).toHaveTextContent('別のタブでログインし直すと、この画面のまま続けられます。');
  expect(screen.getByRole('link', { name: '別のタブでログインし直す' })).toHaveAttribute('target', '_blank');
  expect(screen.getByRole('button', { name: 'この画面を読み込み直す' })).toBeVisible();
});

it('ログインし直して次の操作が通れば帯を消す', async () => {
  let count = 0;
  openApp('/admin/system', {
    'GET /api/admin/settings/system': () =>
      ++count === 1
        ? problem(401, 'unauthenticated', 'ログインしてください。')
        : { value: { systemName: 'データビュアー', showConfidential: false, confidentialText: '', timeZone: 'Asia/Tokyo', printLimit: 5000, csvFormulaGuard: false, defaultPagingMode: 'infinite', defaultPageSize: 100, defaultTimeoutSeconds: 30 }, version: 1 },
  });
  await screen.findByRole('alert', { name: 'ログインの有効期限が切れました' });

  await userEvent.click(screen.getByRole('button', { name: 'もう一度読み込む' }));

  await waitFor(() => expect(screen.queryByRole('alert', { name: 'ログインの有効期限が切れました' })).toBeNull());
});
