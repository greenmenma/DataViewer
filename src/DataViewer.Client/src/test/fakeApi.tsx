import { cleanup, render } from '@testing-library/react';
import { App } from '../app/App';
import type { Session } from '../app/SessionProvider';

export const session: Session = {
  userId: 'U1001',
  displayName: '青木 花子',
  department: '営業一課',
  systemName: 'データビュアー',
  showConfidential: true,
  confidentialText: 'Confidential',
  isAdministrator: true,
  csrfToken: 'token-1',
  printLimit: 5000,
  iconId: '',
  baseColor: '#2f7d5b',
};

// eslint-disable-next-line @typescript-eslint/no-explicit-any
type Handler = (body: any, url: URL) => unknown;

interface Call {
  key: string;
  body: unknown;
  signal?: AbortSignal | null;
  url: URL;
  headers?: HeadersInit;
}

/** 応答を決めておき、実際の画面を開く。キーは「GET /api/session」の形。 */
export function openApp(path: string, routes: Record<string, Handler> = {}) {
  const calls: Call[] = [];
  const all: Record<string, Handler> = { 'GET /api/session': () => session, ...routes };
  vi.stubGlobal('fetch', async (input: URL | string, init?: RequestInit) => {
    const url = new URL(input);
    const key = `${init?.method ?? 'GET'} ${url.pathname}`;
    const body = typeof init?.body === 'string' ? (JSON.parse(init.body) as unknown) : init?.body;
    calls.push({ key, body, url, signal: init?.signal, headers: init?.headers });
    const handler = all[key];
    const result = handler ? await handler(body, url) : problem(404, 'not_found', `用意していない呼び出し：${key}`);
    if (result instanceof Response) {
      return result;
    }
    return result === undefined ? new Response(null, { status: 204 }) : Response.json(result);
  });
  const base = document.createElement('base');
  base.href = 'http://localhost:3000/';
  document.head.append(base);
  window.history.replaceState(null, '', path);
  const view = render(<App />);
  return { ...view, routes: all, calls, of: (key: string) => calls.filter((x) => x.key === key) };
}

export function problem(status: number, code: string, detail?: string, errors?: { field: string; message: string }[]) {
  return Response.json({ code, detail, errors }, { status });
}

export function closeApp() {
  cleanup();
  document.querySelector('base')?.remove();
  vi.unstubAllGlobals();
}
