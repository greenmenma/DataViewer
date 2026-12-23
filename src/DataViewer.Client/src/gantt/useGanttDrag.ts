import type { EditBuffer } from '../grid/edit/EditBuffer';
import type { ColumnValidation } from '../grid/edit/validation';
import type { RowReader } from '../grid/rowReader';
import type { Day } from './dates';

/** ガントで日付を動かすための、編集の状態。段階 4 の編集と同じ控えに書く。 */
export interface GanttEditProps {
  editableColumns: ReadonlySet<string>;
  insertColumns: ReadonlySet<string>;
  validation: Readonly<Record<string, ColumnValidation | null | undefined>>;
  /** 保存中。 */
  isLocked: boolean;
  buffer: EditBuffer;
}

/** 線のどこを動かすか。マイルストーンは move だけ。 */
export type DragPart = 'move' | 'start' | 'end';

/**
 * ドラッグの結果。日数の差から、新しい開始と終了を決める（開始 ≤ 終了を保つ）。
 * 終了日が開始日より前のデータは開始日の 1 日分で描くので、終了は開始日から伸ばす。移動は前後の関係を保つ。
 */
export function dragged(part: DragPart, start: Day, end: Day, delta: number): { start: Day; end: Day } {
  switch (part) {
    case 'move':
      return { start: start + delta, end: end + delta };
    case 'start':
      return { start: Math.min(start + delta, end), end };
    case 'end':
      return { start, end: Math.max(Math.max(end, start) + delta, start) };
  }
}

/**
 * その線・マイルストーンを、この部分で動かせるか。動かせなければ理由。
 * @param _part 書く列は columns で受け取るので、部分そのものは理由に影響しない
 */
export function blockedReason(
  _part: DragPart,
  columns: string[],
  row: number,
  reader: RowReader,
  edit: GanttEditProps | undefined,
  canStartEditing = true,
): string | undefined {
  if (!edit) return canStartEditing ? '編集を開始してください。' : 'この画面では日付を変えられません。';
  if (edit.isLocked) return '保存しています。';
  if (!reader.isLoaded(row)) return 'この行はまだ読み込んでいません。';
  const id = reader.idOf(row);
  // 追加だけを許された人には、既存の行の印が返らない
  if (id === undefined) return 'この行は編集できません。';
  const kind = edit.buffer.rowOf(id)?.kind;
  if (kind === 'delete') return '削除する行は動かせません。';
  const allowed = kind === 'insert' ? edit.insertColumns : edit.editableColumns;
  return columns.every((x) => allowed.has(x)) ? undefined : 'この列は編集できません。';
}
