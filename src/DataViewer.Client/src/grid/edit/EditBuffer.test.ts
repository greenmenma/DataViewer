import { EditBuffer } from './EditBuffer';

it('元の値に戻したセルは変更として残らない', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'NAME', '山田', '田中');
  buffer.setCell('k1', 'NAME', '佐藤', '山田');
  expect(buffer.edits()).toEqual([{ id: 'k1', kind: 'update', cells: { NAME: { value: '佐藤', original: '田中' } } }]);

  buffer.setCell('k1', 'NAME', '田中', '佐藤');
  expect(buffer.size).toBe(0);
  expect(buffer.edits()).toEqual([]);
});

it('空の入力は NULL として扱う', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'NOTE', '', null);
  expect(buffer.size).toBe(0);
  buffer.setCell('k1', 'NOTE', '', 'あ');
  expect(buffer.edits()[0]!.cells.NOTE).toEqual({ value: null, original: 'あ' });
});

it('追加した行を削除すると控えから消える', () => {
  const buffer = new EditBuffer();
  const id = buffer.addRow();
  expect(id).toBe('new:1');
  buffer.setCell(id, 'NAME', '山田', null);
  expect(buffer.insertedIds()).toEqual([id]);

  buffer.deleteRow(id);
  expect(buffer.size).toBe(0);
  expect(buffer.insertedIds()).toEqual([]);
  expect(buffer.addRow()).toBe('new:2');
});

it('変更してから削除した行は削除だけを送る', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'NAME', '山田', '田中');
  buffer.deleteRow('k1');
  expect(buffer.edits()).toMatchObject([{ id: 'k1', kind: 'delete', cells: {} }]);
  // 削除を取り消すと、削除の前の変更に戻る
  buffer.restoreRow('k1');
  expect(buffer.edits()).toMatchObject([{ id: 'k1', kind: 'update', cells: { NAME: { value: '山田', original: '田中' } } }]);
});

it('変更していない行の削除を取り消すと、控えから消える', () => {
  const buffer = new EditBuffer();
  buffer.deleteRow('k1');
  buffer.restoreRow('k1');
  expect(buffer.size).toBe(0);
});

it('元の値が空文字のセルを空に戻すと、変更として残らない', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'NOTE', 'あ', '');
  expect(buffer.size).toBe(1);
  buffer.setCell('k1', 'NOTE', '', 'あ');
  expect(buffer.size).toBe(0);
});

it('追加した行は、値がなくても送る', () => {
  const buffer = new EditBuffer();
  const id = buffer.addRow();
  expect(buffer.edits()).toEqual([{ id, kind: 'insert', cells: {} }]);
  buffer.setCell(id, 'NAME', '', null);
  expect(buffer.edits()[0]!.cells).toEqual({});
});

it('エラーの印は、その行を直すと消え、すべて取り消すと何も残らない', () => {
  const buffer = new EditBuffer();
  const listener = vi.fn();
  buffer.subscribe(listener);
  buffer.setCell('k1', 'NAME', '山田', '田中');
  buffer.markErrors([
    { id: 'k1', column: 'NAME', message: '20 文字以内で入力してください。' },
    { id: 'k2', column: null, message: 'ほかの人が変更しました。' },
  ]);
  expect(buffer.errorOf('k1', 'NAME')).toBe('20 文字以内で入力してください。');
  expect(buffer.errorOf('k2')).toBe('ほかの人が変更しました。');
  const before = buffer.rowErrors('k1');
  expect(buffer.rowErrors('k1')).toBe(before);

  buffer.setCell('k1', 'NAME', '山', '田中');
  expect(buffer.errorOf('k1', 'NAME')).toBeUndefined();

  buffer.undoAll();
  expect(buffer.size).toBe(0);
  expect(buffer.errorOf('k2')).toBeUndefined();
  expect(listener).toHaveBeenCalled();
});

it('保存した行だけを控えから外せる', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'NAME', 'a', 'b');
  buffer.setCell('k2', 'NAME', 'a', 'b');
  buffer.remove(['k1']);
  expect(buffer.edits().map((x) => x.id)).toEqual(['k2']);
});

it('相手の値を受け入れると、元の値が変わり、同じ値になったセルは消える', () => {
  const buffer = new EditBuffer();
  buffer.setCell('k1', 'PRICE', '150', '100', { ID: 'N0', PRICE: '100' });
  buffer.setCell('k1', 'NAME', '田辺', '田中');
  buffer.rebase('k1', 'PRICE', '120');
  expect(buffer.rowOf('k1')).toEqual({
    id: 'k1', kind: 'update', cells: { PRICE: { value: '150', original: '120' }, NAME: { value: '田辺', original: '田中' } },
    row: { ID: 'N0', PRICE: '120' },
  });
  buffer.rebase('k1', 'NAME', '田村', '田村');
  buffer.rebase('k1', 'PRICE', '120', '120');
  expect(buffer.size).toBe(0);
});
