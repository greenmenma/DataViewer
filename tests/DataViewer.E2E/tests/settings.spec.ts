import { expect, test, type Browser, type Page } from '@playwright/test';
import { SETTINGS } from '../playwright.config';

const APP = `${SETTINGS}/DataViewer`;

// 前のテストで登録した設定を、次のテストで使う
test.describe.configure({ mode: 'serial' });

test.afterEach(async ({ browser }) => {
  await Promise.all(browser.contexts().map((x) => x.close()));
});

/** 指定した人で画面を開く。 */
async function openAs(browser: Browser, userId: string, path = '/'): Promise<Page> {
  const context = await browser.newContext({ locale: 'ja-JP', viewport: { width: 1440, height: 900 } });
  await context.addCookies([{ name: 'DataViewer.DevelopmentUser', value: userId, url: SETTINGS }]);
  const page = await context.newPage();
  await page.goto(APP + path);
  return page;
}

/** 設定画面の左の項目を開く。前の画面を操作しないよう、切り替わるまで待つ。 */
async function openSection(page: Page, name: string) {
  await page.getByRole('navigation', { name: '設定' }).getByRole('link', { name, exact: true }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`データビュアー - ${name}`);
}

async function save(page: Page) {
  await page.getByRole('button', { name: '保存', exact: true }).click();
  await expect(page.getByText('保存しました')).toBeVisible();
  // 前の保存の通知が残っていることがあるため、保存できた状態も確かめる
  await expect(page.getByText('保存していない変更があります')).toHaveCount(0);
  await expect(page.getByRole('button', { name: '保存', exact: true })).toBeDisabled();
}

/** 「全体」で利用を許可する。閲覧は、フォルダーや画面ごとに許可するため、未設定に戻す。 */
async function allowUse(page: Page, ...groups: string[]) {
  await openSection(page, 'メニュー');
  await selectNode(page, '全体');
  for (const group of groups) {
    await page.getByLabel('追加するグループ').selectOption(group);
    await page.getByRole('button', { name: 'グループを追加' }).click();
    await clearView(page, group);
  }
  await save(page);
}

/** 追加した相手の閲覧を、「許可」から「拒否」を経て「未設定」に戻す。 */
async function clearView(page: Page, name: string) {
  await page.getByRole('button', { name: `${name}の閲覧：許可` }).click();
  await page.getByRole('button', { name: `${name}の閲覧：拒否` }).click();
}

/** ツリーの項目を選ぶ。 */
async function selectNode(page: Page, name: string) {
  await page.getByRole('list', { name: 'メニューの一覧' }).getByRole('link').filter({ has: page.getByText(name, { exact: true }) }).click();
}

/** 設定の区分（「権限」など）を開く。 */
async function openTab(page: Page, name: string) {
  await page.getByRole('navigation', { name: '設定の区分' }).getByRole('link', { name, exact: true }).click();
}

test('管理者がグループ、利用許可、メニュー、権限を画面だけで設定できる', async ({ browser }) => {
  const page = await openAs(browser, 'U1001');
  await page.getByRole('link', { name: /^設定/ }).click();

  await openSection(page, 'グループ');
  await page.getByRole('link', { name: 'グループを追加' }).click();
  await expect(page.getByRole('heading', { name: '新しいグループ' })).toBeVisible();
  await page.getByLabel('名前').fill('営業部');
  await page.getByRole('button', { name: 'ユーザーの指定' }).click();
  await page.getByLabel('ユーザー ID', { exact: true }).fill('U2001\nU2002');
  await page.getByRole('button', { name: '所属者を確認' }).click();
  await expect(page.getByRole('listitem').filter({ hasText: 'U2002' })).toBeVisible();
  await save(page);

  await allowUse(page, '営業部');
  await page.getByLabel('追加するユーザー ID').fill('U3001');
  await page.getByLabel('追加するユーザー ID').press('Enter');
  await clearView(page, 'U3001');
  await save(page);

  await page.getByRole('link', { name: '＋ フォルダー' }).click();
  await expect(page.getByRole('heading', { name: '新しいフォルダー' })).toBeVisible();
  await page.getByLabel('名前').fill('販売');
  await page.getByLabel('URL').fill('sales');
  await page.getByRole('radio', { name: 'カート' }).check({ force: true });
  await save(page);
  await page.getByRole('group', { name: '「販売」の下に追加' }).getByRole('link', { name: '＋ フォルダー' }).click();
  await expect(page.getByRole('heading', { name: '新しいフォルダー（「販売」の下）' })).toBeVisible();
  await page.getByLabel('名前').fill('受注');
  await page.getByLabel('URL').fill('受注');
  await save(page);

  await selectNode(page, '販売');
  await openTab(page, '権限');
  await expect(page.getByRole('heading', { name: '販売の権限' })).toBeVisible();
  await page.getByLabel('追加するグループ').selectOption('営業部');
  await page.getByRole('button', { name: 'グループを追加' }).click();
  await page.getByRole('button', { name: '営業部の閲覧：未設定' }).click();
  await save(page);

  await openSection(page, '権限の確認');
  await page.getByLabel('ユーザー ID', { exact: true }).fill('u3001');
  await page.getByLabel('ユーザー ID', { exact: true }).press('Enter');
  await expect(page.getByRole('row', { name: /^販売 見えない/ })).toBeVisible();
});

