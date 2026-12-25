import { expect, test } from '@playwright/test';
import { ALLOWED, DENIED } from '../playwright.config';

test('許可された人に共通レイアウトが表示される', async ({ page }) => {
  await page.goto(`${ALLOWED}/DataViewer/`);

  await expect(page).toHaveTitle('メニュー|データビュアー');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('データビュアー - メニュー');
  await expect(page.getByText('Confidential')).toBeVisible();
  await expect(page.getByRole('contentinfo')).toContainText('U1001');
});

for (const path of ['/dataviewer', '/DataViewer', '/DataViewer/']) {
  test(`${path} で開ける`, async ({ page }) => {
    await page.goto(ALLOWED + path);

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('データビュアー - メニュー');
  });
}

test('下の階層を再読み込みしても見つからない画面が崩れない', async ({ page }) => {
  await page.goto(`${ALLOWED}/DataViewer/sales/orders`);
  await page.reload();

  await expect(page).toHaveTitle('ページが見つかりません|データビュアー');
  // スタイルが読めていることを、ヘッダの背景色で確かめる
  await expect(page.getByRole('banner')).not.toHaveCSS('background-color', 'rgba(0, 0, 0, 0)');
  await expect(page.getByRole('banner')).toHaveCSS('color', /^(rgb\(255, 255, 255\)|oklab\(1 )/);

  await page.getByRole('link', { name: 'ホーム' }).click();
  await expect(page).toHaveTitle('メニュー|データビュアー');
});

test('許可のない人には利用できない画面だけが表示される', async ({ page }) => {
  await page.goto(`${DENIED}/DataViewer/`);

  await expect(page.getByRole('heading', { name: 'このシステムを利用できません' })).toBeVisible();
  await expect(page).toHaveTitle('利用できません');
  await expect(page.locator('body')).not.toContainText('データビュアー');
  await expect(page.getByRole('banner')).toHaveCount(0);
});

test('1024x600 でヘッダとフッタが画面内に収まる', async ({ page }) => {
  await page.setViewportSize({ width: 1024, height: 600 });
  await page.goto(`${ALLOWED}/DataViewer/`);

  await expect(page.getByRole('banner')).toBeInViewport({ ratio: 1 });
  await expect(page.getByRole('contentinfo')).toBeInViewport({ ratio: 1 });
  const overflow = await page.evaluate(() => {
    const { scrollWidth, scrollHeight } = document.documentElement;
    return [scrollWidth - innerWidth, scrollHeight - innerHeight];
  });
  expect(overflow).toEqual([0, 0]);
});

test('最小サイズを下回ると画面全体がスクロールする', async ({ page }) => {
  await page.setViewportSize({ width: 800, height: 500 });
  await page.goto(`${ALLOWED}/DataViewer/`);
  await expect(page.getByRole('banner')).toBeVisible();

  const size = await page.evaluate(() => {
    const { scrollWidth, scrollHeight } = document.documentElement;
    return [scrollWidth, scrollHeight];
  });
  expect(size).toEqual([1024, 600]);
});

test('ログインの期限切れの帯が出ても、フッタは画面内に収まり、印刷には出ない', async ({ page }) => {
  await page.setViewportSize({ width: 1024, height: 600 });
  // ログイン情報の API のほかを、期限切れ（401）にする（ほかの API が成功すると、帯は消える）
  await page.route('**/api/**', (route) =>
    route.request().url().includes('/api/session') ? route.continue() : route.fulfill({ status: 401, body: '' }));
  await page.goto(`${ALLOWED}/DataViewer/`);

  const band = page.getByRole('alert').filter({ hasText: 'ログインの有効期限が切れました' });
  await expect(band).toBeVisible();
  await expect(page.getByRole('contentinfo')).toBeInViewport({ ratio: 1 });
  expect(await page.evaluate(() => document.documentElement.scrollHeight - innerHeight)).toBeLessThanOrEqual(0);

  await page.emulateMedia({ media: 'print' });
  await expect(band).toBeHidden();
});
