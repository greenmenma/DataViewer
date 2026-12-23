import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';

const PATH = '/api/admin/settings/authentication';

afterEach(closeApp);

interface Options {
  mode?: string;
  running?: string;
  runningRule?: { stripDomain: boolean; stripUpnSuffix: boolean; casing: string };
  overridden?: string[];
  clientSecretConfigured?: boolean;
}

function openAuthentication({
  mode = 'windows',
  running = 'windows',
  runningRule = { stripDomain: true, stripUpnSuffix: false, casing: 'upper' },
  overridden = [],
  clientSecretConfigured = false,
}: Options = {}) {
  let stored = {
    value: {
      mode,
      userIdRule: { stripDomain: true, stripUpnSuffix: false, casing: 'upper' },
      entraId: null as null | { tenantId: string; clientId: string; userIdClaim: string },
    },
    version: 1,
  };
  return openApp('/admin/authentication', {
    [`GET ${PATH}`]: () => ({ ...stored, running: { mode: running, userIdRule: runningRule }, overridden, clientSecretConfigured }),
    [`PUT ${PATH}`]: (body: typeof stored) => {
      stored = { value: body.value, version: body.version + 1 };
      return { version: stored.version };
    },
    [`POST ${PATH}/convert`]: (body: { sample: string; rule: { stripDomain: boolean; casing: string } }) => {
      let id = body.rule.stripDomain ? body.sample.split('\\').pop()! : body.sample;
      id = body.rule.casing === 'upper' ? id.toUpperCase() : body.rule.casing === 'lower' ? id.toLowerCase() : id;
      return { userId: id };
    },
    [`POST ${PATH}/check`]: () => ({ ok: false, message: 'テナントが見つかりません。テナント ID を確かめてください。' }),
  });
}

it('変換の確認を出す', async () => {
  openAuthentication();

  expect(await screen.findByText('EXAMPLE\\u1001 は U1001 になります')).toBeVisible();
  await userEvent.click(screen.getByLabelText('ドメインを除く'));

  expect(await screen.findByText('EXAMPLE\\u1001 は EXAMPLE\\U1001 になります')).toBeVisible();
});

it('試すログイン名を変えられる', async () => {
  openAuthentication();
  const input = await screen.findByLabelText('試すログイン名');
  await userEvent.clear(input);
  await userEvent.type(input, 'CORP\\abc');

  expect(await screen.findByText('CORP\\abc は ABC になります')).toBeVisible();
});

it('保存した方式が動いている方式と違えば再起動後に有効になると示す', async () => {
  const app = openAuthentication();
  await userEvent.selectOptions(await screen.findByLabelText('方式'), 'entraId');
  await userEvent.type(screen.getByLabelText('テナント ID'), 'example.onmicrosoft.com');
  await userEvent.type(screen.getByLabelText('クライアント ID'), '11111111-2222-3333-4444-555555555555');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  expect(await screen.findByText('保存した方式（Entra ID）は、アプリの再起動後に有効になります。今は「Windows 認証」で動いています。')).toBeVisible();
  expect(app.of(`PUT ${PATH}`)[0]?.body).toMatchObject({
    value: { mode: 'entraId', entraId: { tenantId: 'example.onmicrosoft.com', userIdClaim: 'preferred_username' } },
  });
});

it('設定ファイルで決まっている項目は変えられない', async () => {
  openAuthentication({ overridden: ['mode'] });

  const select = await screen.findByLabelText('方式');
  expect(select).toBeDisabled();
  expect(screen.getByText('サーバーの設定ファイルで決まっているため、ここでは変えられません。')).toBeVisible();
});

it('テナントの確認の結果を出す', async () => {
  openAuthentication({ mode: 'entraId', running: 'entraId' });
  await userEvent.type(await screen.findByLabelText('テナント ID'), 'example.onmicrosoft.com');
  await userEvent.click(screen.getByRole('button', { name: '設定を確認' }));

  expect(await screen.findByText('テナントが見つかりません。テナント ID を確かめてください。')).toBeVisible();
});

