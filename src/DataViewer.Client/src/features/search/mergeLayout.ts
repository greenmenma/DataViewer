import type { GridLayoutData, LayoutColumn, SearchScreen } from './types';

/**
 * 保存した表示設定を、今の画面の列に合わせる。
 * 増えた列は、管理者が決めた並びで直前にある列の後ろに入れる。
 * @param saved null なら管理者が決めた初期状態
 */
export function mergeLayout(
  { columns, initialSort, gantt }: Pick<SearchScreen, 'columns' | 'initialSort'> & { gantt?: SearchScreen['gantt'] },
  saved: GridLayoutData | null,
): GridLayoutData {
  const byName = new Map(columns.map((x) => [x.name, x]));
  const merged = (saved?.columns ?? []).filter((x) => byName.has(x.name));
  columns.forEach(({ name, visible, width }, i) => {
    if (merged.some((x) => x.name === name)) return;
    const previous = merged.findIndex((x) => x.name === columns[i - 1]?.name);
    merged.splice(previous + 1, 0, { name, visible, width });
  });

  const isPinned = (x: LayoutColumn) => byName.get(x.name)!.pinned;
  const arranged = [...merged.filter(isPinned), ...merged.filter((x) => !isPinned(x))];
  return {
    columns: arranged.some((x) => x.visible) ? arranged : arranged.map((x, i) => (i === 0 ? { ...x, visible: true } : x)),
    sort: (saved?.sort ?? initialSort).filter((x) => byName.get(x.column)?.sortable),
    // ガントのない画面では残さない
    ...(gantt && saved?.gantt && { gantt: saved.gantt }),
  };
}

/** @param before この列の前へ動かす。null なら最後へ。 */
export function moveColumn(layout: GridLayoutData, name: string, before: string | null): GridLayoutData {
  const moved = layout.columns.find((x) => x.name === name);
  if (!moved || name === before) return layout;
  const rest = layout.columns.filter((x) => x !== moved);
  const index = before === null ? rest.length : rest.findIndex((x) => x.name === before);
  return { ...layout, columns: rest.toSpliced(index, 0, moved) };
}
