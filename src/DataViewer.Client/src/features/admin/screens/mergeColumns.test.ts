import { diffColumns, mergeColumns } from './mergeColumns';
import { newScreen, type PreviewColumn, type ScreenColumn, type ScreenConfig, type ScreenPreview } from './screenTypes';

const column = (name: string, patch: Partial<ScreenColumn> = {}): ScreenColumn => ({
  name,
  label: name,
  type: 'text',
  dbType: 'nvarchar',
  format: null,
  width: 140,
  visible: true,
  pinned: false,
  filterable: true,
  sortable: true,
  filterExpression: null,
  options: null,
  aggregate: null,
  editable: true,
  validation: null,
  ...patch,
});

const found = (name: string, patch: Partial<PreviewColumn> = {}): PreviewColumn => ({
  name,
  dbType: 'nvarchar',
  type: 'text',
  isSupported: true,
  sortable: true,
  filterable: true,
  ...patch,
});

const preview = (columns: PreviewColumn[], suggestedKeyColumns: string[] = []): ScreenPreview => ({
  columns,
  rows: [],
  suggestedKeyColumns,
  warnings: [],
  sql: '',
  elapsedMilliseconds: 1,
});

const config = (patch: Partial<ScreenConfig>): ScreenConfig => ({ ...newScreen(), ...patch });

it('増えた列だけを後ろに加え、直した表示名と幅は残す', () => {
  const before = config({ columns: [column('NAME', { label: '名前', width: 300 })] });

  const { columns } = mergeColumns(before, preview([found('ID', { type: 'number', dbType: 'int' }), found('NAME')]));

  expect(columns.map((x) => [x.name, x.label, x.width])).toEqual([
    ['NAME', '名前', 300],
    ['ID', 'ID', 110],
  ]);
});

it('なくなった列は、キーや並び順や制限からも外す', () => {
  const before = config({
    source: { ...newScreen().source, keyColumns: ['ID', 'OLD'] },
    columns: [column('ID'), column('OLD')],
    initialSort: [{ column: 'OLD', direction: 'asc' }, { column: 'ID', direction: 'desc' }],
    restrictions: [{ groupId: 'g', hiddenColumns: ['OLD'], readOnlyColumns: ['ID', 'OLD'], rowFilterSql: 'A = 1' }],
  });

  const after = mergeColumns(before, preview([found('ID')]));

  expect(after.source.keyColumns).toEqual(['ID']);
  expect(after.initialSort).toEqual([{ column: 'ID', direction: 'desc' }]);
  expect(after.restrictions).toEqual([{ groupId: 'g', hiddenColumns: [], readOnlyColumns: ['ID'], rowFilterSql: 'A = 1' }]);
});

it('型が変わったら、合わない書式と集計を外す', () => {
  const before = config({ columns: [column('A', { type: 'number', dbType: 'int', format: '#,##0', aggregate: 'sum' })] });
  const next = preview([found('A')]);

  expect(diffColumns(before.columns, next).changed).toEqual([{ name: 'A', before: 'number', after: 'text' }]);
  expect(mergeColumns(before, next).columns[0]).toMatchObject({ type: 'text', format: null, aggregate: null });
});

it('日時を日付に、数値を「はい・いいえ」に変えた設定は残す', () => {
  const columns = [column('D', { type: 'date', dbType: 'Date' }), column('F', { type: 'boolean', dbType: 'Int16' })];
  const next = preview([found('D', { type: 'dateTime', dbType: 'Date' }), found('F', { type: 'number', dbType: 'Int16' })]);

  expect(diffColumns(columns, next).changed).toEqual([]);
  expect(mergeColumns(config({ columns }), next).columns.map((x) => x.type)).toEqual(['date', 'boolean']);
});

it('表示できない型の列は加えず、長い文字の列は条件と並べ替えに使わない', () => {
  const next = preview([
    found('PHOTO', { isSupported: false, sortable: false, filterable: false }),
    found('MEMO', { sortable: false, filterable: false }),
  ]);

  expect(diffColumns([], next)).toMatchObject({ added: ['MEMO'], unsupported: ['PHOTO'] });
  expect(mergeColumns(newScreen(), next).columns).toMatchObject([{ name: 'MEMO', sortable: false, filterable: false }]);
});

it('キーが未設定なら候補を入れ、設定済みなら変えない', () => {
  const next = preview([found('ID'), found('NO')], ['ID']);
  const chosen = config({ source: { ...newScreen().source, keyColumns: ['NO'] }, columns: [column('NO')] });

  expect(mergeColumns(newScreen(), next).source.keyColumns).toEqual(['ID']);
  expect(mergeColumns(chosen, next).source.keyColumns).toEqual(['NO']);
});

it('SQLに条件の位置があれば、加えた列は内側の列名を書くまで条件に使わない', () => {
  const before = config({ source: { ...newScreen().source, mode: 'sql', sql: 'SELECT A FROM T WHERE {{filter}}' } });

  expect(mergeColumns(before, preview([found('A')])).columns[0]!.filterable).toBe(false);
});
