import { expect, test, type Browser, type Locator, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { OUTPUT } from '../playwright.config';
import { DATABASE, ORDER_COUNT, query, READER } from '../externalDatabase.mjs';

const APP = `${OUTPUT}/DataViewer`;
const SCREEN_URL = '/sales/orders';
const FORMULA_URL = '/sales/formula';
/** 200 万行。Excel の上限を超え、出力に時間がかかる。 */
const LARGE_URL = '/sales/large';
const LARGE_COUNT = ORDER_COUNT * 20;

// 前のテストで作った設定を、次のテストで使う
test.describe.configure({ mode: 'serial' });
test.skip(!process.env.DOCKER_HOST, 'DOCKER_HOST が未設定のため、実物の DB を使う出力のテストは未実施です（README を参照）。');

test.afterEach(async ({ browser }) => {
  await Promise.all(browser.contexts().map((x) => x.close()));
});

async function openAs(browser: Browser, userId: string, path = '/'): Promise<Page> {
  const context = await browser.newContext({ locale: 'ja-JP', viewport: { width: 1440, height: 900 }, acceptDownloads: true });
  await context.addCookies([{ name: 'DataViewer.DevelopmentUser', value: userId, url: OUTPUT }]);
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
}

async function typeSql(editor: Locator, sql: string) {
  await expect(async () => {
    await editor.click();
    await editor.press('ControlOrMeta+a');
    await editor.pressSequentially(sql);
    await expect(editor).toHaveText(sql, { timeout: 1_000 });
  }).toPass();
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

/** SQL を書く検索画面を作る。 */
async function addScreen(page: Page, name: string, url: string, sql: string, keys: string[], labels: string[][]) {
  await openSection(page, 'メニュー');
  await page.getByRole('link', { name: '＋ 検索画面' }).click();
  // 前の検索画面の内容が消えてから入力する
  await expect(page.getByRole('heading', { name: '新しい検索画面' })).toBeVisible();
  await page.getByLabel('名前', { exact: true }).fill(name);
  await page.getByLabel('URL', { exact: true }).fill(url);
  await page.getByLabel('接続', { exact: true }).selectOption('販売DB');
  await page.getByRole('radio', { name: 'SQL を書く' }).check();
  await typeSql(page.getByRole('textbox', { name: 'SQL', exact: true }), sql);
  await page.getByRole('region', { name: '試し実行' }).getByRole('button', { name: '試し実行' }).click();
  await page.getByRole('button', { name: '列に反映' }).click();
  for (const key of keys) {
    const box = page.getByRole('group', { name: /行を一意にする列/ }).getByRole('checkbox', { name: key, exact: true });
    if (!(await box.isChecked())) await box.check();
  }
  await page.getByRole('tab', { name: '列', exact: true }).click();
  for (const [column, label] of labels) {
    await page.getByLabel(`${column}の表示名`).fill(label!);
  }
  await page.getByRole('tab', { name: '一覧とガント', exact: true }).click();
  await page.getByRole('checkbox', { name: '開いたときに検索する' }).check();
  await save(page);
}

/** 検索画面の権限で、グループに許可を与える（欄を 1 回押すと「許可」）。 */
async function allow(page: Page, target: string, group: string, rights: string[]) {
  await openSection(page, 'メニュー');
  await selectNode(page, target);
  await openTab(page, '権限');
  await expect(page.getByRole('heading', { name: `${target}の権限` })).toBeVisible();
  await page.getByLabel('追加するグループ').selectOption(group);
  await page.getByRole('button', { name: 'グループを追加' }).click();
  for (const right of rights) {
    await page.getByRole('button', { name: `${group}の${right}：未設定` }).click();
  }
  await save(page);
}

const totalText = (count: number) => `${count.toLocaleString()} 件`;

async function openExport(page: Page, item: 'Excel で出力' | 'CSV で出力') {
  await page.getByRole('button', { name: '出力', exact: true }).click();
  await page.getByRole('menuitem', { name: item }).click();
  return page.getByRole('dialog', { name: '出力' });
}

/** 出力のダイアログで「出力」を押し、受け取ったファイルの中身を返す。 */
async function download(page: Page, dialog: Locator): Promise<Buffer> {
  const downloading = page.waitForEvent('download', { timeout: 120_000 });
  await dialog.getByRole('button', { name: '出力', exact: true }).click();
  const file = await downloading;
  return readFileSync((await file.path())!);
}

test('管理者が出力と印刷を許可し、利用者が10万行をExcelで出力できる', async ({ browser }, testInfo) => {
  test.setTimeout(240_000);
  const admin = await openAs(browser, 'U1001', '/admin/connections/new');
  await admin.getByLabel('名前', { exact: true }).fill('販売DB');
  await admin.getByLabel('種類').selectOption('postgreSql');
  await admin.getByLabel('サーバー', { exact: true }).fill('127.0.0.1');
  await admin.getByLabel('ポート').fill(process.env.E2E_POSTGRES_PORT!);
  await admin.getByLabel('データベース').fill(DATABASE);
  await admin.getByLabel('参照用のユーザー名').fill(READER.userName);
  await admin.getByLabel('参照用のパスワード').fill(READER.password);
  await save(admin);

  const labels = [['order_no', '受注番号'], ['order_date', '受注日'], ['customer', '得意先'], ['area', '地域'], ['amount', '金額'], ['note', '備考']];
  await addScreen(admin, '受注一覧', SCREEN_URL, 'SELECT * FROM orders', ['order_no'], labels);
  await addScreen(admin, '数式の確認', FORMULA_URL, "SELECT order_no, '=' || customer AS memo FROM orders WHERE order_no <= 'N000003'", ['order_no'],
    [['order_no', '受注番号'], ['memo', 'メモ']]);
  await addScreen(admin, '大きな一覧', LARGE_URL, 'SELECT o.order_no, o.customer, g.n FROM orders o CROSS JOIN generate_series(1, 20) AS g(n)', ['order_no', 'n'],
    [['order_no', '受注番号'], ['customer', '得意先'], ['n', '枝番']]);
  await addGroup(admin, '営業部', ['U2001']);
  await addGroup(admin, '閲覧のみ', ['U3001']);
  await allowUse(admin, '営業部', '閲覧のみ');
  await allow(admin, '受注一覧', '営業部', ['閲覧', '出力', '印刷']);
  await allow(admin, '受注一覧', '閲覧のみ', ['閲覧']);
  await allow(admin, '数式の確認', '営業部', ['閲覧', '出力']);
  await allow(admin, '大きな一覧', '営業部', ['閲覧', '出力']);

  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();
  const dialog = await openExport(member, 'Excel で出力');
  await expect(dialog.getByText(`検索結果の全件（${totalText(ORDER_COUNT)}）を出力します。`)).toBeVisible();
  const started = Date.now();
  const bytes = await download(member, dialog);
  testInfo.annotations.push({ type: '10万行の Excel の出力時間', description: `${Date.now() - started}ms` });

  await expect(member.getByText(`${ORDER_COUNT.toLocaleString()} 件のファイルのダウンロードを始めました。届かないときは、もう一度出力してください。`)).toBeVisible();
  const path = testInfo.outputPath('orders.xlsx');
  writeFileSync(path, bytes);
  const sheet = execFileSync('unzip', ['-p', path, 'xl/worksheets/sheet1.xml'], { maxBuffer: 512 * 1024 * 1024 }).toString('utf8');
  expect(sheet.match(/<row /g)).toHaveLength(ORDER_COUNT + 1);
  expect(sheet).toContain('>受注番号<');
  // 並び順はキーの順。1 行目と最後の行
  expect(sheet.indexOf('>N000001<')).toBeLessThan(sheet.indexOf('>N000002<'));
  expect(sheet).toContain('>N100000<');
});

test('CSVをShift_JISで出力すると表計算ソフトで読める文字になる', async ({ browser }) => {
  test.setTimeout(120_000);
  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();

  const dialog = await openExport(member, 'CSV で出力');
  await dialog.getByRole('radio', { name: 'Shift_JIS' }).check();
  const bytes = await download(member, dialog);

  // BOM はなく、Shift_JIS で読める
  expect(bytes[0]).not.toBe(0xef);
  const text = new TextDecoder('shift_jis').decode(bytes);
  const lines = text.split('\r\n');
  expect(lines[0]).toBe('受注番号,受注日,得意先,地域,金額,備考');
  expect(lines).toHaveLength(ORDER_COUNT + 2);
  expect(text).toContain('髙橋商店');
  expect(lines[1]).toMatch(/^N000001,\d{4}\/\d\d\/\d\d,/);
});

test('数式対策を選ぶと=で始まる値に引用符が付く', async ({ browser }) => {
  const admin = await openAs(browser, 'U1001', '/admin/system');
  await admin.getByRole('checkbox', { name: /数式として動かないようにする/ }).check();
  await save(admin);

  const member = await openAs(browser, 'U2001', FORMULA_URL);
  await expect(member.getByText(totalText(3))).toBeVisible();
  const dialog = await openExport(member, 'CSV で出力');
  const bytes = await download(member, dialog);
  // 既定は UTF-8（BOM 付き）。TextDecoder は BOM を読み飛ばすので、バイトで確かめる
  expect([...bytes.subarray(0, 3)]).toEqual([0xef, 0xbb, 0xbf]);
  const text = new TextDecoder('utf-8').decode(bytes);

  // 1〜3 行目の得意先は 髙橋商店・山田製作所・Acme（i % 5 の順）
  expect(text.split('\r\n').slice(0, 4)).toEqual(['受注番号,メモ', "N000001,'=髙橋商店", "N000002,'=山田製作所", "N000003,'=Acme"]);
});

/** 出力用のサーバー（dotnet）の RSS（MB）。Mac には /proc がないため ps で読む。 */
function serverRss(): number {
  const pid = execFileSync('lsof', ['-ti', `tcp:${new URL(OUTPUT).port}`, '-sTCP:LISTEN']).toString().trim().split('\n')[0]!;
  return Number(execFileSync('ps', ['-o', 'rss=', '-p', pid]).toString().trim()) / 1024;
}

test('10万行×6列のExcelとCSVの出力で、サーバーのメモリの増加が200MB未満', async ({ browser }, testInfo) => {
  test.setTimeout(240_000);
  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();
  const results: Record<string, number>[] = [];
  for (const item of ['Excel で出力', 'CSV で出力'] as const) {
    const before = serverRss();
    let peak = before;
    const sampler = setInterval(() => (peak = Math.max(peak, serverRss())), 100);
    const started = Date.now();
    const dialog = await openExport(member, item);
    const bytes = await download(member, dialog);
    const elapsed = Date.now() - started;
    clearInterval(sampler);
    await expect(member.getByRole('dialog', { name: '出力' })).toHaveCount(0);
    results.push({ [item]: 1, elapsedMs: elapsed, sizeMB: Math.round(bytes.length / 1e5) / 10, beforeMB: Math.round(before), peakMB: Math.round(peak), grownMB: Math.round(peak - before) });
  }
  const text = JSON.stringify(results);
  console.log(text);
  testInfo.annotations.push({ type: '出力の性能', description: text });
  for (const x of results) expect(x.grownMB).toBeLessThan(200);
});

test('Excelの上限を超える件数はCSVになり、出力中に取り消すとDB側の問い合わせも止まる', async ({ browser }) => {
  test.setTimeout(120_000);
  const running = () =>
    query(`SELECT COUNT(*) FROM pg_stat_activity WHERE usename = '${READER.userName}' AND state = 'active' AND query LIKE '%generate_series%' AND query NOT LIKE '%COUNT(%'`);
  const member = await openAs(browser, 'U2001', LARGE_URL);
  await expect(member.getByText(totalText(LARGE_COUNT))).toBeVisible();
  const dialog = await openExport(member, 'Excel で出力');
  await expect(dialog.getByRole('radio', { name: 'Excel' })).toBeDisabled();
  await expect(dialog.getByRole('radio', { name: 'CSV' })).toBeChecked();

  await dialog.getByRole('button', { name: '出力', exact: true }).click();
  await expect(dialog.getByText('出力しています…')).toBeVisible();
  await expect.poll(running).toBe('1');
  await dialog.getByRole('button', { name: '取り消し' }).click();

  await expect(dialog.getByRole('button', { name: '出力', exact: true })).toBeEnabled();
  await expect.poll(running, { timeout: 10_000 }).toBe('0');
  await expect(member.getByText(/ダウンロードを始めました/)).toHaveCount(0);
});

test('出力の権限がない人には出力のボタンがなくAPIも断る', async ({ browser }) => {
  const viewer = await openAs(browser, 'U3001', SCREEN_URL);
  const screenResponse = viewer.waitForResponse((x) => /\/api\/screens\/[^/]+$/.test(x.url()));
  await viewer.reload();
  const screen = (await (await screenResponse).json()) as { id: string; rights: string[] };
  await expect(viewer.getByText(totalText(ORDER_COUNT))).toBeVisible();

  expect(screen.rights).toEqual(['view']);
  await expect(viewer.getByRole('button', { name: '出力', exact: true })).toHaveCount(0);
  await expect(viewer.getByRole('button', { name: '印刷', exact: true })).toHaveCount(0);
  const status = await viewer.evaluate(async (id) => {
    const session = (await (await fetch('api/session')).json()) as { csrfToken: string };
    const response = await fetch(`api/screens/${id}/exports`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': session.csrfToken },
      body: JSON.stringify({ columns: ['order_no'], format: 'csv', encoding: 'utf8Bom' }),
    });
    return response.status;
  }, screen.id);
  expect(status).toBe(403);
});

test('印刷の上限を超える件数では印刷画面を開けない', async ({ browser }) => {
  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();

  await member.getByRole('button', { name: '印刷', exact: true }).click();
  const dialog = member.getByRole('dialog', { name: '印刷設定' });

  await expect(dialog.getByText('印刷の上限（5,000 行）を超えています。条件を絞ってください。')).toBeVisible();
  await expect(dialog.getByRole('button', { name: '印刷画面を開く' })).toBeDisabled();
});

test('印刷設定から印刷専用画面を開き、見出しと条件と行が出る', async ({ browser }, testInfo) => {
  test.setTimeout(60_000);
  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(member.getByText(totalText(ORDER_COUNT))).toBeVisible();
  await member.getByRole('button', { name: '条件を追加' }).last().click();
  await member.getByLabel('項目').last().selectOption({ label: '受注番号' });
  await member.getByLabel('比較').last().selectOption({ label: 'で始まる' });
  await member.getByLabel('値').last().fill('N00001');
  await member.getByRole('button', { name: '検索', exact: true }).click();
  await expect(member.getByText(totalText(10))).toBeVisible();

  await member.getByRole('button', { name: '印刷', exact: true }).click();
  const dialog = member.getByRole('dialog', { name: '印刷設定' });
  await dialog.getByRole('radio', { name: 'A4 縦' }).check();
  await dialog.getByRole('radio', { name: 'そのまま' }).check();
  const opening = member.context().waitForEvent('page');
  await dialog.getByRole('button', { name: '印刷画面を開く' }).click();
  const print = await opening;
  await print.waitForLoadState();

  await expect(print).toHaveURL(/\/DataViewer\/print\/[0-9a-f]+$/);
  const tables = print.getByRole('table');
  // 6 列 × 120px は A4 縦（718px）に入らないため、2 つに分ける
  await expect(tables).toHaveCount(2);
  const first = tables.first();
  await expect(first).toContainText('データビュアー - 受注一覧');
  await expect(first).toContainText('Confidential');
  await expect(first).toContainText('条件：受注番号 が N00001 で始まる');
  await expect(first).toContainText(/出力日時：\d{4}\/\d\d\/\d\d \d\d:\d\d/);
  await expect(first.locator('tbody tr')).toHaveCount(10);
  await expect(first.locator('tbody tr').first()).toContainText('N000010');
  expect((await print.locator('style').allTextContents()).join('')).toContain('@page { size: A4 portrait; margin: 10mm;');

  // ブラウザーの印刷と同じ描き方で PDF にし、見た目を残す
  await print.emulateMedia({ media: 'print' });
  await print.screenshot({ path: testInfo.outputPath('print-a4-portrait.png'), fullPage: true });
  await expect(print.getByRole('button', { name: '印刷' })).toBeHidden();
  const pdf = await print.pdf({ preferCSSPageSize: true });
  writeFileSync(testInfo.outputPath('print-a4-portrait.pdf'), pdf);
  // 列を分けた 2 つの表は、別のページになる
  expect(pdf.toString('latin1').match(/\/Type\s*\/Page[^s]/g)?.length).toBeGreaterThanOrEqual(2);
});
