import { expect, test, type Browser, type Locator, type Page } from '@playwright/test';
import { EDIT } from '../playwright.config';
import { DATABASE, EDIT_COUNT, query, READER, WRITER } from '../externalDatabase.mjs';

const APP = `${EDIT}/DataViewer`;
const SCREEN_URL = '/sales/edit-orders';

// 前のテストで作った設定を、次のテストで使う
test.describe.configure({ mode: 'serial' });
test.skip(!process.env.DOCKER_HOST, 'DOCKER_HOST が未設定のため、実物の DB を使う編集のテストは未実施です（README を参照）。');

test.afterEach(async ({ browser }) => {
  await Promise.all(browser.contexts().map((x) => x.close()));
});

async function openAs(browser: Browser, userId: string, path = '/'): Promise<Page> {
  const context = await browser.newContext({ locale: 'ja-JP', viewport: { width: 1440, height: 900 } });
  await context.addCookies([{ name: 'DataViewer.DevelopmentUser', value: userId, url: EDIT }]);
  const page = await context.newPage();
  await page.goto(APP + path);
  return page;
}

async function openSection(page: Page, name: string) {
  await page.getByRole('navigation', { name: '設定' }).getByRole('link', { name, exact: true }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`データビュアー - ${name}`);
}

async function saveSettings(page: Page) {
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
  await saveSettings(page);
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
  await saveSettings(page);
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

const grid = (page: Page) => page.getByRole('grid', { name: '受注の編集の検索結果' });
/** 0 から数えた行の、0 から数えた列のセル。列は 受注番号・得意先・金額・担当・備考 の順。 */
const cell = (page: Page, row: number, column: number) =>
  grid(page).locator(`[role="row"][aria-rowindex="${row + 2}"] [role="gridcell"][aria-colindex="${column + 1}"]`);
const COLUMN = { orderNo: 0, customer: 1, amount: 2, owner: 3, note: 4 } as const;

/** 受注番号の行を探す。行の位置は受注番号の順。 */
async function rowOf(page: Page, orderNo: string): Promise<number> {
  const row = grid(page).locator('[role="row"]', { has: page.getByRole('gridcell', { name: orderNo, exact: true }) });
  return Number(await row.getAttribute('aria-rowindex')) - 2;
}

async function startEditing(page: Page) {
  await expect(cell(page, 0, 0)).toHaveText(/^E/);
  await page.getByRole('button', { name: '編集開始' }).click();
  await expect(page.getByText('編集中', { exact: true })).toBeVisible();
}

async function typeInto(page: Page, row: number, column: number, text: string) {
  await cell(page, row, column).dblclick();
  await page.keyboard.press('ControlOrMeta+a');
  await page.keyboard.type(text);
  await page.keyboard.press('Enter');
}

async function saveEdits(page: Page, rows: number) {
  await page.getByRole('button', { name: '保存', exact: true }).click();
  await expect(page.getByText(`保存しました（${rows} 行）`)).toBeVisible();
}

const valueOf = (orderNo: string, column: string) => query(`SELECT ${column} FROM edit_orders WHERE order_no = '${orderNo}'`);

test('管理者が編集を許可し、利用者がセルを変えて保存するとDBが変わる', async ({ browser }) => {
  test.setTimeout(150_000);
  const admin = await openAs(browser, 'U1001', '/admin/connections/new');
  await admin.getByLabel('名前', { exact: true }).fill('販売DB');
  await admin.getByLabel('種類').selectOption('postgreSql');
  await admin.getByLabel('サーバー', { exact: true }).fill('127.0.0.1');
  await admin.getByLabel('ポート').fill(process.env.E2E_POSTGRES_PORT!);
  await admin.getByLabel('データベース').fill(DATABASE);
  await admin.getByLabel('参照用のユーザー名').fill(READER.userName);
  await admin.getByLabel('参照用のパスワード').fill(READER.password);
  await admin.getByRole('checkbox', { name: '更新には別のアカウントを使う' }).check();
  await admin.getByLabel('更新用のユーザー名').fill(WRITER.userName);
  await admin.getByLabel('更新用のパスワード').fill(WRITER.password);
  await saveSettings(admin);

  await openSection(admin, 'メニュー');
  await admin.getByRole('link', { name: '＋ 検索画面' }).click();
  await admin.getByLabel('名前', { exact: true }).fill('受注の編集');
  await admin.getByLabel('URL', { exact: true }).fill(SCREEN_URL);
  await admin.getByLabel('接続', { exact: true }).selectOption('販売DB');
  await admin.getByRole('radio', { name: 'SQL を書く' }).check();
  await typeSql(admin.getByRole('textbox', { name: 'SQL', exact: true }), 'SELECT * FROM edit_orders');
  await admin.getByRole('region', { name: '試し実行' }).getByRole('button', { name: '試し実行' }).click();
  await admin.getByRole('button', { name: '列に反映' }).click();
  const key = admin.getByRole('group', { name: /行を一意にする列/ }).getByRole('checkbox', { name: 'order_no' });
  if (!(await key.isChecked())) await key.check();
  await admin.getByRole('tab', { name: '列', exact: true }).click();
  for (const [name, label] of [['order_no', '受注番号'], ['customer', '得意先'], ['amount', '金額'], ['owner', '担当'], ['note', '備考']]) {
    await admin.getByLabel(`${name}の表示名`).fill(label);
  }
  await admin.getByRole('tab', { name: '一覧とガント', exact: true }).click();
  await admin.getByRole('checkbox', { name: '開いたときに検索する' }).check();
  await admin.getByRole('tab', { name: '編集', exact: true }).click();
  await admin.getByRole('checkbox', { name: '一覧での編集を許可する' }).check();
  await admin.getByRole('checkbox', { name: '行の追加を許可する' }).check();
  await admin.getByRole('checkbox', { name: '行の削除を許可する' }).check();
  await admin.getByRole('button', { name: '判定する' }).click();
  const judged = admin.getByRole('region', { name: '判定の結果' });
  await expect(judged).toContainText('更新できます。更新先：public.edit_orders');
  await expect(judged).toContainText('UPDATE "public"."edit_orders" SET');
  await saveSettings(admin);

  await addGroup(admin, '営業部', ['U2001', 'U2002', 'U4001']);
  await addGroup(admin, '派遣社員', ['U4001']);
  await allowUse(admin, '営業部');
  await selectNode(admin, '受注の編集');
  await openTab(admin, '権限');
  await expect(admin.getByRole('heading', { name: '受注の編集の権限' })).toBeVisible();
  await admin.getByLabel('追加するグループ').selectOption('営業部');
  await admin.getByRole('button', { name: 'グループを追加' }).click();
  for (const right of ['閲覧', '編集', '行の追加', '行の削除']) {
    await admin.getByRole('button', { name: `営業部の${right}：未設定` }).click();
  }
  await saveSettings(admin);

  const member = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(member);
  await typeInto(member, await rowOf(member, 'E0001'), COLUMN.amount, '1234');
  await expect(cell(member, 0, COLUMN.amount)).toHaveClass(/grid-changed/);
  await saveEdits(member, 1);
  expect(valueOf('E0001', 'amount')).toBe('1234');
  // 変更の記録に残る
  const history = await openAs(browser, 'U1001', '/admin/history?tab=data');
  await expect(history.getByRole('cell', { name: '受注の編集' }).first()).toBeVisible();
});

test('日本語を1文字目から入力して確定できる', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);
  const row = await rowOf(page, 'E0002');
  await cell(page, row, COLUMN.customer).click();
  // 選んだだけの状態から、変換を始める
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Input.imeSetComposition', { text: 'やまだ', selectionStart: 3, selectionEnd: 3 });
  await expect(page.getByRole('textbox', { name: '得意先' })).toHaveClass(/grid-editor-open/);
  await expect(page.getByRole('textbox', { name: '得意先' })).toHaveValue('やまだ');
  // 変換中の Enter（IME が受け取る。ブラウザーには keyCode 229 の keydown が届く）では、セルの編集を確定しない
  await cdp.send('Input.dispatchKeyEvent', { type: 'rawKeyDown', key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 229 });
  await cdp.send('Input.dispatchKeyEvent', { type: 'keyUp', key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 229 });
  await expect(page.getByRole('textbox', { name: '得意先' })).toHaveClass(/grid-editor-open/);
  await expect(page.getByRole('textbox', { name: '得意先' })).toHaveValue('やまだ');
  await cdp.send('Input.insertText', { text: '山田' });
  await page.keyboard.press('Enter');
  await expect(cell(page, row, COLUMN.customer)).toHaveText('山田');
  await saveEdits(page, 1);
  expect(valueOf('E0002', 'customer')).toBe('山田');
});

