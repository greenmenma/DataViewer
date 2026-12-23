/** 用紙の余白（mm）。print.css の @page と合わせる。 */
export const PAGE_MARGIN_MM = 10;

const PAPER_MM = { A4: [297, 210], A3: [420, 297] } as const;

/** 縮めてよい下限。 */
export const MIN_SCALE = 0.6;

export type Paper = keyof typeof PAPER_MM;
export type Orientation = 'landscape' | 'portrait';

/** 余白を除いた用紙の幅（px、96dpi）。A4 横 1047、A4 縦 718、A3 横 1512、A3 縦 1047。 */
export function paperWidth(paper: Paper, orientation: Orientation): number {
  const [long, short] = PAPER_MM[paper];
  const mm = (orientation === 'landscape' ? long : short) - PAGE_MARGIN_MM * 2;
  return Math.round((mm / 25.4) * 96);
}

export interface ColumnGroup {
  columns: string[];
  /** 列の幅に掛ける割合。 */
  scale: number;
}

interface LayoutColumn {
  name: string;
  width: number;
  pinned: boolean;
}

/**
 * 列を用紙に割り当てる。fit なら 60% まで縮める。それでも入らなければ列を分け、固定した列は各まとまりの左に繰り返す。
 * @param reserved 最後のまとまりの右に取る幅（ガント）。
 */
export function layoutColumns(columns: LayoutColumn[], available: number, fit: boolean, reserved: number): ColumnGroup[] {
  const total = columns.reduce((sum, x) => sum + x.width, 0);
  const room = available - reserved;
  if (total <= room) return [{ columns: columns.map((x) => x.name), scale: 1 }];
  if (fit && total * MIN_SCALE <= room) return [{ columns: columns.map((x) => x.name), scale: room / total }];

  // 分けるときも、縮めてよいなら下限まで縮めてページを減らす
  const scale = fit ? MIN_SCALE : 1;
  const pinned = columns.filter((x) => x.pinned);
  const rest = columns.filter((x) => !x.pinned);
  const pinnedWidth = pinned.reduce((sum, x) => sum + x.width, 0) * scale;
  const groups: LayoutColumn[][] = [];
  let current: LayoutColumn[] = [];
  let width = pinnedWidth;
  for (const column of rest) {
    const next = column.width * scale;
    // 1 列だけで入らなくても、その列だけのまとまりにする（無限に分けない）
    if (current.length > 0 && width + next > available) {
      groups.push(current);
      current = [];
      width = pinnedWidth;
    }
    current.push(column);
    width += next;
  }
  groups.push(current);

  // 最後のまとまりにガントの幅を取る。入らなければ、列を新しいまとまりへ送る
  const widthOf = (group: LayoutColumn[]) => pinnedWidth + group.reduce((sum, x) => sum + x.width * scale, 0);
  while (reserved > 0 && groups.at(-1)!.length > 1 && widthOf(groups.at(-1)!) + reserved > available) {
    const last = groups.at(-1)!;
    const moved: LayoutColumn[] = [];
    while (last.length > 1 && widthOf(last) + reserved > available) moved.unshift(last.pop()!);
    groups.push(moved);
  }

  const pinnedNames = pinned.map((x) => x.name);
  const pinnedRaw = pinned.reduce((sum, x) => sum + x.width, 0);
  return groups.map((group, i) => {
    // 1 列だけで用紙より広いまとまりは、右側が切れないよう、そのまとまりだけ用紙に合わせて縮める
    const room = i === groups.length - 1 ? available - reserved : available;
    const raw = pinnedRaw + group.reduce((sum, x) => sum + x.width, 0);
    return { columns: [...pinnedNames, ...group.map((x) => x.name)], scale: raw * scale > room ? room / raw : scale };
  });
}
