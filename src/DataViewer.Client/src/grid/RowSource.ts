/** DB の値。桁落ちを防ぐため、数値も文字列で持つ。 */
export type CellValue = string | null;

export interface RowBlock {
  rows: CellValue[][];
  /** 続きを取るための位置。なければ、続きは行番号で取る。 */
  nextAfter: string | null;
  hasMore: boolean;
  /** 値の代わりに見せる文字。列の名前ごとに、この行にある値の分だけ。 */
  labels?: Record<string, Record<string, string>> | null;
}

/** 列の名前ごとの、値から見せる文字への対応。 */
export type ValueLabels = Record<string, ReadonlyMap<string, string>>;

export type LoadBlock = (
  request: { offset: number; limit: number; after: string | null },
  signal: AbortSignal,
) => Promise<RowBlock>;

export interface RowFailure {
  offset: number;
  limit: number;
  error: unknown;
}

interface RowSourceOptions {
  /** 行の値が並ぶ順の、列の名前。 */
  fields: readonly string[];
  load: LoadBlock;
  /** 1 回に取る行数。 */
  blockSize: number;
  /** 表示する行数の上限。 */
  maxRows: number;
}

/** 見えている単位の前後に、これだけ残す。 */
const KEEP_BLOCKS = 5;

/** 素早いスクロールでは、止まってからこれだけ待って取りに行く。 */
const SETTLE_MS = 80;

/** 一覧の行を、見えている範囲だけ少しずつ取得して持つ。 */
export class RowSource {
  readonly fields: readonly string[];
  readonly #load: LoadBlock;
  readonly #blockSize: number;
  readonly #maxRows: number;
  readonly #blocks = new Map<number, CellValue[][]>();
  /** 単位ごとの、取り始める位置。行を捨てた後も残し、戻ったときに使う。 */
  readonly #positions = new Map<number, string>();
  readonly #loading = new Map<number, AbortController>();
  readonly #listeners = new Set<() => void>();
  #first = 0;
  #last = 0;
  #total: number | null = null;
  /** 最後の行まで読んで分かった行数。 */
  #end: number | null = null;
  /** 続きがあると分かっている行数。 */
  #reached = 0;
  /** 取得できなかった単位と、その理由。再試行するまで取り直さない。 */
  readonly #failed = new Map<number, unknown>();
  #timer: ReturnType<typeof setTimeout> | undefined;
  #labels: ValueLabels = {};
  #version = 0;
  #isDisposed = false;

  constructor({ fields, load, blockSize, maxRows }: RowSourceOptions) {
    this.fields = fields;
    this.#load = load;
    this.#blockSize = blockSize;
    this.#maxRows = maxRows;
  }

