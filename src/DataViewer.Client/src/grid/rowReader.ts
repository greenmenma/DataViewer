import { useMemo, useSyncExternalStore } from 'react';
import type { RowId } from './edit/EditBuffer';
import { cellError, type ColumnValidation } from './edit/validation';
import type { GridEditProps } from './Grid';
import type { CellValue, RowSource } from './RowSource';
import type { ColumnType } from './types';

/** 一覧とガントが同じ行を読むための部品。控えか読み込んだ行が変わったら作り直す。 */
export interface RowReader {
  /** 追加した行の数。表示の行番号は、この数だけ読み込んだ行より先に来る。 */
  extra: number;
  count: number;
  idOf(row: number): RowId | undefined;
  /** 控えがあればその値、なければ読み込んだ値。まだ読み込んでいなければ undefined。 */
  valueOf(row: number, column: string): CellValue | undefined;
  /** 読み込んだ値。控えにある変更は含めない。 */
  originalOf(row: number, column: string): CellValue;
  isLoaded(row: number): boolean;
  /** 控えに書き、入力の検査の印を付ける。 */
  write(row: number, column: string, type: ColumnType, value: string | null, validation: ColumnValidation | null | undefined): void;
}

const NO_IDS: RowId[] = [];

export function createRowReader(source: RowSource, edit: GridEditProps | undefined): RowReader {
  const buffer = edit?.buffer;
  // 追加した行は先頭に並べる
  const insertIds = buffer ? buffer.insertedIds() : NO_IDS;
  const extra = insertIds.length;
  const indexOf = new Map(source.fields.map((x, i) => [x, i]));
  const idOf = (row: number) => (row < extra ? insertIds[row] : edit?.rowIdOf(row - extra));
  const isLoaded = (row: number) => row < extra || source.getRow(row - extra) !== undefined;
  const originalOf = (row: number, column: string): CellValue => {
    if (row < extra) return null;
    return source.getRow(row - extra)?.[indexOf.get(column) ?? -1] ?? null;
  };
  return {
    extra,
    count: source.rowCount + extra,
    idOf,
    isLoaded,
    originalOf,
    valueOf(row, column) {
      if (!isLoaded(row)) return undefined;
      const id = idOf(row);
      const change = id === undefined ? undefined : buffer?.rowOf(id)?.cells[column];
      return change ? change.value : originalOf(row, column);
    },
    write(row, column, type, value, validation) {
      const id = idOf(row)!;
      const values = row < extra ? undefined : source.getRow(row - extra);
      const snapshot = values && Object.fromEntries(source.fields.map((x, i) => [x, values[i] ?? null]));
      const key = row < extra ? undefined : edit!.rowKeyOf?.(row - extra);
      edit!.buffer.setCell(id, column, value, originalOf(row, column), snapshot, key);
      edit!.buffer.markCell(id, column, cellError(value, type, validation));
    },
  };
}

const subscribeNothing = () => () => {};
const zero = () => 0;

/** 読み込んだ行か控えが変わるたびに、読み手を作り直す。 */
export function useRowReader(source: RowSource, edit: GridEditProps | undefined): RowReader {
  const sourceVersion = useSyncExternalStore(source.subscribe, source.getVersion);
  const buffer = edit?.buffer;
  const editVersion = useSyncExternalStore(buffer?.subscribe ?? subscribeNothing, buffer?.getVersion ?? zero);
  return useMemo(() => createRowReader(source, edit), [source, edit, sourceVersion, editVersion]); // eslint-disable-line react-hooks/exhaustive-deps
}
