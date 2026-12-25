import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { closeApp, openApp } from '../../test/fakeApi';

beforeAll(() => {
  Object.defineProperty(HTMLElement.prototype, 'clientWidth', { configurable: true, get: () => 900 });
  Object.defineProperty(HTMLElement.prototype, 'clientHeight', { configurable: true, get: () => 332 });
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
});
afterEach(closeApp);

const column = (name: string, label: string, rest: object = {}) => ({
  name, label, type: 'text', format: null, width: 100, visible: true, pinned: false, filterable: true, sortable: true,
  aggregate: null, options: null, ...rest,
});
const SCREEN = {
  id: 's1', name: '受注の検索', paging: { mode: 'infinite', pageSize: 100 }, showTotals: false, hasKey: true, searchOnOpen: true, rights: ['view', 'edit'],
  initialSort: [],
  columns: [column('ID', '番号'), column('PRICE', '金額', { type: 'number' }), column('NAME', '名前')],
  edit: { canEdit: true, canInsert: false, canDelete: false, editableColumns: ['PRICE', 'NAME'], insertColumns: [], validation: {}, mode: 'table' },
};
const API = 'POST /api/screens/s1';

it('競合したら相手の値と自分の値を並べ、選んだ結果で保存し直す', async () => {
  let attempt = 0;
  const app = openApp('/orders', {
    'GET /api/routes/resolve': () => ({ type: 'screen', id: 's1', name: '受注の検索', crumbs: [] }),
    'GET /api/screens/s1': () => SCREEN,
    'GET /api/screens/s1/layouts': () => ({ current: null, saved: [] }),
    'GET /api/screens/s1/filters': () => [],
    [`${API}/rows`]: () => ({
      rows: [['N0', '100', '山田'], ['N1', '200', '田中']], rowKeys: ['key-0', 'key-1'], rowIds: ['id-0', 'id-1'], offset: 0, nextAfter: null, hasMore: false,
    }),
    [`${API}/count`]: () => ({ count: 2 }),
    [`${API}/changes`]: () => {
      attempt += 1;
      if (attempt > 1) return { rows: [{ clientId: 'id-0', outcome: 'saved', message: null, conflicts: [], values: { ID: 'N0', PRICE: '150', NAME: '山田' } }], reload: false };
      return Response.json(
        {
          code: 'conflict', detail: '保存できなかった行があるため、すべて取り消しました。',
          rows: [
            { clientId: 'id-0', outcome: 'conflict', message: 'ほかの人が変更しました。', conflicts: [{ name: 'PRICE', original: '100', current: '120', yours: '150' }], values: null, rowKey: 'key-0-v2' },
            { clientId: 'id-1', outcome: 'conflict', message: 'ほかの人が変更しました。', conflicts: [{ name: 'NAME', original: '田中', current: '田村', yours: '田辺' }], values: null },
          ],
        },
        { status: 409 },
      );
    },
  });
  await screen.findByText('N0');
  await userEvent.click(screen.getByRole('button', { name: '編集開始' }));
  const cells = (i: number) => within(screen.getAllByRole('row')[i + 1]!).getAllByRole('gridcell');
  await userEvent.dblClick(cells(0)[1]!);
  await userEvent.keyboard('{Control>}a{/Control}150{Enter}');
  await userEvent.dblClick(cells(1)[2]!);
  await userEvent.keyboard('{Control>}a{/Control}田辺{Enter}');
  await userEvent.click(screen.getByRole('button', { name: '保存' }));

  const dialog = await screen.findByRole('dialog', { name: 'ほかの人が先に変更していました' });
  const first = within(dialog).getByRole('group', { name: '番号 N0' });
  expect(within(first).getAllByRole('row').map((x) => x.textContent)).toEqual([
    '列読み込んだときの値相手の値自分の値', '金額100120150',
  ]);
  const second = within(dialog).getByRole('group', { name: '番号 N1' });
  await userEvent.click(within(first).getByRole('radio', { name: '自分の値で上書きする' }));
  await userEvent.click(within(second).getByRole('radio', { name: '相手の値を使う' }));
  await userEvent.click(within(dialog).getByRole('button', { name: 'この内容で保存' }));

  await waitFor(() => expect(app.of(`${API}/changes`)).toHaveLength(2));
  // 上書きする行は、相手の値を元の値にして送り直す。相手の値を使う行は送らない
  expect(app.of(`${API}/changes`)[1]!.body).toEqual({
    inserts: [], updates: [{ clientId: 'id-0', rowKey: 'key-0-v2', values: { PRICE: '150' }, original: { PRICE: '120' } }], deletes: [],
  });
  await waitFor(() => expect(cells(1)[2]).toHaveTextContent('田村'));
  expect(cells(1)[2]).not.toHaveClass('grid-changed');
  expect(cells(0)[1]).toHaveTextContent('150');
});
