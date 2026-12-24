import { expect, test, type Browser, type Locator, type Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { SEARCH } from '../playwright.config';
import { DATABASE, ORDER_COUNT, READER, TOKYO_COUNT } from '../externalDatabase.mjs';

const APP = `${SEARCH}/DataViewer`;
/** 管理者が設定する検索画面の URL。アプリはサブフォルダー「/DataViewer」に置いている。 */
const SCREEN_URL = '/sales/orders';

// 前のテストで作った設定を、次のテストで使う
test.describe.configure({ mode: 'serial' });
test.skip(!process.env.DOCKER_HOST, 'DOCKER_HOST が未設定のため、実物の DB を使う検索のテストは未実施です（README を参照）。');

test.afterEach(async ({ browser }) => {
  await Promise.all(browser.contexts().map((x) => x.close()));
});

/** 指定した人で画面を開く。 */
async function openAs(browser: Browser, userId: string, path = '/'): Promise<Page> {
  const context = await browser.newContext({ locale: 'ja-JP', viewport: { width: 1440, height: 900 }, acceptDownloads: true });
  await context.addCookies([{ name: 'DataViewer.DevelopmentUser', value: userId, url: SEARCH }]);
  const page = await context.newPage();
  await page.goto(APP + path);
  return page;
}

async function openSection(page: Page, name: string) {
  await page.getByRole('navigation', { name: '設定' }).getByRole('link', { name, exact: true }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`データビュアー - ${name}`);
}

async function save(page: Page) {
  await page.getByRole('button', { name: '保存', exact: true }).click();
  await expect(page.getByText('保存しました')).toBeVisible();
  await expect(page.getByText('保存していない変更があります')).toHaveCount(0);
  await expect(page.getByRole('button', { name: '保存', exact: true })).toBeDisabled();
}

async function addGroup(page: Page, name: string, userIds: string[]) {
  await openSection(page, 'グループ');
  await page.getByRole('link', { name: 'グループを追加' }).click();
  await expect(page.getByRole('heading', { name: '新しいグループ' })).toBeVisible();
  await page.getByLabel('名前', { exact: true }).fill(name);
  await page.getByRole('button', { name: 'ユーザーの指定' }).click();
  await page.getByLabel('ユーザー ID', { exact: true }).fill(userIds.join('\n'));
  await save(page);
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

/** 権限の対象を開き、グループに閲覧を許可する。 */
async function allowView(page: Page, target: string, group: string) {
  await openSection(page, 'メニュー');
  await selectNode(page, target);
  await openTab(page, '権限');
  await expect(page.getByRole('heading', { name: `${target}の権限` })).toBeVisible();
  await page.getByLabel('追加するグループ').selectOption(group);
  await page.getByRole('button', { name: 'グループを追加' }).click();
  await page.getByRole('button', { name: `${group}の閲覧：未設定` }).click();
  await save(page);
}

/** SQL の入力欄は、読み込みが終わってから入力する。入った内容も確かめる。 */
async function typeSql(editor: Locator, sql: string) {
  await expect(async () => {
    await editor.click();
    await editor.press('ControlOrMeta+a');
    await editor.pressSequentially(sql);
    await expect(editor).toHaveText(sql, { timeout: 1_000 });
  }).toPass();
}

const grid = (page: Page) => page.getByRole('grid', { name: '受注一覧の検索結果' });
const row = (page: Page, index: number) => grid(page).locator(`[role="row"][aria-rowindex="${index}"]`);
const totalText = (count: number) => `${count.toLocaleString()} 件`;

/** 最後の条件の行に、項目と値を入れる。 */
async function addCondition(page: Page, column: string, value: string) {
  await page.getByRole('button', { name: '条件を追加' }).last().click();
  await page.getByLabel('項目').last().selectOption({ label: column });
  await page.getByLabel('値').last().fill(value);
}

async function search(page: Page) {
  await page.getByRole('button', { name: '検索', exact: true }).click();
}

test('管理者が接続から検索画面とメニューまでを画面だけで作り、利用者が検索できる', async ({ browser }) => {
  test.setTimeout(90_000);
  const page = await openAs(browser, 'U1001', '/admin/connections/new');
  await page.getByLabel('名前', { exact: true }).fill('販売DB');
  await page.getByLabel('種類').selectOption('postgreSql');
  await page.getByLabel('サーバー', { exact: true }).fill('127.0.0.1');
  await page.getByLabel('ポート').fill(process.env.E2E_POSTGRES_PORT!);
  await page.getByLabel('データベース').fill(DATABASE);
  await page.getByLabel('参照用のユーザー名').fill(READER.userName);
  await page.getByLabel('参照用のパスワード').fill(READER.password);
  await save(page);

  await openSection(page, 'メニュー');
  await page.getByRole('link', { name: '＋ フォルダー' }).click();
  await page.getByLabel('名前', { exact: true }).fill('販売');
  await page.getByLabel('URL', { exact: true }).fill('sales');
  await save(page);
  await page.getByRole('group', { name: '「販売」の下に追加' }).getByRole('link', { name: '＋ 検索画面' }).click();
  await expect(page.getByRole('heading', { name: '新しい検索画面（「販売」の下）' })).toBeVisible();
  await page.getByLabel('名前', { exact: true }).fill('受注一覧');
  await page.getByLabel('URL', { exact: true }).fill('orders');
  await page.getByLabel('接続', { exact: true }).selectOption('販売DB');
  await page.getByRole('radio', { name: 'SQL を書く' }).check();
  await typeSql(page.getByRole('textbox', { name: 'SQL', exact: true }), 'SELECT * FROM orders');
  await page.getByRole('region', { name: '試し実行' }).getByRole('button', { name: '試し実行' }).click();
  await expect(page.getByText('増える列：order_no、order_date、customer、area、amount、note')).toBeVisible();
  await page.getByRole('button', { name: '列に反映' }).click();
  const key = page.getByRole('group', { name: /行を一意にする列/ }).getByRole('checkbox', { name: 'order_no' });
  if (!(await key.isChecked())) await key.check();

  await page.getByRole('tab', { name: '列', exact: true }).click();
  for (const [name, label] of [['order_no', '受注番号'], ['order_date', '受注日'], ['customer', '得意先'], ['area', '地域'], ['amount', '金額'], ['note', '備考']]) {
    await page.getByLabel(`${name}の表示名`).fill(label);
  }
  await page.getByRole('tab', { name: '一覧とガント', exact: true }).click();
  await page.getByRole('checkbox', { name: '開いたときに検索する' }).check();
  await save(page);

  await addGroup(page, '営業部', ['U2001', 'U2002', 'U4001']);
  await addGroup(page, '派遣社員', ['U4001']);

  await allowUse(page, '営業部');
  // フォルダーの権限は、中の検索画面に引き継がれる
  await allowView(page, '販売', '営業部');

  const member = await openAs(browser, 'U2001');
  await member.getByRole('link', { name: /^販売/ }).click();
  await member.getByRole('link', { name: /^受注一覧/ }).click();
  await expect(member).toHaveURL(APP + encodeURI(SCREEN_URL));
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();
  await expect(row(member, 2)).toContainText('N000001');

  await addCondition(member, '地域', '東京');
  await search(member);
  await expect(member.getByText(totalText(TOKYO_COUNT))).toBeVisible();
  await expect(row(member, 2)).toContainText('N000004');
});

test('10万行を最後までスクロールし、並べ替えても行が抜けない', async ({ browser }) => {
  test.setTimeout(120_000);
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  const firstRows = page.waitForRequest((x) => x.url().endsWith('/rows'));
  await expect(page.getByText(totalText(ORDER_COUNT))).toBeVisible();
  const rowsUrl = (await firstRows).url();

  // 画面：最後の行まで移動すると、最後の行が出る
  await row(page, 2).getByRole('gridcell').first().click();
  await page.keyboard.press('Control+End');
  await expect(row(page, ORDER_COUNT + 1)).toContainText('N100000');

  // 画面：金額で並べ替えても、件数と最後の行の位置は変わらない
  await grid(page).getByRole('columnheader', { name: /^金額/ }).click();
  await expect(grid(page).getByRole('columnheader', { name: /^金額/ })).toHaveAttribute('aria-sort', 'ascending');
  await page.keyboard.press('Control+End');
  await expect(row(page, ORDER_COUNT + 1)).toBeVisible();
  // 空の金額は最後に並ぶ。空の行の中では、行を一意にする列の順になる
  await expect(row(page, ORDER_COUNT + 1)).toContainText('N100000');

  // サーバー：同じ値と空を多く含む列で並べても、続きを順に取ると全行がちょうど 1 回ずつ出る
  const { csrfToken } = await (await page.request.get(`${APP}/api/session`)).json();
  for (const sort of [[{ column: 'amount', direction: 'desc' }], [{ column: 'customer', direction: 'asc' }, { column: 'area', direction: 'desc' }]]) {
    const seen = new Set<string>();
    let after: string | null = null;
    let offset = 0;
    for (;;) {
      const response = await page.request.post(rowsUrl, {
        headers: { 'X-CSRF-TOKEN': csrfToken },
        data: { filter: null, sort, columns: ['order_no'], offset, limit: 1000, after },
      });
      expect(response.ok()).toBe(true);
      const body = (await response.json()) as { rows: string[][]; nextAfter: string | null; hasMore: boolean };
      for (const [orderNo] of body.rows) seen.add(orderNo!);
      offset += body.rows.length;
      after = body.nextAfter;
      if (!body.hasMore) break;
    }
    expect(offset).toBe(ORDER_COUNT);
    expect(seen.size).toBe(ORDER_COUNT);
  }
});

test('検索を押してから最初の行が出るまで、DBの時間を除いて1秒以内', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(page.getByText(totalText(ORDER_COUNT))).toBeVisible();
  // 1 行だけに当てはまる条件にし、前の結果の行と区別する
  await addCondition(page, '備考', '備考99999');

  const rows = page.waitForResponse((x) => x.url().endsWith('/rows'));
  const startedAt = Date.now();
  await search(page);
  await expect(row(page, 2)).toContainText('N099999');
  const elapsed = Date.now() - startedAt;

  const timing = (await rows).headers()['server-timing'] ?? '';
  const database = Number(/db;dur=(\d+)/.exec(timing)?.[1]);
  expect(database, timing).not.toBeNaN();
  console.log(`最初の行まで ${elapsed} ミリ秒（DB ${database} ミリ秒、アプリ ${elapsed - database} ミリ秒）`);
  expect(elapsed - database).toBeLessThan(1_000);
});

test('条件を保存し、書き出し、別の利用者が取り込める', async ({ browser }, testInfo) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await addCondition(page, '地域', '東京');
  await search(page);
  await expect(page.getByText(totalText(TOKYO_COUNT))).toBeVisible();

  await page.getByRole('button', { name: '条件を保存' }).click();
  const dialog = page.getByRole('dialog', { name: '検索条件を保存' });
  await dialog.getByLabel('名前', { exact: true }).fill('東京の受注');
  const download = page.waitForEvent('download');
  await dialog.getByRole('button', { name: 'ファイルに書き出す' }).click();
  const file = testInfo.outputPath('filter.json');
  await (await download).saveAs(file);
  await dialog.getByRole('button', { name: '保存', exact: true }).click();
  await expect(dialog).toHaveCount(0);
  expect(readFileSync(file, 'utf8')).toContain('東京');

  // 保存した本人は、名前から呼び出せる
  await page.reload();
  await page.getByRole('button', { name: '条件を呼び出す' }).click();
  await expect(page.getByRole('dialog', { name: '検索条件を呼び出す' }).getByText('東京の受注')).toBeVisible();

  // 別の人は、ファイルから取り込む
  const other = await openAs(browser, 'U2002', SCREEN_URL);
  await expect(other.getByText(totalText(ORDER_COUNT))).toBeVisible();
  await other.getByRole('button', { name: '条件を呼び出す' }).click();
  const load = other.getByRole('dialog', { name: '検索条件を呼び出す' });
  await expect(load.getByText('東京の受注')).toHaveCount(0);
  await load.getByLabel('ファイルから取り込む').setInputFiles(file);
  await expect(load).toHaveCount(0);
  await search(other);
  await expect(other.getByText(totalText(TOKYO_COUNT))).toBeVisible();
});

