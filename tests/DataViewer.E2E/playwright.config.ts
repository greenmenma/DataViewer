import { defineConfig } from '@playwright/test';

export const ALLOWED = 'http://localhost:5181';
export const DENIED = 'http://localhost:5182';
/** 設定を変えるテスト専用。ほかのテストに影響させない。 */
export const SETTINGS = 'http://localhost:5183';
/** 検索画面のテスト専用。 */
export const SEARCH = 'http://localhost:5184';
/** 編集のテスト専用。 */
export const EDIT = 'http://localhost:5185';
/** ガントのテスト専用。 */
export const GANTT = 'http://localhost:5186';
/** 出力と印刷のテスト専用。 */
export const OUTPUT = 'http://localhost:5187';
/** 設定の書き出しと取り込みのテスト専用。設定を丸ごと置き換えるため分ける。 */
export const TRANSFER = 'http://localhost:5188';

const server = (url: string, userId: string) => ({
  command: `node server.mjs ${new URL(url).port} ${userId}`,
  url: `${url}/api/health`,
  gracefulShutdown: { signal: 'SIGTERM' as const, timeout: 5000 },
});

export default defineConfig({
  testDir: './tests',
  globalSetup: './globalSetup.ts',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  timeout: 15_000,
  use: {
    // パソコンに入っている Chrome を使う
    channel: 'chrome',
    locale: 'ja-JP',
    viewport: { width: 1440, height: 900 },
    trace: 'retain-on-failure',
  },
  webServer: [server(ALLOWED, 'U1001'), server(DENIED, 'U9999'), server(SETTINGS, 'U1001'), server(SEARCH, 'U1001'), server(EDIT, 'U1001'), server(GANTT, 'U1001'), server(OUTPUT, 'U1001'), server(TRANSFER, 'U1001')],
});