test('二人が同じ行を変えると、後の人に競合のダイアログが出る', async ({ browser }) => {
  const first = await openAs(browser, 'U2001', SCREEN_URL);
  const second = await openAs(browser, 'U2002', SCREEN_URL);
  await startEditing(first);
  await startEditing(second);
  const row = await rowOf(first, 'E0003');
  await typeInto(first, row, COLUMN.amount, '310');
  await typeInto(second, row, COLUMN.amount, '320');
  await saveEdits(first, 1);

  await second.getByRole('button', { name: '保存', exact: true }).click();
  const dialog = second.getByRole('dialog', { name: 'ほかの人が先に変更していました' });
  await expect(dialog.getByRole('row', { name: /金額/ })).toHaveText(/金額\s*300\s*310\s*320/);
  expect(valueOf('E0003', 'amount')).toBe('310');
  await dialog.getByRole('radio', { name: '自分の値で上書きする' }).check();
  await dialog.getByRole('button', { name: 'この内容で保存' }).click();
  await expect(second.getByText('保存しました（1 行）')).toBeVisible();
  expect(valueOf('E0003', 'amount')).toBe('320');
});

test('途中で失敗すると何も保存されず、変更が残る', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);
  const ok = await rowOf(page, 'E0004');
  const ng = await rowOf(page, 'E0005');
  await typeInto(page, ok, COLUMN.amount, '444');
  // 0 以上の制約に反する
  await typeInto(page, ng, COLUMN.amount, '-5');
  await page.getByRole('button', { name: '保存', exact: true }).click();

  await expect(page.getByRole('alert')).toContainText('保存できなかった行があるため、すべて取り消しました。');
  await expect(page.getByRole('alert')).toContainText('問い合わせ番号');
  expect(valueOf('E0004', 'amount')).toBe('400');
  expect(valueOf('E0005', 'amount')).toBe('500');
  await expect(cell(page, ok, COLUMN.amount)).toHaveClass(/grid-changed/);
  await expect(grid(page).locator(`[role="row"][aria-rowindex="${ng + 2}"]`)).toHaveClass(/grid-row-invalid/);
});

