import { ApiError, apiGet, apiSend, setCsrfToken } from './client';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal('fetch', fetchMock);
  const base = document.createElement('base');
  base.href = 'http://localhost:3000/DataViewer/';
  document.head.append(base);
});

afterEach(() => {
  document.querySelector('base')?.remove();
  vi.unstubAllGlobals();
});

function lastRequest() {
  const [url, init] = fetchMock.mock.calls.at(-1)!;
  return { url: String(url), init, headers: new Headers(init?.headers) };
}

it('アプリの場所を基準にした URL を呼ぶ', async () => {
  fetchMock.mockResolvedValue(Response.json({ userId: 'U1001' }));

  await expect(apiGet('api/session')).resolves.toEqual({ userId: 'U1001' });

  expect(lastRequest().url).toBe('http://localhost:3000/DataViewer/api/session');
});

it('書き込みには CSRF トークンと JSON の本文を付ける', async () => {
  fetchMock.mockResolvedValue(Response.json({ version: 1 }));
  setCsrfToken('token-1');

  await apiSend('PUT', 'api/admin/settings/system', { version: 0 });

  const { init, headers } = lastRequest();
  expect(init?.method).toBe('PUT');
  expect(headers.get('X-CSRF-TOKEN')).toBe('token-1');
  expect(headers.get('Content-Type')).toBe('application/json');
  expect(init?.body).toBe('{"version":0}');
});

it('Problem Details の理由コードと問い合わせ番号を取り出す', async () => {
  fetchMock.mockResolvedValue(
    new Response(JSON.stringify({ code: 'settings_conflict', traceId: 't-1', detail: '先に変更されました' }), {
      status: 409,
      headers: { 'Content-Type': 'application/problem+json' },
    }),
  );

  const error = await apiGet('api/x').catch((e: unknown) => e);

  expect(error).toBeInstanceOf(ApiError);
  expect(error).toMatchObject({
    status: 409,
    code: 'settings_conflict',
    traceId: 't-1',
    message: '先に変更されました',
  });
});

it('JSON でないエラー応答でも状態番号を伝える', async () => {
  fetchMock.mockResolvedValue(new Response('<html>', { status: 502 }));

  await expect(apiGet('api/x')).rejects.toMatchObject({ name: 'ApiError', status: 502 });
});

it('通信できないときの状態番号は 0', async () => {
  fetchMock.mockRejectedValue(new TypeError('Failed to fetch'));

  await expect(apiGet('api/x')).rejects.toMatchObject({ name: 'ApiError', status: 0 });
});

it('中止した呼び出しは通信エラーにしない', async () => {
  fetchMock.mockRejectedValue(new DOMException('中止', 'AbortError'));

  await expect(apiGet('api/x')).rejects.toMatchObject({ name: 'AbortError' });
});

it('本文のない成功応答を受け取れる', async () => {
  fetchMock.mockResolvedValue(new Response(null, { status: 204 }));

  await expect(apiSend('DELETE', 'api/x', {})).resolves.toBeUndefined();
});

it('入力の誤りを欄ごとに取り出す', async () => {
  const errors = [{ field: 'name', message: '名前を入力してください。' }];
  fetchMock.mockResolvedValue(Response.json({ code: 'validation_failed', errors }, { status: 400 }));

  await expect(apiSend('PUT', 'api/x', {})).rejects.toMatchObject({ errors });
});

it('CSRF トークンが古いときは、取り直して一度だけやり直す', async () => {
  const invalid = () => Response.json({ code: 'csrf_invalid' }, { status: 400 });
  fetchMock
    .mockResolvedValueOnce(invalid())
    .mockResolvedValueOnce(Response.json({ csrfToken: 'token-2' }))
    .mockResolvedValueOnce(Response.json({ version: 2 }));

  await expect(apiSend('PUT', 'api/x', {})).resolves.toEqual({ version: 2 });
  expect(lastRequest().headers.get('X-CSRF-TOKEN')).toBe('token-2');

  fetchMock.mockImplementation((url) =>
    Promise.resolve(String(url).endsWith('session') ? Response.json({ csrfToken: 'token-3' }) : invalid()),
  );
  await expect(apiSend('PUT', 'api/x', {})).rejects.toMatchObject({ code: 'csrf_invalid' });
});

it('ファイルはそのまま送る', async () => {
  fetchMock.mockResolvedValue(Response.json({ id: 'i' }));
  const form = new FormData();

  await apiSend('POST', 'api/x', form);

  expect(lastRequest().init?.body).toBe(form);
  expect(lastRequest().headers.has('Content-Type')).toBe(false);
});
