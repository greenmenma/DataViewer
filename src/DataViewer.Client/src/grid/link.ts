import { getBasePath } from '../app/basePath';
import type { CellValue } from './RowSource';

const PLACEHOLDER = /\{([^{}]+)\}/g;

/** リンクの URL に使う列の名前。 */
export const columnsOfLink = (url: string): string[] => [...new Set([...url.matchAll(PLACEHOLDER)].map((x) => x[1]!))];

/**
 * 行の値を当てはめた、開く先。値が空の列を使うときと、開いてよい URL でないときは undefined。
 * @param valueOf 列の名前から、行の値を返す
 */
export function hrefOf(url: string, valueOf: (column: string) => CellValue | undefined): string | undefined {
  const columns = columnsOfLink(url);
  if (columns.some((x) => !valueOf(x))) {
    return undefined;
  }
  if (columns.length === 1 && url === `{${columns[0]}}`) {
    // 値そのものが URL の列。「javascript:」などを開かせない
    const value = valueOf(columns[0]!)!.trim();
    return /^https?:\/\//i.test(value) ? value : undefined;
  }
  const filled = url.replace(PLACEHOLDER, (_, name: string) => encodeURIComponent(valueOf(name)!.trim()));
  const base = getBasePath();
  return filled.startsWith('/') && base !== '/' ? base + filled : filled;
}
