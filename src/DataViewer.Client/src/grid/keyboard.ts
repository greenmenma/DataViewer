/** 選んでいるセルの位置。row が -1 なら見出し。column は画面に並ぶ順の番号。 */
export interface CellPosition {
  row: number;
  column: number;
}

interface Size {
  rowCount: number;
  columnCount: number;
  /** PageUp と PageDown で動く行数。 */
  pageRows: number;
}

type Key = Pick<KeyboardEvent, 'key' | 'shiftKey' | 'ctrlKey' | 'metaKey'>;

export const HEADER_ROW = -1;

/** @returns 移動先。一覧の外へ出るなら null、移動のキーでなければ undefined。 */
export function moveCell(
  { row, column }: CellPosition,
  { key, shiftKey, ctrlKey, metaKey }: Key,
  { rowCount, columnCount, pageRows }: Size,
): CellPosition | null | undefined {
  const lastRow = rowCount - 1;
  const lastColumn = columnCount - 1;
  const to = (nextRow: number, nextColumn: number): CellPosition => ({
    row: Math.max(HEADER_ROW, Math.min(nextRow, lastRow)),
    column: Math.max(0, Math.min(nextColumn, lastColumn)),
  });

  if (ctrlKey || metaKey) {
    if (key === 'Home') return to(0, 0);
    if (key === 'End') return to(lastRow, lastColumn);
    return undefined;
  }
  switch (key) {
    case 'ArrowUp':
      return to(row - 1, column);
    case 'ArrowDown':
    case 'Enter':
      return to(row + 1, column);
    case 'ArrowLeft':
      return to(row, column - 1);
    case 'ArrowRight':
      return to(row, column + 1);
    case 'Home':
      return to(row, 0);
    case 'End':
      return to(row, lastColumn);
    case 'PageUp':
      return to(Math.max(Math.min(row, 0), row - pageRows), column);
    case 'PageDown':
      return to(row + pageRows, column);
    case 'Tab':
      if (shiftKey) {
        if (column > 0) return to(row, column - 1);
        return row > HEADER_ROW ? to(row - 1, lastColumn) : null;
      }
      if (column < lastColumn) return to(row, column + 1);
      return row < lastRow ? to(row + 1, 0) : null;
    default:
      return undefined;
  }
}
