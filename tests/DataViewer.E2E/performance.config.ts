import { defineConfig } from '@playwright/test';

const client = '../../src/DataViewer.Client';

/** 一覧グリッドの性能測定。ほかのテストと同時に動かすと数字がぶれるため、設定を分ける。 */
export default defineConfig({
  testDir: './performance',
  workers: 1,
  reporter: 'list',
  timeout: 90_000,
  use: { channel: 'chrome', locale: 'ja-JP', viewport: { width: 1440, height: 900 } },
  webServer: {
    command: `npx vite build -c vite.bench.config.ts && npx vite preview -c vite.bench.config.ts`,
    cwd: client,
    url: 'http://localhost:5190',
    gracefulShutdown: { signal: 'SIGTERM', timeout: 5000 },
  },
});