  get rowCount(): number {
    return Math.min(this.#maxRows, this.#end ?? Math.max(this.#total ?? 0, this.#reached));
  }

  /** 読んだ行の値の代わりに見せる文字。増えたときだけ、新しいものに替わる。 */
  get labels(): ValueLabels {
    return this.#labels;
  }

  /** 最後の行まで読み終えたか。 */
  get isLoaded(): boolean {
    return this.#end !== null;
  }

  get error(): unknown {
    return this.failures[0]?.error ?? null;
  }

  /** 取得できなかった範囲。上の行から順に並ぶ。 */
  get failures(): RowFailure[] {
    return [...this.#failed]
      .sort(([a], [b]) => a - b)
      .map(([index, error]) => ({ offset: index * this.#blockSize, limit: this.#blockSize, error }));
  }

  /** 見えている範囲を知らせる。 */
  setRange(first: number, last: number): void {
    this.#first = Math.max(0, first);
    this.#last = Math.max(this.#first, Math.min(last, this.#maxRows - 1));
    clearTimeout(this.#timer);
    // 続きを読むだけなら待たない。離れた位置なら、通り過ぎるだけの行を取らないように待つ
    const next = this.#visible().find((x) => !this.#blocks.has(x) && !this.#loading.has(x));
    if (next === undefined || next === 0 || this.#positions.has(next)) {
      this.#update();
    } else {
      this.#timer = setTimeout(() => this.#update(), SETTLE_MS);
    }
  }

  setTotal(total: number): void {
    this.#total = total;
    this.#notify();
  }

  /** まだ取得していなければ undefined。 */
  getRow(index: number): CellValue[] | undefined {
    return this.#blocks.get(Math.floor(index / this.#blockSize))?.[index % this.#blockSize];
  }

  /** 読み込み済みの行から、条件に合う最初の行を探す。 */
  findRow(match: (row: readonly CellValue[]) => boolean): readonly CellValue[] | undefined {
    for (const rows of this.#blocks.values()) {
      const found = rows.find(match);
      if (found) return found;
    }
    return undefined;
  }

  /** 読み込んだ行を書き換える。update が undefined を返した行はそのまま。 */
  updateRows(update: (row: CellValue[]) => CellValue[] | undefined): void {
    let isChanged = false;
    for (const rows of this.#blocks.values()) {
      rows.forEach((row, i) => {
        const next = update(row);
        if (next) {
          rows[i] = next;
          isChanged = true;
        }
      });
    }
    if (isChanged) this.#notify();
  }

  retry(): void {
    this.#failed.clear();
    this.#notify();
    this.#update();
  }

  subscribe = (listener: () => void): (() => void) => {
    this.#listeners.add(listener);
    return () => void this.#listeners.delete(listener);
  };

  getVersion = (): number => this.#version;

  dispose(): void {
    this.#isDisposed = true;
    clearTimeout(this.#timer);
    this.#loading.forEach((x) => x.abort());
    this.#loading.clear();
    this.#listeners.clear();
  }

  #visible(): number[] {
    const first = Math.floor(this.#first / this.#blockSize);
    const last = Math.floor(this.#last / this.#blockSize);
    const end = this.#end === null ? Infinity : Math.max(0, Math.ceil(this.#end / this.#blockSize) - 1);
    return Array.from({ length: last - first + 1 }, (_, i) => first + i).filter((x) => x <= end);
  }

  #update(): void {
    if (this.#isDisposed) return;
    const visible = this.#visible();
    const isNear = (x: number) => x >= visible[0]! - KEEP_BLOCKS && x <= visible.at(-1)! + KEEP_BLOCKS;
    if (visible.length > 0) {
      for (const index of this.#blocks.keys()) {
        if (!isNear(index)) this.#blocks.delete(index);
      }
      for (const [index, controller] of this.#loading) {
        if (!isNear(index)) {
          controller.abort();
          this.#loading.delete(index);
        }
      }
    }
    for (const index of visible) {
      if (this.#blocks.has(index) || this.#loading.has(index) || this.#failed.has(index)) continue;
      // 前の単位を読んでいる間は待ち、届いた位置から続ける
      if (!this.#positions.has(index) && this.#loading.has(index - 1)) continue;
      void this.#fetch(index);
    }
  }

  async #fetch(index: number): Promise<void> {
    const controller = new AbortController();
    this.#loading.set(index, controller);
    const offset = index * this.#blockSize;
    const limit = Math.min(this.#blockSize, this.#maxRows - offset);
    try {
      const block = await this.#load({ offset, limit, after: this.#positions.get(index) ?? null }, controller.signal);
      if (controller.signal.aborted) return;
      this.#blocks.set(index, block.rows);
      this.#addLabels(block.labels);
      if (block.nextAfter !== null) this.#positions.set(index + 1, block.nextAfter);
      const read = offset + block.rows.length;
      if (block.hasMore) {
        this.#reached = Math.max(this.#reached, read + this.#blockSize);
      } else if (block.rows.length > 0 || index === 0) {
        this.#end = read;
      } else {
        // 件数を数えた後に行が減り、この単位には何もなかった
        this.#end = Math.min(this.#end ?? Infinity, offset);
      }
    } catch (error) {
      if (controller.signal.aborted) return;
      this.#failed.set(index, error);
    }
    this.#loading.delete(index);
    this.#notify();
    this.#update();
  }

  #addLabels(added: RowBlock['labels']): void {
    const changed = Object.entries(added ?? {}).filter(([name, labels]) =>
      Object.entries(labels).some(([value, label]) => this.#labels[name]?.get(value) !== label),
    );
    if (changed.length === 0) return;
    this.#labels = {
      ...this.#labels,
      ...Object.fromEntries(changed.map(([name, labels]) => [name, new Map([...(this.#labels[name] ?? []), ...Object.entries(labels)])])),
    };
  }

  #notify(): void {
    this.#version++;
    this.#listeners.forEach((x) => x());
  }
}
