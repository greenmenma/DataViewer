/** 一覧の行を指す名前。既存の行はサーバーが返す行の番号（読み直しても変わらない）、追加した行は 'new:' + 連番。 */
export type RowId = string;

export interface CellChange {
  value: string | null;
  original: string | null;
}

export interface RowEdit {
  id: RowId;
  kind: 'update' | 'insert' | 'delete';
  cells: Record<string, CellChange>;
  /** 最初に変えたときの、行のすべての値。SQL で更新する画面で、元の値として送る。 */
  row?: Readonly<Record<string, string | null>>;
  /** 保存に使う行の印。既存の行だけ。 */
  key?: string;
  /** 削除の印を付ける前の変更。削除の印を外すと戻す。 */
  before?: Record<string, CellChange>;
}

export interface EditError {
  id: RowId;
  /** null なら行全体の問題。 */
  column: string | null;
  message: string;
}

/** 行全体の問題を入れるときの列の名前。 */
const ROW = '';

const NO_ERRORS: Readonly<Record<string, string>> = Object.freeze({});

/**
 * 保存していない変更の控え。行のデータとは別に、行の名前で持つ。
 * 行がメモリから外れて読み直されても、控えは残る。
 */
export class EditBuffer {
  #rows = new Map<RowId, RowEdit>();
  #errors = new Map<RowId, Record<string, string>>();
  #inserted = 0;
  #version = 0;
  readonly #listeners = new Set<() => void>();

  /** 保存していない行の数。 */
  get size(): number {
    return this.#rows.size;
  }

  /** 控えが変わるたびに増える。 */
  get version(): number {
    return this.#version;
  }

