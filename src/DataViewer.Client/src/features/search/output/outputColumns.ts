import type { GridLayoutData, SearchScreen } from '../types';

/**
 * 出力・印刷する列を、表示設定の順に並べる。
 * 「すべての列」は本人に見える列すべてで、表示設定にない列は画面の定義の順で後ろに付ける。
 */
export function outputColumns(screen: SearchScreen, layout: GridLayoutData, scope: 'visible' | 'all'): string[] {
  const known = new Set(screen.columns.map((x) => x.name));
  const ordered = layout.columns.filter((x) => known.has(x.name) && (scope === 'all' || x.visible)).map((x) => x.name);
  if (scope === 'visible') return ordered;
  const listed = new Set(ordered);
  return [...ordered, ...screen.columns.filter((x) => !listed.has(x.name)).map((x) => x.name)];
}
