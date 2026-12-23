import { EditBuffer } from '../grid/edit/EditBuffer';
import type { RowReader } from '../grid/rowReader';
import { blockedReason, dragged, type GanttEditProps } from './useGanttDrag';

it('移動は開始と終了を同じ日数だけ動かす', () => {
  expect(dragged('move', 10, 12, 3)).toEqual({ start: 13, end: 15 });
  expect(dragged('move', 10, 12, -12)).toEqual({ start: -2, end: 0 });
});

it('伸縮しても開始が終了を越えない', () => {
  expect(dragged('end', 10, 12, 2)).toEqual({ start: 10, end: 14 });
  // 開始より前に終了を動かそうとしたら、開始と同じ日で止める（逆も同じ）
  expect(dragged('end', 10, 12, -5)).toEqual({ start: 10, end: 10 });
  expect(dragged('start', 10, 12, 5)).toEqual({ start: 12, end: 12 });
  expect(dragged('start', 10, 12, -1)).toEqual({ start: 9, end: 12 });
  // 終了日が開始日より前のデータは、終了を開始日から伸ばす（Shift と右キーで開始日の次の日）
  expect(dragged('end', 12, 10, 1)).toEqual({ start: 12, end: 13 });
  expect(dragged('end', 12, 10, -1)).toEqual({ start: 12, end: 12 });
});

it('動かせない理由を返す', () => {
  const buffer = new EditBuffer();
  const reader = (kind?: 'delete' | 'insert'): RowReader => ({
    extra: 0, count: 1, idOf: () => 'r0', valueOf: () => null, originalOf: () => null, isLoaded: () => true, write: () => {},
    ...(kind && { idOf: () => (kind === 'delete' ? 'del' : 'ins') }),
  });
  buffer.deleteRow('del');
  const inserted = buffer.addRow();
  const edit: GanttEditProps = { buffer, editableColumns: new Set(['S', 'E']), insertColumns: new Set(['S']), validation: {}, isLocked: false };

  expect(blockedReason('move', ['S', 'E'], 0, reader(), undefined)).toBe('編集を開始してください。');
  expect(blockedReason('move', ['S', 'E'], 0, reader(), { ...edit, isLocked: true })).toBe('保存しています。');
  expect(blockedReason('move', ['S', 'E'], 0, reader(), { ...edit, editableColumns: new Set(['S']) })).toBe('この列は編集できません。');
  expect(blockedReason('start', ['S'], 0, reader(), { ...edit, editableColumns: new Set(['S']) })).toBeUndefined();
  expect(blockedReason('move', ['S', 'E'], 0, reader('delete'), edit)).toBe('削除する行は動かせません。');
  expect(blockedReason('move', ['S', 'E'], 0, { ...reader(), idOf: () => inserted }, edit)).toBe('この列は編集できません。');
  expect(blockedReason('start', ['S'], 0, { ...reader(), idOf: () => inserted }, edit)).toBeUndefined();
  expect(blockedReason('move', ['S', 'E'], 0, { ...reader(), idOf: () => undefined }, edit)).toBe('この行は編集できません。');
  expect(blockedReason('move', ['S', 'E'], 0, reader(), edit)).toBeUndefined();
});
