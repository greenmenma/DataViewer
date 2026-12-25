import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../../test/fakeApi';
import { withoutLostColumns } from './mergeColumns';
import { ganttOf, newScreen, type GanttBar, type ScreenConfig, type ScreenGantt } from './screenTypes';

const PATH = '/api/admin/screens';

const column = (name: string, label: string, type = 'text') => ({
  name, label, type, dbType: 'date', format: null, width: 110, visible: true, pinned: false, filterable: true,
  sortable: true, filterExpression: null, options: null, aggregate: null, editable: true, validation: null,
});

const plan = {
  ...newScreen(),
  name: '工程計画',
  path: '/plan',
  connectionId: 'c1',
  source: { mode: 'sql', schema: null, table: null, withClause: '', sql: 'SELECT * FROM PLAN', timeoutSeconds: 30, keyColumns: ['NO'] },
  columns: [
    column('NO', '製番'),
    column('TASK', '工程'),
    column('S', '開始日', 'date'),
    column('E', '終了日', 'dateTime'),
    column('DUE', '納期', 'date'),
    column('PR', '進捗', 'number'),
  ],
} as ScreenConfig;

afterEach(closeApp);

const open = (value: object = plan, routes = {}) =>
  openApp('/admin/menus/screen:s1', {
    'GET /api/admin/menus': () => [],
    [`GET ${PATH}`]: () => [{ id: 's1', version: 3, value }],
    [`PUT ${PATH}/s1`]: (body: object) => ({ id: 's1', ...body, version: 4 }),
    'GET /api/admin/connections': () => [{ id: 'c1', version: 1, value: { name: '基幹DB', provider: 'oracle' } }],
    'GET /api/admin/groups': () => [],
    ...routes,
  });

const goTo = async () => userEvent.click(await screen.findByRole('tab', { name: /^一覧とガント/ }));

const save = async (app: ReturnType<typeof open>) => {
  await userEvent.click(screen.getByRole('button', { name: '保存' }));
  await waitFor(() => expect(app.of(`PUT ${PATH}/s1`)).toHaveLength(1));
  return (app.of(`PUT ${PATH}/s1`)[0]!.body as { value: ScreenConfig }).value.gantt!;
};

const withGantt = (gantt: Partial<ScreenGantt>) => ({ ...plan, gantt: { ...ganttOf({}), enabled: true, ...gantt } });

const bar: GanttBar = { start: 'S', end: 'E', label: null, color: 'green', colorRules: [] };

it('右側に表示するを選ぶと線とマイルストーンを設定できる', async () => {
  const app = open();
  await goTo();
  expect(screen.queryByRole('button', { name: '線を追加' })).toBeNull();

  await userEvent.click(screen.getByRole('checkbox', { name: 'ガントを右側に表示する' }));
  await userEvent.click(screen.getByRole('radio', { name: '週' }));
  await userEvent.click(screen.getByRole('button', { name: '線を追加' }));
  const line = screen.getByRole('group', { name: '線 1' });
  expect(within(line).getByRole('combobox', { name: '線 1 の開始の列' })).toHaveValue('S');
  expect(within(line).getByRole('combobox', { name: '線 1 の終了の列' })).toHaveValue('E');
  await userEvent.selectOptions(within(line).getByRole('combobox', { name: '線 1 のラベルの列' }), 'TASK');
  await userEvent.selectOptions(within(line).getByRole('combobox', { name: '線 1 の色' }), 'blue');

  await userEvent.click(screen.getByRole('button', { name: 'マイルストーンを追加' }));
  const mark = screen.getByRole('group', { name: 'マイルストーン 1' });
  await userEvent.selectOptions(within(mark).getByRole('combobox', { name: 'マイルストーン 1 の日付の列' }), 'DUE');
  await userEvent.selectOptions(within(mark).getByRole('combobox', { name: 'マイルストーン 1 の形' }), 'circle');

  expect(await save(app)).toEqual({
    enabled: true,
    unit: 'week',
    bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'blue', colorRules: [] }],
    milestones: [{ date: 'DUE', shape: 'circle', color: 'orange', colorRules: [] }],
  });
});

it('検索画面のガントの描画とクラス名が重ならない', async () => {
  // どちらの CSS も一度読み込むと残るため、同じ名前だと互いの見た目を崩す
  open();
  await goTo();
  await userEvent.click(screen.getByRole('checkbox', { name: 'ガントを右側に表示する' }));
  await userEvent.click(screen.getByRole('button', { name: '線を追加' }));
  await userEvent.click(screen.getByRole('button', { name: 'マイルストーンを追加' }));

  const gantt = ['gantt', 'gantt-scroller', 'gantt-canvas', 'gantt-header', 'gantt-body', 'gantt-rows', 'gantt-row', 'gantt-bar', 'gantt-label', 'gantt-milestone', 'gantt-today', 'gantt-footer', 'gantt-pending', 'gantt-weekend'];
  expect(document.querySelector(gantt.map((x) => `.${x}`).join(', '))).toBeNull();
});

