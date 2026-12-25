import { expect, test, type Browser, type Locator, type Page } from '@playwright/test';
import { GANTT } from '../playwright.config';
import { DATABASE, PLAN_COUNT, query, READER, WRITER } from '../externalDatabase.mjs';

const APP = `${GANTT}/DataViewer`;
const SCREEN_URL = '/production/plan';
/** 日の単位での 1 日の幅。 */
const DAY = 28;

// 前のテストで作った設定を、次のテストで使う
test.describe.configure({ mode: 'serial' });
test.skip(!process.env.DOCKER_HOST, 'DOCKER_HOST が未設定のため、実物の DB を使うガントのテストは未実施です（README を参照）。');

test.afterEach(async ({ browser }) => {
  await Promise.all(browser.contexts().map((x) => x.close()));
});

async function openAs(browser: Browser, userId: string, path = '/'): Promise<Page> {
  const context = await browser.newContext({ locale: 'ja-JP', viewport: { width: 1440, height: 900 } });
  await context.addCookies([{ name: 'DataViewer.DevelopmentUser', value: userId, url: GANTT }]);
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

const grid = (page: Page) => page.getByRole('grid', { name: '工程計画の検索結果' });
const gantt = (page: Page) => page.getByRole('group', { name: 'ガントチャート' });
/** 線は「番号 T0001 12月2日から12月4日」のような名前を持つ。 */
const barName = (taskNo: string) => new RegExp(`^番号 ${taskNo} `);
const bar = (page: Page, taskNo: string) => gantt(page).getByRole('img', { name: barName(taskNo) });
/** その線がある、ガントの行。 */
const ganttRowOf = (page: Page, taskNo: string) => gantt(page).locator('.gantt-row', { has: page.getByRole('img', { name: barName(taskNo) }) });
const status = (page: Page) => gantt(page).getByRole('status');

/**
 * 線の読み上げの名前。データは 2026 年 12 月の日付で、今日の年と違えば年も付く。
 * @param days 「12月2日」などの日付
 */
const named = (head: string, ...days: string[]) => {
  const [first, second] = days.map((x) => `(2026年)?${x}`);
  const tail = second === undefined ? first : `${first}から${second}`;
  return new RegExp(`^${head} ${tail}$`);
};
const changed = (head: string, from: string, to: string) => new RegExp(`^${head} (2026年)?${from}から(2026年)?${to}（変更あり）$`);

/** ガントは今日を中央にして開くので、データの日付が見えるよう左端へ戻す。 */
async function showStart(page: Page) {
  await gantt(page).locator('.gantt-scroller').evaluate((x) => (x.scrollLeft = 0));
}
/** 0 から数えた行の、0 から数えた列のセル。列は 番号・工程・開始日・終了日・納期・進捗・担当 の順。 */
const cell = (page: Page, row: number, column: number) =>
  grid(page).locator(`[role="row"][aria-rowindex="${row + 2}"] [role="gridcell"][aria-colindex="${column + 1}"]`);
const COLUMN = { taskNo: 0, starts: 2, ends: 3 } as const;

const datesOf = (taskNo: string) =>
  query(`SELECT to_char(starts, 'YYYY-MM-DD') || ' ' || to_char(ends, 'YYYY-MM-DD HH24:MI:SS') FROM plan_tasks WHERE task_no = '${taskNo}'`);

async function startEditing(page: Page) {
  await expect(bar(page, 'T0001')).toBeVisible();
  await showStart(page);
  await page.getByRole('button', { name: '編集開始' }).click();
  await expect(page.getByText('編集中', { exact: true })).toBeVisible();
}

async function saveEdits(page: Page, rows: number) {
  await page.getByRole('button', { name: '保存', exact: true }).click();
  await expect(page.getByText(`保存しました（${rows} 行）`)).toBeVisible();
}

/** 線の中央をつかんで、横に dx だけ動かして離す。 */
async function dragBar(page: Page, target: Locator, dx: number) {
  const box = (await target.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + dx, box.y + box.height / 2, { steps: 6 });
  await page.mouse.up();
}

test('管理者がガントを設定し、利用者の画面で一覧の右側に出る', async ({ browser }) => {
  test.setTimeout(150_000);
  const admin = await openAs(browser, 'U1001', '/admin/connections/new');
  await admin.getByLabel('名前', { exact: true }).fill('生産DB');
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
  await admin.getByLabel('名前', { exact: true }).fill('工程計画');
  await admin.getByLabel('URL', { exact: true }).fill(SCREEN_URL);
  await admin.getByLabel('接続', { exact: true }).selectOption('生産DB');
  await admin.getByRole('radio', { name: 'SQL を書く' }).check();
  await typeSql(admin.getByRole('textbox', { name: 'SQL', exact: true }), 'SELECT * FROM plan_tasks');
  await admin.getByRole('region', { name: '試し実行' }).getByRole('button', { name: '試し実行' }).click();
  await admin.getByRole('button', { name: '列に反映' }).click();
  const key = admin.getByRole('group', { name: /行を一意にする列/ }).getByRole('checkbox', { name: 'task_no' });
  if (!(await key.isChecked())) await key.check();
  await admin.getByRole('tab', { name: '列', exact: true }).click();
  const labels = [['task_no', '番号'], ['task', '工程'], ['starts', '開始日'], ['ends', '終了日'], ['due', '納期'], ['progress', '進捗'], ['owner', '担当']];
  for (const [name, label] of labels) {
    await admin.getByLabel(`${name}の表示名`).fill(label);
  }

  await admin.getByRole('tab', { name: '一覧とガント', exact: true }).click();
  await admin.getByRole('checkbox', { name: '開いたときに検索する' }).check();
  await admin.getByRole('checkbox', { name: 'ガントを右側に表示する' }).check();
  await admin.getByRole('button', { name: '線を追加' }).click();
  const line = admin.getByRole('group', { name: '線 1' });
  await expect(line.getByLabel('線 1 の開始の列')).toHaveValue('starts');
  await expect(line.getByLabel('線 1 の終了の列')).toHaveValue('ends');
  await line.getByLabel('線 1 のラベルの列').selectOption({ label: '番号' });
  await line.getByRole('button', { name: '色の決まりを追加' }).click();
  await line.getByLabel('色の決まり 1 の列').selectOption({ label: '工程' });
  await line.getByLabel('色の決まり 1 の値').fill('検査');
  await line.getByLabel('色の決まり 1 の色').selectOption({ label: '青' });
  await admin.getByRole('button', { name: 'マイルストーンを追加' }).click();
  await admin.getByLabel('マイルストーン 1 の日付の列').selectOption({ label: '納期' });

  await admin.getByRole('tab', { name: '編集', exact: true }).click();
  await admin.getByRole('checkbox', { name: '一覧での編集を許可する' }).check();
  await admin.getByRole('button', { name: '判定する' }).click();
  await expect(admin.getByRole('region', { name: '判定の結果' })).toContainText('更新できます。更新先：public.plan_tasks');
  await saveSettings(admin);

  await addGroup(admin, '生産管理部', ['U2001', 'U4001']);
  await addGroup(admin, '派遣社員', ['U4001']);
  await openSection(admin, 'メニュー');
  await selectNode(admin, '工程計画');
  await admin.getByRole('tab', { name: '列と行の制限' }).click();
  await admin.getByLabel('制限を加えるグループ').selectOption('派遣社員');
  await admin.getByRole('button', { name: '制限を追加' }).click();
  const restriction = admin.getByRole('group', { name: '派遣社員の制限' });
  for (const label of ['開始日', '終了日']) {
    await restriction.getByRole('group', { name: /編集させない列/ }).getByRole('checkbox', { name: label }).check();
  }
  await saveSettings(admin);
  await allowUse(admin, '生産管理部');
  await selectNode(admin, '工程計画');
  await openTab(admin, '権限');
  await expect(admin.getByRole('heading', { name: '工程計画の権限' })).toBeVisible();
  await admin.getByLabel('追加するグループ').selectOption('生産管理部');
  await admin.getByRole('button', { name: 'グループを追加' }).click();
  for (const right of ['閲覧', '編集']) {
    await admin.getByRole('button', { name: `生産管理部の${right}：未設定` }).click();
  }
  await saveSettings(admin);

  const member = await openAs(browser, 'U2001', SCREEN_URL);
  // T0001 は 12 月 2 日に始まり、12 月 4 日 17:30 に終わる
  await expect(gantt(member).getByRole('img', { name: named('番号 T0001', '12月2日', '12月4日') })).toBeVisible();
  await expect(bar(member, 'T0004')).toHaveAttribute('data-color', 'blue');
  await expect(gantt(member).getByRole('img', { name: named('納期', '12月11日') }).first()).toBeVisible();
  // 一覧の右側にある
  const gridBox = (await grid(member).boundingBox())!;
  const ganttBox = (await gantt(member).boundingBox())!;
  expect(ganttBox.x).toBeGreaterThanOrEqual(gridBox.x + gridBox.width);
});

test('一覧を末尾までスクロールしても、一覧とガントの行がずれない', async ({ browser }) => {
  // 既定ではスクロールバーを隠して起動するため、スクロールバーを出して確かめる
  const withScrollbars = await browser.browserType().launch({ ignoreDefaultArgs: ['--hide-scrollbars'] });
  const page = await openAs(withScrollbars, 'U2001', SCREEN_URL);
  // macOS ではスクロールバーが重なって幅を取らないので、Windows と同じ 17px の幅にする
  await page.addStyleTag({ content: '::-webkit-scrollbar { width: 17px; height: 17px; } ::-webkit-scrollbar-thumb { background: #999; }' });
  await expect(bar(page, 'T0001')).toBeVisible();
  await expect(page.getByText(`${PLAN_COUNT.toLocaleString()} 件`)).toBeVisible();

  // ガントを最も狭くすると、一覧は横に収まり、ガントだけが横にスクロールする
  await page.getByRole('separator', { name: '一覧とガントの境界' }).focus();
  await page.keyboard.press('End');
  // 横のスクロールバーの高さが一覧とガントで同じでないと、下の端がずれて最後の行の線が隠れる
  const scrollbarOf = (locator: Locator) => locator.evaluate((x) => x.offsetHeight - x.clientHeight - (x.clientTop * 2));
  expect(await scrollbarOf(gantt(page).locator('.gantt-scroller'))).toBeGreaterThan(0);
  expect(await scrollbarOf(grid(page))).toBe(await scrollbarOf(gantt(page).locator('.gantt-scroller')));

  await grid(page).evaluate((x) => (x.scrollTop = x.scrollHeight));

  const last = `T${String(PLAN_COUNT).padStart(4, '0')}`;
  const row = grid(page).locator(`[role="row"][aria-rowindex="${PLAN_COUNT + 1}"]`);
  await expect(row).toContainText(last);
  const ganttRow = ganttRowOf(page, last);
  const [a, b] = [(await row.boundingBox())!, (await ganttRow.boundingBox())!];
  expect(Math.abs(a.y - b.y)).toBeLessThanOrEqual(1);
  expect(Math.abs(a.height - b.height)).toBeLessThanOrEqual(1);
  // 最後の行の線が、ガントの見えている範囲に収まる
  const visible = (await gantt(page).locator('.gantt-body').boundingBox())!;
  const lastBar = (await bar(page, last).boundingBox())!;
  expect(lastBar.y + lastBar.height).toBeLessThanOrEqual(visible.y + visible.height);
  // 途中の行もそろう
  const middle = grid(page).locator(`[role="row"][aria-rowindex="${PLAN_COUNT - 5}"]`);
  const middleNo = (await middle.locator('[role="gridcell"]').first().textContent())!;
  const middleGantt = ganttRowOf(page, middleNo);
  expect(Math.abs((await middle.boundingBox())!.y - (await middleGantt.boundingBox())!.y)).toBeLessThanOrEqual(1);
  await withScrollbars.close();
});

test('線をドラッグして動かし保存するとDBの日付が変わり、日時の時刻は保たれる', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);

  await dragBar(page, bar(page, 'T0002'), 2 * DAY);

  await expect(gantt(page).getByRole('img', { name: changed('番号 T0002', '12月5日', '12月7日') })).toBeVisible();
  // 一覧の日付にも出る
  await expect(cell(page, 1, COLUMN.starts)).toHaveText('2026/12/05');
  await saveEdits(page, 1);
  expect(datesOf('T0002')).toBe('2026-12-05 2026-12-07 17:30:00');
});

