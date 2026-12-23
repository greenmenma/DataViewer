export interface FieldError {
  /** 欄の名前。例："read.userName"、"rules[0].sql" */
  field: string;
  message: string;
}

interface ProblemDetails {
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: FieldError[];
  [extension: string]: unknown;
}

export class ApiError extends Error {
  constructor(
    /** HTTP の状態番号。サーバーにつながらないときは 0。 */
    readonly status: number,
    readonly code?: string,
    readonly traceId?: string,
    message?: string,
    /** 入力の誤り。 */
    readonly errors: FieldError[] = [],
    /** 応答の本文。API ごとに足した項目（保存できなかった行など）を読む。 */
    readonly details: Readonly<Record<string, unknown>> = {},
  ) {
    super(message ?? `API の呼び出しに失敗しました（${status}）`);
    this.name = 'ApiError';
  }
}

/** 今の利用者と権限を返す API。 */
export const SESSION_PATH = 'api/session';

/** 権限が変わったことを示す理由コード。 */
const ACCESS_CHANGED = ['system_access_denied', 'admin_required'];

let csrfToken = '';
let handleAccessChanged = () => {};
let handleSignedOut: (isSignedOut: boolean) => void = () => {};

export function setCsrfToken(token: string): void {
  csrfToken = token;
}

/** 使っている途中で権限がなくなったときの処理を決める。 */
export function onAccessChanged(handler: () => void): void {
  handleAccessChanged = handler;
}

/** ログインの期限が切れたとき（true）と、また使えるようになったとき（false）の処理を決める。 */
export function onSignedOut(handler: (isSignedOut: boolean) => void): void {
  handleSignedOut = handler;
}

/** @param path 先頭に / を付けない。例："api/session" */
export function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  return request<T>(path, { signal });
}

/**
 * @param body JSON にする値か、ファイルを含む FormData。
 * @param options keepalive なら、画面を閉じても送信を続ける。
 */
export async function apiSend<T>(
  method: 'POST' | 'PUT' | 'DELETE',
  path: string,
  body?: unknown,
  options: Pick<RequestInit, 'signal' | 'keepalive'> = {},
): Promise<T> {
  return parse<T>(await sendWithToken(method, path, body, options));
}

/** 応答をファイルとして受け取る。ファイル名は Content-Disposition から取る。 */
export async function apiDownload(path: string, body?: unknown): Promise<{ blob: Blob; fileName: string }> {
  const response = await sendWithToken('POST', path, body, {});
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const plain = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  return { blob: await response.blob(), fileName: encoded ? decodeURIComponent(encoded) : (plain ?? 'download') };
}

async function sendWithToken(
  method: 'POST' | 'PUT' | 'DELETE',
  path: string,
  body: unknown,
  options: Pick<RequestInit, 'signal' | 'keepalive'>,
): Promise<Response> {
  const send = () => {
    const isForm = body instanceof FormData;
    return fetchChecked(path, {
      ...options,
      method,
      // FormData の Content-Type は、区切りの文字を含めてブラウザーが付ける
      headers: { ...(!isForm && { 'Content-Type': 'application/json' }), 'X-CSRF-TOKEN': csrfToken },
      body: isForm ? body : JSON.stringify(body),
    });
  };
  try {
    return await send();
  } catch (error) {
    if (!(error instanceof ApiError) || error.code !== 'csrf_invalid') {
      throw error;
    }
    // ログインし直した後などはトークンが古くなっている
    setCsrfToken((await apiGet<{ csrfToken: string }>(SESSION_PATH)).csrfToken);
    return send();
  }
}

async function request<T>(path: string, init: RequestInit): Promise<T> {
  return parse<T>(await fetchChecked(path, init));
}

async function parse<T>(response: Response): Promise<T> {
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T);
}

/** 失敗の応答は ApiError にする。 */
async function fetchChecked(path: string, init: RequestInit): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(new URL(path, document.baseURI), init);
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      throw error;
    }
    throw new ApiError(0, undefined, undefined, 'サーバーに接続できません');
  }

  // 保存以外の操作でも期限切れに気づけるよう、まとめて知らせる（セッションの確認そのものは、専用の画面で扱う）
  if (path !== SESSION_PATH) {
    handleSignedOut(response.status === 401);
  }
  if (!response.ok) {
    // 途中の機器が返すエラーなど、JSON でない場合もある
    const problem = (await response.json().catch(() => ({}))) as ProblemDetails;
    // 確認そのものが拒否されたときまで知らせると、確認を繰り返してしまう
    if (path !== SESSION_PATH && problem.code && ACCESS_CHANGED.includes(problem.code)) {
      handleAccessChanged();
    }
    throw new ApiError(response.status, problem.code, problem.traceId, problem.detail, problem.errors, problem);
  }
  return response;
}