  readonly getVersion = () => this.#version;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.#listeners.add(listener);
    return () => this.#listeners.delete(listener);
  };

  /** その行の控え。同じ内容なら同じものを返す。 */
  rowOf(id: RowId): RowEdit | undefined {
    return this.#rows.get(id);
  }

  /** 追加した行の名前。追加した順。 */
  insertedIds(): RowId[] {
    return [...this.#rows.values()].filter((x) => x.kind === 'insert').map((x) => x.id);
  }

  /** セルの値を変える。元の値に戻したら、変更として残さない。空の文字は NULL として扱う。 */
  setCell(
    id: RowId,
    column: string,
    value: string | null,
    original: string | null,
    row?: Readonly<Record<string, string | null>>,
    key?: string,
  ): void {
    const next = value === '' ? null : value;
    const existing = this.#rows.get(id);
    if (existing?.kind === 'delete') return;
    const first = existing?.cells[column]?.original ?? (existing?.cells[column] ? null : original);
    const cells = { ...existing?.cells };
    const kind = existing?.kind ?? 'update';
    // 追加した行は、元の値がない
    // 空文字の元の値は、空の入力（NULL）と同じとみなす
    if (kind === 'insert' ? next === null : next === (first === '' ? null : first)) {
      delete cells[column];
    } else {
      cells[column] = { value: next, original: kind === 'insert' ? null : first };
    }
    if (kind === 'update' && Object.keys(cells).length === 0) {
      this.#rows.delete(id);
      this.#errors.delete(id);
    } else {
      const snapshot = existing?.row ?? (kind === 'update' ? row : undefined);
      const rowKey = existing?.key ?? (kind === 'update' ? key : undefined);
      this.#rows.set(id, { id, kind, cells, ...(snapshot && { row: snapshot }), ...(rowKey && { key: rowKey }) });
    }
    this.#clearError(id, column);
    this.#changed();
  }

  /**
   * ほかの人の変更を受け入れる。元の値を相手の値にし、value を渡せば値も変える。
   * 値が新しい元の値と同じになったセルは、変更として残さない。
   */
  rebase(id: RowId, column: string, original: string | null, value?: string | null): void {
    const row = this.#rows.get(id);
    if (row?.kind === 'delete' && row.row) {
      // 削除する行は、元の値（競合の確認に使う）だけを相手の値にする
      this.#rows.set(id, { ...row, row: { ...row.row, [column]: original } });
      this.#changed();
      return;
    }
    const cell = row?.cells[column];
    if (!row || !cell) return;
    const next = value === undefined ? cell.value : value;
    const cells = { ...row.cells };
    if (next === original) delete cells[column];
    else cells[column] = { value: next, original };
    const snapshot = row.row && { ...row.row, [column]: original };
    if (row.kind === 'update' && Object.keys(cells).length === 0) {
      this.#rows.delete(id);
      this.#errors.delete(id);
    } else {
      this.#rows.set(id, { ...row, cells, ...(snapshot && { row: snapshot }) });
    }
    this.#clearError(id, column);
    this.#changed();
  }

  addRow(): RowId {
    this.#inserted += 1;
    const id = `new:${this.#inserted}`;
    this.#rows.set(id, { id, kind: 'insert', cells: {} });
    this.#changed();
    return id;
  }

  /** 保存に使う行の印を差し替える（版の列が変わったとき）。 */
  setKey(id: RowId, key: string): void {
    const row = this.#rows.get(id);
    if (row && row.kind !== 'insert') this.#rows.set(id, { ...row, key });
  }

  /** 行を削除する印を付ける。追加した行なら、控えから消す。row は、競合の確認に使う元の値。 */
  deleteRow(id: RowId, key?: string, row?: Readonly<Record<string, string | null>>): void {
    const existing = this.#rows.get(id);
    if (existing?.kind === 'insert') {
      this.#rows.delete(id);
    } else {
      const rowKey = key ?? existing?.key;
      const snapshot = existing?.row ?? row;
      const before = existing?.kind === 'update' ? existing.cells : undefined;
      this.#rows.set(id, {
        id, kind: 'delete', cells: {}, ...(snapshot && { row: snapshot }), ...(rowKey && { key: rowKey }), ...(before && { before }),
      });
    }
    this.#errors.delete(id);
    this.#changed();
  }

  /** 削除の印を外す。 */
  restoreRow(id: RowId): void {
    const row = this.#rows.get(id);
    if (row?.kind !== 'delete') return;
    if (row.before && Object.keys(row.before).length > 0) {
      const { before, ...rest } = row;
      this.#rows.set(id, { ...rest, kind: 'update', cells: before });
    } else {
      this.#rows.delete(id);
    }
    this.#errors.delete(id);
    this.#changed();
  }

  /** 保存できた行を控えから外す。 */
  remove(ids: Iterable<RowId>): void {
    for (const id of ids) {
      this.#rows.delete(id);
      this.#errors.delete(id);
    }
    this.#changed();
  }

  undoAll(): void {
    this.#rows = new Map();
    this.#errors = new Map();
    this.#changed();
  }

  edits(): RowEdit[] {
    return [...this.#rows.values()];
  }

  /** 保存できなかった理由を、行とセルに付ける。前の印は消す。 */
  markErrors(errors: EditError[]): void {
    this.#errors = new Map();
    for (const { id, column, message } of errors) {
      this.#errors.set(id, { ...this.#errors.get(id), [column ?? ROW]: message });
    }
    this.#changed();
  }

  /** 1 つのセルの入力の問題を付ける。message がなければ外す。 */
  markCell(id: RowId, column: string, message: string | undefined): void {
    if (message) this.#errors.set(id, { ...this.#errors.get(id), [column]: message });
    else this.#clearError(id, column);
    this.#changed();
  }

  /** column を省くと行全体の問題。 */
  errorOf(id: RowId, column?: string): string | undefined {
    return this.#errors.get(id)?.[column ?? ROW];
  }

  /** その行の問題を列の名前で引けるもの。同じ内容なら同じものを返す。 */
  rowErrors(id: RowId): Readonly<Record<string, string>> {
    return this.#errors.get(id) ?? NO_ERRORS;
  }

  #clearError(id: RowId, column: string) {
    const errors = this.#errors.get(id);
    if (!errors || !(column in errors)) return;
    const { [column]: _, ...rest } = errors;
    if (Object.keys(rest).length > 0) this.#errors.set(id, rest);
    else this.#errors.delete(id);
  }

  #changed() {
    this.#version += 1;
    for (const listener of this.#listeners) listener();
  }
}