test('設定した人だけにメニューが見え、ほかの人には URL を開いても見えない', async ({ browser }) => {
  const member = await openAs(browser, 'U2001');
  await member.getByRole('link', { name: /^販売/ }).click();
  await member.getByRole('link', { name: /^受注/ }).click();
  await expect(member).toHaveTitle('受注|データビュアー');
  await member.reload();
  await expect(member.getByRole('navigation', { name: '現在の場所' })).toHaveText(/ホーム.*販売.*受注/);
  await expect(member.getByRole('link', { name: /^設定/ })).toHaveCount(0);

  const other = await openAs(browser, 'U3001');
  await expect(other.getByRole('heading', { name: '表示できるメニューがありません' })).toBeVisible();
  await other.goto(`${APP}/sales/受注`);
  await expect(other.getByRole('heading', { name: 'この画面を表示する権限がありません' })).toBeVisible();
  await expect(other.locator('body')).not.toContainText('受注');
  await other.goto(`${APP}/admin/groups`);
  await expect(other.getByRole('heading', { name: 'この画面を表示する権限がありません' })).toBeVisible();

  const outsider = await openAs(browser, 'U9001', '/sales');
  await expect(outsider.getByRole('heading', { name: 'このシステムを利用できません' })).toBeVisible();
});

test('利用許可から外すと、次の操作から利用できなくなる', async ({ browser }) => {
  const user = await openAs(browser, 'U3001');
  await expect(user.getByRole('heading', { name: '表示できるメニューがありません' })).toBeVisible();

  const admin = await openAs(browser, 'U1001', '/admin/access');
  await expect(admin).toHaveURL(`${APP}/admin/menus/all`);
  await admin.getByRole('button', { name: '「U3001」を外す' }).click();
  await save(admin);

  await user.reload();
  await expect(user.getByRole('heading', { name: 'このシステムを利用できません' })).toBeVisible();

  await openSection(admin, '履歴と記録');
  await admin.getByRole('link', { name: '拒否したアクセス' }).click();
  await expect(admin.getByRole('cell', { name: 'U3001' }).first()).toBeVisible();
});

test('以前の版に戻すと、メニューが元に戻る', async ({ browser }) => {
  const admin = await openAs(browser, 'U1001', '/admin/menus');
  await expect(admin.getByRole('heading', { name: '販売' })).toBeVisible();
  await admin.getByLabel('名前').fill('営業');
  await save(admin);

  await openSection(admin, '履歴と記録');
  await admin.getByRole('button', { name: '「販売」の第 1 版の変更前後を見る' }).click();
  await admin.getByRole('button', { name: 'この変更後の内容に戻す' }).click();
  await expect(admin.getByText('元に戻しました')).toBeVisible();

  const member = await openAs(browser, 'U2001');
  await expect(member.getByRole('link', { name: /^販売/ })).toBeVisible();
});

test('ダイアログを Esc で閉じると、開いたボタンに戻り、何も消えない', async ({ browser }) => {
  const page = await openAs(browser, 'U1001', '/admin/groups');
  const remove = page.getByRole('button', { name: '削除', exact: true });
  await remove.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');

  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(remove).toBeFocused();
  await expect(page.getByRole('heading', { name: '営業部' })).toBeVisible();
});

test('SQL の入力欄に入力でき、保存すると残る', async ({ browser }) => {
  const page = await openAs(browser, 'U1001', '/admin/connections/new');
  await page.getByLabel('名前').fill('人事DB');
  await page.getByLabel('サーバー', { exact: true }).fill('hr-db.example');
  await page.getByLabel('データベース').fill('hr');
  await page.getByLabel('参照用のユーザー名').fill('viewer_read');
  await page.getByLabel('参照用のパスワード').fill('dummy');
  await save(page);

  await openSection(page, 'グループ');
  await page.getByRole('button', { name: 'SQL（一覧）' }).click();
  await page.getByLabel('接続', { exact: true }).selectOption('人事DB');
  await page.getByRole('textbox', { name: 'SQL' }).pressSequentially('SELECT USER_ID FROM EMPLOYEES');
  await save(page);
  await page.reload();
  await expect(page.getByRole('textbox', { name: 'SQL' })).toHaveText('SELECT USER_ID FROM EMPLOYEES');
});

test('保存中に打った文字で、保存した内容と表示が食い違わない', async ({ browser }) => {
  const page = await openAs(browser, 'U1001', '/admin/system');
  await page.route('**/api/admin/settings/**', async (route) => {
    if (route.request().method() === 'PUT') {
      await new Promise((resolve) => setTimeout(resolve, 800));
    }
    await route.continue();
  });
  const name = page.getByLabel('システム名');
  await name.fill('一回目');
  await name.press('Enter');
  await expect(page.getByRole('button', { name: '保存中…' })).toBeVisible();
  await page.keyboard.type('と追記');

  await expect(page.getByText('保存しました')).toBeVisible();
  await expect(name).toHaveValue('一回目');
  await expect(name).toBeFocused();
  await page.keyboard.type('の続き');
  await expect(name).toHaveValue('一回目の続き');
});