it('Windows 認証では Entra ID の欄を切り替えの準備として出す', async () => {
  openAuthentication();

  expect(await screen.findByRole('heading', { name: 'Entra ID の設定（切り替えるときに使う）' })).toBeVisible();
  await waitFor(() => expect(screen.getByLabelText('テナント ID')).not.toBeDisabled());
});

it('シークレットがサーバーにあれば示す', async () => {
  openAuthentication({ mode: 'entraId', running: 'entraId', clientSecretConfigured: true });

  expect(await screen.findByText('クライアントシークレットは、サーバーの設定にあります。')).toBeVisible();
});

it('設定の左に認証がある', async () => {
  openAuthentication();

  expect(await screen.findByRole('link', { name: '認証' })).toHaveAttribute('aria-current', 'page');
  expect(await screen.findByText(/誤って入れなくなったときは、サーバーの appsettings.local.json の Authentication:Mode で戻せます。/)).toBeVisible();
});

it('方式が設定ファイルで決まっていれば再起動後に有効になるとは示さない', async () => {
  openAuthentication({ mode: 'entraId', running: 'windows', overridden: ['mode'] });

  expect(await screen.findByLabelText('方式')).toBeDisabled();
  expect(screen.queryByText(/保存した方式/)).toBeNull();
});

it('本人を指定した設定と合わなくなる変換規則は確かめてから保存する', async () => {
  const app = openAuthentication();
  const message = '本人を指定した許可・拒否のユーザー ID 1 件が、新しい規則で変換したログイン後の ID と合わなくなります（U9 → u9）。';
  app.routes[`PUT ${PATH}`] = (_body: unknown, url: URL) =>
    url.searchParams.get('confirmed') === 'true' ? { version: 2 } : problem(409, 'user_ids_changed', message);
  await userEvent.selectOptions(await screen.findByLabelText('大文字・小文字'), 'lower');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  const dialog = await screen.findByRole('dialog', { name: 'ユーザー ID が合わなくなる設定があります' });
  expect(dialog).toHaveTextContent(message);
  await userEvent.click(within(dialog).getByRole('button', { name: '規則を変えて保存する' }));

  expect(await screen.findByText('保存しました')).toBeVisible();
  expect(app.of(`PUT ${PATH}`).map((x) => x.url.searchParams.get('confirmed'))).toEqual([null, 'true']);
});

it('oid を選ぶとユーザー ID が GUID になることを示す', async () => {
  openAuthentication({ mode: 'entraId' });

  expect(await screen.findByText(/oid を選ぶと、ユーザー ID は GUID（00000000-0000-0000-0000-000000000000 の形）になります。/)).toBeVisible();
});

it('設定ファイルで決まっている変換規則の項目は変えられない', async () => {
  openAuthentication({ overridden: ['userIdRule.casing', 'userIdRule.stripDomain'] });

  const group = await screen.findByRole('group', { name: 'ユーザー ID の変換' });
  expect(within(group).getByLabelText('大文字・小文字')).toBeDisabled();
  expect(within(group).getByLabelText('ドメインを除く')).toBeDisabled();
  expect(within(group).getByLabelText('@ より前を使う')).toBeEnabled();
  expect(within(group).getByText('サーバーの設定ファイルで決まっている項目は、ここでは変えられません。')).toBeVisible();
});

it('設定ファイルで決まっている変換規則は動いている値で示し変換も試す', async () => {
  openAuthentication({ overridden: ['userIdRule.casing'], runningRule: { stripDomain: true, stripUpnSuffix: false, casing: 'lower' } });

  expect(await screen.findByLabelText('大文字・小文字')).toHaveValue('lower');
  expect(await screen.findByText('EXAMPLE\\u1001 は u1001 になります')).toBeVisible();
});