test('行を追加・削除して保存すると、件数と一覧に反映される', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(page.getByText(`${EDIT_COUNT} 件`)).toBeVisible();
  await startEditing(page);
  await cell(page, await rowOf(page, 'E0006'), COLUMN.orderNo).click();
  await page.getByRole('button', { name: '行を削除' }).click();
  for (const [orderNo, customer] of [['E9001', '追加一'], ['E9002', '追加二']]) {
    await page.getByRole('button', { name: '行を追加' }).click();
    await page.keyboard.type(orderNo);
    await page.keyboard.press('Tab');
    await page.keyboard.type(customer);
    await page.keyboard.press('Enter');
  }
  await saveEdits(page, 3);

  await expect(page.getByText(`${EDIT_COUNT + 1} 件`)).toBeVisible();
  await expect(grid(page).getByRole('gridcell', { name: 'E9001', exact: true })).toBeVisible();
  await expect(grid(page).getByRole('gridcell', { name: 'E0006', exact: true })).toHaveCount(0);
  expect(query("SELECT string_agg(order_no, ',' ORDER BY order_no) FROM edit_orders WHERE order_no IN ('E0006', 'E9001', 'E9002')")).toBe('E9001,E9002');
});

test('派遣社員は、編集させない列と範囲の外の行を変えられない', async ({ browser }) => {
  const admin = await openAs(browser, 'U1001', '/admin/menus');
  await selectNode(admin, '受注の編集');
  await admin.getByRole('tab', { name: '列と行の制限' }).click();
  await admin.getByLabel('制限を加えるグループ').selectOption('派遣社員');
  await admin.getByRole('button', { name: '制限を追加' }).click();
  const restriction = admin.getByRole('group', { name: '派遣社員の制限' });
  await restriction.getByRole('group', { name: /編集させない列/ }).getByRole('checkbox', { name: '金額' }).check();
  await typeSql(restriction.getByRole('textbox', { name: '見られる行の条件' }), 'owner = :userId');
  await saveSettings(admin);

  const temp = await openAs(browser, 'U4001', SCREEN_URL);
  await startEditing(temp);
  await expect(grid(temp)).not.toContainText('U2001');
  const row = await rowOf(temp, 'E0007');
  // 編集させない列は、編集に入らず理由を読み上げる
  await cell(temp, row, COLUMN.amount).dblclick();
  await expect(temp.getByRole('textbox', { name: '金額' })).not.toHaveClass(/grid-editor-open/);
  await expect(temp.getByRole('status').filter({ hasText: 'この列は編集できません。' })).toBeAttached();

  // 見られる範囲の外へ出す変更は、保存できない
  await typeInto(temp, row, COLUMN.owner, 'U2001');
  await temp.getByRole('button', { name: '保存', exact: true }).click();
  await expect(temp.getByRole('alert')).toContainText('見られる範囲の外になる変更はできません。');
  expect(valueOf('E0007', 'owner')).toBe('U4001');

  // 範囲の中の変更は保存できる
  await temp.getByRole('button', { name: '元に戻す', exact: true }).click();
  await temp.getByRole('dialog').getByRole('button', { name: '元に戻す' }).click();
  await typeInto(temp, row, COLUMN.note, '派遣の備考');
  await saveEdits(temp, 1);
  expect(valueOf('E0007', 'note')).toBe('派遣の備考');
});

test('未保存のまま別の画面へ移ろうとすると確かめる', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);
  await typeInto(page, await rowOf(page, 'E0008'), COLUMN.note, '移動前');
  await page.getByRole('link', { name: 'ホーム' }).click();
  const dialog = page.getByRole('dialog', { name: '保存していない変更があります' });
  await dialog.getByRole('button', { name: '編集を続ける' }).click();
  await expect(page).toHaveURL(APP + SCREEN_URL);
  await expect(cell(page, await rowOf(page, 'E0008'), COLUMN.note)).toHaveText('移動前');

  await page.getByRole('link', { name: 'ホーム' }).click();
  await dialog.getByRole('button', { name: '変更を破棄して移動' }).click();
  await expect(page).toHaveURL(APP);
  expect(valueOf('E0008', 'note')).toBe('');
});
