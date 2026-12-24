import { expect, test, type Page } from '@playwright/test';
import { TRANSFER } from '../playwright.config';

const APP = `${TRANSFER}/DataViewer`;

// 設定を丸ごと置き換えるため、順に動かす
test.describe.configure({ mode: 'serial' });

/** 設定画面の左の項目を開く。前の画面を操作しないよう、切り替わるまで待つ。 */
async function openSection(page: Page, name: string) {
  await page.getByRole('navigation', { name: '設定' }).getByRole('link', { name, exact: true }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`データビュアー - ${name}`);
}

async function addMenu(page: Page, name: string) {
  await openSection(page, 'メニュー');
  await page.getByRole('link', { name: 'メニューを追加' }).click();
  // 既にメニューがあると、新しいメニューの欄が出る前に、表示中のメニューの欄へ入力してしまう
  await expect(page.getByRole('heading', { name: '新しいメニュー' })).toBeVisible();
  await page.getByLabel('名前').fill(name);
  await page.getByLabel('URL').fill(`/${name}`);
  await page.getByRole('button', { name: '保存', exact: true }).click();
  await expect(page.getByText('保存しました')).toBeVisible();
}

test('設定の左に認証と移行・バックアップがある', async ({ page }) => {
  await page.goto(`${APP}/admin/system`);
  const nav = page.getByRole('navigation', { name: '設定' });

  await expect(nav.getByRole('link', { name: '認証', exact: true })).toBeVisible();
  await expect(nav.getByRole('link', { name: '移行・バックアップ', exact: true })).toBeVisible();
});

test('設定を書き出して取り込むと、書き出したときの設定に戻る', async ({ page }) => {
  await page.goto(`${APP}/admin/system`);
  await addMenu(page, '書き出す前');

  await openSection(page, '移行・バックアップ');
  const downloading = page.waitForEvent('download');
  await page.getByRole('button', { name: '書き出す' }).click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(/^dataviewer-settings_\d{8}_\d{4}\.json$/);
  const file = await download.path();

  await addMenu(page, '書き出した後');
  await openSection(page, '移行・バックアップ');
  await page.getByLabel('ファイル').setInputFiles(file);
  await page.getByRole('button', { name: '確認する' }).click();
  const table = page.getByRole('table', { name: '取り込むと変わる設定' });
  await expect(table.getByRole('row', { name: /メニュー/ }).getByRole('cell')).toHaveText(['メニュー', '0', '0', '1', '1']);

  await page.getByRole('button', { name: '反映する' }).click();
  await page.getByRole('dialog', { name: '設定を置き換えますか？' }).getByRole('button', { name: '置き換える' }).click();
  await expect(page.getByText('取り込みました。')).toBeVisible();

  await openSection(page, 'メニュー');
  await expect(page.getByRole('link', { name: /書き出す前/ })).toBeVisible();
  await expect(page.getByRole('link', { name: /書き出した後/ })).toHaveCount(0);
});

test('認証の画面で ID の変換を試せる', async ({ page }) => {
  await page.goto(`${APP}/admin/authentication`);
  await page.getByLabel('試すログイン名').fill('EXAMPLE\\u1001');

  await expect(page.getByText('EXAMPLE\\u1001 は U1001 になります')).toBeVisible();
  await page.getByLabel('ドメインを除く').uncheck();
  await expect(page.getByText('EXAMPLE\\u1001 は EXAMPLE\\U1001 になります')).toBeVisible();
});