test('キーボードで線を動かし、Shiftで終了日を伸ばして保存できる', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);

  await gantt(page).focus();
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  await expect(status(page)).toHaveText('');
  await page.keyboard.press('ArrowRight');
  await expect(status(page)).toHaveText(changed('番号 T0003', '12月5日', '12月7日'));
  await page.keyboard.press('Shift+ArrowRight');
  await page.keyboard.press('Shift+ArrowRight');
  await expect(status(page)).toHaveText(changed('番号 T0003', '12月5日', '12月9日'));

  await saveEdits(page, 1);
  expect(datesOf('T0003')).toBe('2026-12-05 2026-12-09 17:30:00');
});

test('セルの日付を変えると線がすぐ動く', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await startEditing(page);
  const before = (await bar(page, 'T0005').boundingBox())!;

  await cell(page, 4, COLUMN.starts).dblclick();
  // 日付のセルはブラウザーの日付の入力欄
  const editor = grid(page).getByRole('textbox', { name: '開始日' });
  await editor.fill('2026-12-03');
  await editor.press('Enter');

  await expect(gantt(page).getByRole('img', { name: changed('番号 T0005', '12月3日', '12月8日') })).toBeVisible();
  const after = (await bar(page, 'T0005').boundingBox())!;
  expect(Math.round(after.x - before.x)).toBe(-3 * DAY);
  expect(Math.round(after.width - before.width)).toBe(3 * DAY);
  await page.getByRole('button', { name: '元に戻す' }).click();
});

