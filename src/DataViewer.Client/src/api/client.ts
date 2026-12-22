interface ProblemDetails {
  detail?: string;
  code?: string;
  traceId?: string;
}

export class ApiError extends Error {
  constructor(
    /** HTTP の状態番号。サーバーにつながらないときは 0。 */
    readonly status: number,
    readonly code?: string,
    readonly traceId?: string,
    message?: string,
  ) {
    super(message ?? `API の呼び出しに失敗しました（${status}）`);
    this.name = 'ApiError';
  }
}

let csrfToken = '';

export function setCsrfToken(token: string): void {
  csrfToken = token;
}

/** @param path 先頭に / を付けない。例："api/session" */
export function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  return request<T>(path, { signal });
}

export function apiSend<T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body: unknown): Promise<T> {
  return request<T>(path, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrfToken },
    body: JSON.stringify(body),
  });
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
    throw new ApiError(response.status, problem.code, problem.traceId, problem.detail);
  }
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T);
}
