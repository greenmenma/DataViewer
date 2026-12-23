import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../../test/fakeApi';

const PATH = '/api/admin/settings/authentication';

afterEach(closeApp);

interface Options {
  mode?: string;
  running?: string;
  overridden?: string[];
  clientSecretConfigured?: boolean;
}

function openAuthentication({ mode = 'windows', running = 'windows', overridden = [], clientSecretConfigured = false }: Options = {}) {
  let stored = {
    value: {
      mode,
      userIdRule: { stripDomain: true, stripUpnSuffix: false, casing: 'upper' },
      entraId: null as null | { tenantId: string; clientId: string; userIdClaim: string },
    },
    version: 1,
  };
  return openApp('/admin/authentication', {
    [`GET ${PATH}`]: () => ({ ...stored, running: { mode: running }, overridden, clientSecretConfigured }),
    [`PUT ${PATH}`]: (body: typeof stored) => {
      stored = { value: body.value, version: body.version + 1 };
      return { version: stored.version };
    },
    [`POST ${PATH}/convert`]: (body: { sample: string; rule: { stripDomain: boolean; casing: string } }) => {
      let id = body.rule.stripDomain ? body.sample.split('\\').pop()! : body.sample;
      id = body.rule.casing === 'upper' ? id.toUpperCase() : id;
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

  expect(await screen.findByText('保存した方式（Entra ID）は、アプリの再起動後に有効になります。今は Windows 認証で動いています。')).toBeVisible();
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