test('編集開始の前と、編集させない列の線は動かない', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(bar(page, 'T0006')).toBeVisible();
  await showStart(page);
  await dragBar(page, bar(page, 'T0006'), 2 * DAY);
  await expect(status(page)).toHaveText('編集を開始してください。');
  await expect(gantt(page).getByRole('img', { name: named('番号 T0006', '12月7日', '12月9日') })).toBeVisible();

  const temp = await openAs(browser, 'U4001', SCREEN_URL);
  await startEditing(temp);
  await expect(bar(temp, 'T0006')).not.toHaveClass(/gantt-movable/);
  await dragBar(temp, bar(temp, 'T0006'), 2 * DAY);
  await expect(status(temp)).toHaveText('この列は編集できません。');
  await expect(temp.getByText('変更はありません')).toBeVisible();
  expect(datesOf('T0006')).toBe('2026-12-07 2026-12-09 17:30:00');
});

test('境界の位置と表示単位が、開き直しても残る', async ({ browser }) => {
  const page = await openAs(browser, 'U2001', SCREEN_URL);
  await expect(bar(page, 'T0001')).toBeVisible();
  const separator = page.getByRole('separator', { name: '一覧とガントの境界' });
  const width = Number(await separator.getAttribute('aria-valuenow'));

  await page.getByRole('button', { name: '週', exact: true }).click();
  await separator.focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowLeft');
  await expect(separator).toHaveAttribute('aria-valuenow', String(width + 40));
  // 1 秒待ってから保存する
  await page.waitForResponse((x) => x.url().endsWith('/layouts/current') && x.request().method() === 'PUT');
  await page.reload();

  await expect(bar(page, 'T0001')).toBeVisible();
  await expect(page.getByRole('button', { name: '週', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('separator', { name: '一覧とガントの境界' })).toHaveAttribute('aria-valuenow', String(width + 40));
  expect(Math.round((await bar(page, 'T0001').boundingBox())!.width)).toBe(3 * 10);
});
