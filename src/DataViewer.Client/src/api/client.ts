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

export function setCsrfToken(token: string): void {
  csrfToken = token;
}

/** 使っている途中で権限がなくなったときの処理を決める。 */
export function onAccessChanged(handler: () => void): void {
  handleAccessChanged = handler;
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
  const send = () => {
    const isForm = body instanceof FormData;
    return request<T>(path, {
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
  let response: Response;
  try {
    response = await fetch(new URL(path, document.baseURI), init);
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      throw error;
    }
    throw new ApiError(0, undefined, undefined, 'サーバーに接続できません');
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
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T);
}