test('列の調整が、開き直しても残る', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(grid(page).getByRole('columnheader', { name: /^備考/ })).toBeVisible();

  const saved = page.waitForResponse((x) => x.url().endsWith('/layouts/current') && x.request().method() === 'PUT');
  await page.getByRole('button', { name: '列', exact: true }).click();
  const menu = page.getByRole('dialog', { name: '列の表示設定' });
  await menu.getByRole('checkbox', { name: '備考' }).uncheck();
  await menu.getByRole('button', { name: '「金額」を上へ' }).click();
  await page.keyboard.press('Escape');
  expect((await saved).ok()).toBe(true);

  await page.reload();
  await expect(grid(page).getByRole('columnheader', { name: /^受注番号/ })).toBeVisible();
  await expect(grid(page).getByRole('columnheader', { name: /^備考/ })).toHaveCount(0);
  const headers = await grid(page).getByRole('columnheader').allTextContents();
  expect(headers.findIndex((x) => x.startsWith('金額'))).toBeLessThan(headers.findIndex((x) => x.startsWith('地域')));
});

test('派遣社員には、隠した列と範囲外の行が見えない', async ({ browser }) => {
  const admin = await openAs(browser, 'U1001', '/admin/menus');
  await selectNode(admin, '受注一覧');
  await admin.getByRole('tab', { name: '列と行の制限' }).click();
  await admin.getByLabel('制限を加えるグループ').selectOption('派遣社員');
  await admin.getByRole('button', { name: '制限を追加' }).click();
  const restriction = admin.getByRole('group', { name: '派遣社員の制限' });
  await restriction.getByRole('group', { name: /見せない列/ }).getByRole('checkbox', { name: '金額' }).check();
  await typeSql(restriction.getByRole('textbox', { name: '見られる行の条件' }), "area = '東京'");
  await save(admin);

  const temp = await openAs(browser, 'U4001', SCREEN_URL);
  const screenResponse = temp.waitForResponse((x) => /\/api\/screens\/[^/]+$/.test(x.url()));
  await temp.reload();
  await expect(temp.getByText(totalText(TOKYO_COUNT))).toBeVisible();
  expect(await (await screenResponse).text()).not.toContain('amount');
  await expect(grid(temp).getByRole('columnheader', { name: /^金額/ })).toHaveCount(0);
  await expect(grid(temp)).not.toContainText('大阪');
  await temp.getByRole('button', { name: '条件を追加' }).click();
  await expect(temp.getByLabel('項目').locator('option', { hasText: '金額' })).toHaveCount(0);

  // 制限のない人には、これまでどおり見える
  const member = await openAs(browser, 'U2002', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();
  await expect(grid(member).getByRole('columnheader', { name: /^金額/ })).toBeVisible();
});

test('サブフォルダーに置いても検索画面を直接開ける', async ({ browser }) => {
  // U2001 は前のテストで並べ替えを変え、それが残っているため、別の人で開く
  const page = await openAs(browser, 'U2002', SCREEN_URL);
  await expect(page).toHaveTitle(/受注一覧/);
  await expect(page.getByText(totalText(ORDER_COUNT))).toBeVisible();
  await page.reload();
  await expect(page.getByRole('navigation', { name: '現在の場所' })).toHaveText(/ホーム.*受注一覧/);
  await expect(row(page, 2)).toContainText('N000001');
});
