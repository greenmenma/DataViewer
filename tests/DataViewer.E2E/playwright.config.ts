import { defineConfig } from '@playwright/test';

export const ALLOWED = 'http://localhost:5181';
export const DENIED = 'http://localhost:5182';

const server = (url: string, userId: string) => ({
  command: `node server.mjs ${new URL(url).port} ${userId}`,
  url: `${url}/api/health`,
  gracefulShutdown: { signal: 'SIGTERM' as const, timeout: 5000 },
});

export default defineConfig({
  testDir: './tests',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: {
    // パソコンに入っている Chrome を使う
    channel: 'chrome',
    locale: 'ja-JP',
    viewport: { width: 1440, height: 900 },
    trace: 'retain-on-failure',
  },
  webServer: [server(ALLOWED, 'U1001'), server(DENIED, 'U9999')],
});
