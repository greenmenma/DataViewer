import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp, problem } from '../../test/fakeApi';
import css from './print.css?raw';

afterEach(() => {
  closeApp();
  vi.restoreAllMocks();
});

const col = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 120, pinned: false, options: null, ...rest,
});
const JOB = {
  screenName: '受注一覧', systemName: '受注システム', confidentialText: '社外秘', condition: '顧客名 が 田中 を含む',
  printedAt: '2026/12/23 10:05', printedBy: '青木 花子',
  columns: [
    col('ID', '番号', { pinned: true, width: 80 }),
    col('PRICE', '金額', { type: 'number', format: '#,##0' }),
    col('STATE', '状態', { options: [{ value: '1', label: '未出荷' }] }),
  ],
  ganttColumns: [],
  rows: [['1', '1234567', '1'], ['2', null, '9']],
  paper: 'a4', orientation: 'landscape', fitToPaper: true, gantt: null,
};

const open = (job: object = JOB) => openApp('/print/j1', { 'GET /api/print-jobs/j1': () => job });

it('見出しと列名を表の見出しに入れ、値を一覧の書式で出す', async () => {
  open();

  const table = await screen.findByRole('table');
  const head = within(table).getAllByRole('rowgroup')[0]!;
  expect(head).toHaveTextContent('受注システム - 受注一覧');
  expect(head).toHaveTextContent('社外秘');
  expect(head).toHaveTextContent('条件：顧客名 が 田中 を含む');
  expect(head).toHaveTextContent('出力日時：2026/12/23 10:05');
  expect(head).toHaveTextContent('出力者：青木 花子');
  expect(within(head).getAllByRole('columnheader').map((x) => x.textContent)).toEqual(['番号', '金額', '状態']);
  const rows = within(within(table).getAllByRole('rowgroup')[1]!).getAllByRole('row');
  expect(within(rows[0]!).getAllByRole('cell').map((x) => x.textContent)).toEqual(['1', '1,234,567', '未出荷']);
  expect(within(rows[1]!).getAllByRole('cell').map((x) => x.textContent)).toEqual(['2', '', '9']);
  expect(screen.getByText('A4 横')).toBeVisible();
  expect(screen.getByText('2 件')).toBeVisible();
});

it('印刷ボタンでブラウザーの印刷を開く', async () => {
  const print = vi.spyOn(window, 'print').mockImplementation(() => {});
  open();

  await userEvent.click(await screen.findByRole('button', { name: '印刷' }));

  expect(print).toHaveBeenCalled();
});

it('列のまとまりごとに表を分ける', async () => {
  // A4 縦（718px）にそのままの幅で、固定の番号と 400px の列を 2 つ
  open({
    ...JOB, orientation: 'portrait', fitToPaper: false,
    columns: [col('ID', '番号', { pinned: true, width: 80 }), col('A', '列A', { width: 400 }), col('B', '列B', { width: 400 })],
    rows: [['1', 'a', 'b']],
  });

  const tables = await screen.findAllByRole('table');
  expect(tables).toHaveLength(2);
  expect(within(tables[0]!).getAllByRole('columnheader').map((x) => x.textContent)).toEqual(['番号', '列A']);
  expect(within(tables[1]!).getAllByRole('columnheader').map((x) => x.textContent)).toEqual(['番号', '列B']);
});

it('列の少ない表でも見出しは用紙の幅いっぱいに出し、列は指定の幅のままにする', async () => {
  open({ ...JOB, orientation: 'portrait', columns: [col('ID', '番号', { width: 80 })], rows: [['1']] });

  const table = await screen.findByRole('table');
  // A4 縦の用紙の幅。余りは見えない詰め物の列が受け持つ
  expect(table).toHaveStyle({ width: '718px' });
  expect(table.querySelector('col')).toHaveStyle({ width: '80px' });
  expect(within(table).getAllByRole('columnheader').map((x) => x.textContent)).toEqual(['番号']);
});

it('ガント付きならガントを描く', async () => {
  open({
    ...JOB,
    columns: [col('TASK', '工程')],
    ganttColumns: [col('S', '開始', { type: 'date' }), col('E', '終了', { type: 'date' })],
    rows: [['設計', '2026-12-01', '2026-12-05'], ['製造', null, null]],
    gantt: { unit: 'day', bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'blue', colorRules: [] }], milestones: [] },
  });

  const bars = await screen.findAllByTestId('print-gantt-bar');
  expect(bars).toHaveLength(1);
  expect(bars[0]).toHaveAttribute('aria-label', '設計 2026/12/01〜2026/12/05');
  expect(screen.getByRole('columnheader', { name: /2026年12月/ })).toBeVisible();
});

it('数値の選択肢は「1」と「1.00」を同じ値とみなして表示名にする', async () => {
  open({
    ...JOB,
    columns: [col('AREA', '地域', { type: 'number', options: [{ value: '1', label: '東京' }] })],
    rows: [['1.00']],
  });

  expect(await screen.findByRole('cell', { name: '東京' })).toBeVisible();
});

it('期間が長いガントは月の目盛りを間引いて重ならないようにする', async () => {
  open({
    ...JOB,
    columns: [col('TASK', '工程')],
    ganttColumns: [col('S', '開始', { type: 'date' }), col('E', '終了', { type: 'date' })],
    rows: [['長い工程', '2026-01-01', '2028-12-31']],
    gantt: { unit: 'day', bars: [{ start: 'S', end: 'E', label: 'TASK', color: 'blue', colorRules: [] }], milestones: [] },
  });

  const head = await screen.findByRole('columnheader', { name: /年/ });
  const labels = [...head.querySelectorAll('.print-gantt-months span')].map((x) => x.textContent);
  expect(labels.length).toBeGreaterThanOrEqual(3);
  expect(labels.length).toBeLessThanOrEqual(12);
  expect(labels).toContain('2027年1月');
});

it('用紙の余白とページ番号は印刷専用画面にだけ効かせる', async () => {
  // print.css はほかの画面でも読み込まれたままになるため、@page は書かない
  expect(css).not.toContain('@page');
  open();

  await screen.findByRole('table');
  const style = [...document.querySelectorAll('style')].map((x) => x.textContent).join('');
  expect(style).toContain('margin: 10mm');
  expect(style).toContain('counter(pages)');
});

it('印刷の内容がなければ理由を出す', async () => {
  openApp('/print/j1', {
    'GET /api/print-jobs/j1': () => problem(404, 'not_found', '印刷の内容が見つかりません。検索画面からもう一度印刷してください。'),
  });

  expect(await screen.findByText('印刷の内容が見つかりません。検索画面からもう一度印刷してください。')).toBeVisible();
  // タブを見分けられるようにし、見出しの付いた枠で知らせる
  expect(screen.getByRole('heading', { name: '印刷できません' })).toBeVisible();
  expect(document.title).toBe('印刷できません');
});