it('日付の列の選択肢は日付と日時の列だけ', async () => {
  open(withGantt({ bars: [bar] }));
  await goTo();

  const options = within(screen.getByRole('combobox', { name: '線 1 の開始の列' })).getAllByRole('option');
  expect(options.map((x) => x.textContent)).toEqual(['列を選ぶ…', '開始日', '終了日', '納期']);
  // ラベルにはどの列でも使える
  expect(within(screen.getByRole('combobox', { name: '線 1 のラベルの列' })).getAllByRole('option')).toHaveLength(7);
});

it('日付か日時の列がなければ理由を出す', async () => {
  open({ ...plan, columns: plan.columns.slice(0, 2), gantt: { ...ganttOf({}), enabled: true } });
  await goTo();

  expect(screen.getByText('日付か日時の列がありません。「列」タブで型を確かめてください。')).toBeVisible();
  expect(screen.getByRole('button', { name: '線を追加' })).toBeDisabled();
});

it('色の決まりを上から並べて設定できる', async () => {
  const app = open(withGantt({ bars: [bar] }));
  await goTo();
  const line = screen.getByRole('group', { name: '線 1' });

  for (const [value, color] of [['100', 'gray'], ['0', 'red']] as const) {
    await userEvent.click(within(line).getByRole('button', { name: '色の決まりを追加' }));
    const n = within(line).getAllByRole('group', { name: /^色の決まり/ }).length;
    const rule = within(line).getByRole('group', { name: `色の決まり ${n}` });
    await userEvent.selectOptions(within(rule).getByRole('combobox', { name: `色の決まり ${n} の列` }), 'PR');
    await userEvent.type(within(rule).getByRole('textbox', { name: `色の決まり ${n} の値` }), value);
    await userEvent.selectOptions(within(rule).getByRole('combobox', { name: `色の決まり ${n} の色` }), color);
  }
  // 色の名前も文字で出す（色だけに頼らない）
  expect(within(within(line).getByRole('combobox', { name: '線 1 の色' })).getByRole('option', { name: '緑' })).toBeTruthy();

  expect((await save(app)).bars[0]!.colorRules).toEqual([
    { column: 'PR', value: '100', color: 'gray' },
    { column: 'PR', value: '0', color: 'red' },
  ]);
});

it('線は5個までで、上限では追加を止めて理由を出す', async () => {
  open(withGantt({ bars: [bar, bar, bar, bar] }));
  await goTo();

  await userEvent.click(screen.getByRole('button', { name: '線を追加' }));

  expect(screen.getByRole('button', { name: '線を追加' })).toBeDisabled();
  expect(screen.getByText('線は 5 個までです。')).toBeVisible();
  await userEvent.click(within(screen.getByRole('group', { name: '線 5' })).getByRole('button', { name: '線 5 を削除' }));
  expect(screen.getByRole('button', { name: '線を追加' })).toBeEnabled();
});

it('サーバーの検査のエラーを入力欄の下に出す', async () => {
  open(withGantt({ bars: [bar] }), {
    [`PUT ${PATH}/s1`]: () =>
      problem(400, 'validation_failed', undefined, [{ field: 'gantt.bars[0].color', message: '色を選んでください。' }]),
  });
  await goTo();
  await userEvent.click(screen.getByRole('radio', { name: '月' }));

  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  await waitFor(() => expect(screen.getByRole('combobox', { name: '線 1 の色' })).toHaveAccessibleDescription('色を選んでください。'));
  expect(screen.getByRole('combobox', { name: '線 1 の色' })).toHaveFocus();
  expect(screen.getByRole('tab', { name: '一覧とガント（入力の誤りあり）' })).toBeVisible();
});

it('列が消えたら、その列を使う線に印を付ける', async () => {
  const config = withGantt({ bars: [{ ...bar, label: 'TASK', colorRules: [{ column: 'PR', value: '1', color: 'red' }] }] });
  const columns = config.columns.filter((x) => !['E', 'TASK', 'PR'].includes(x.name));

  const { gantt } = withoutLostColumns(config, columns);
  expect(gantt.bars[0]).toEqual({ start: 'S', end: '', label: null, color: 'green', colorRules: [{ column: '', value: '1', color: 'red' }] });

  open({ ...config, columns, gantt });
  await goTo();
  expect(screen.getByRole('combobox', { name: '線 1 の終了の列' })).toHaveAccessibleDescription('日付か日時の列を選んでください。');
  expect(screen.getByRole('combobox', { name: '色の決まり 1 の列' })).toHaveAccessibleDescription('列を選んでください。');
});
