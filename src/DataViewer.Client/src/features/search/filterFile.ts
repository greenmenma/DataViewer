import { splitFilter } from '../../ui/filter/prepare';
import type { FilterColumn, FilterCondition, FilterGroup, FilterNode } from '../../ui/filter/types';

export interface FilterFile {
  app: 'DataViewer';
  kind: 'filter';
  schemaVersion: 1;
  screenName: string;
  name: string;
  filter: FilterGroup;
}

export const MAX_FILE_SIZE = 1024 * 1024;

export function writeFilterFile(screenName: string, name: string, filter: FilterGroup): string {
  const file: FilterFile = { app: 'DataViewer', kind: 'filter', schemaVersion: 1, screenName, name, filter };
  return JSON.stringify(file, null, 2);
}

/** @throws 形が違えば、画面に出せる理由を持つ Error */
export function readFilterFile(text: string, columns: FilterColumn[]): { filter: FilterGroup; missing: FilterCondition[] } {
  let file: Partial<FilterFile> | null;
  try {
    file = JSON.parse(text) as Partial<FilterFile> | null;
  } catch {
    throw new Error('ファイルを読み取れません。書き出したファイルを、そのまま選んでください。');
  }
  if (file?.app !== 'DataViewer' || file.kind !== 'filter') {
    throw new Error('検索条件のファイルではありません。');
  }
  if (file.schemaVersion !== 1) {
    throw new Error('新しい版で書き出したファイルのため、取り込めません。');
  }
  const filter = readNode(file.filter);
  if (filter.kind !== 'group') throw broken();
  return splitFilter(filter, columns);
}

const broken = () => new Error('ファイルの中の条件が壊れています。');

function readNode(node: unknown): FilterNode {
  if (typeof node !== 'object' || node === null) throw broken();
  const { kind, op, items, column, operator, values } = node as Record<string, unknown>;
  if (kind === 'group' && (op === 'and' || op === 'or') && Array.isArray(items)) {
    return { kind, op, items: items.map(readNode) };
  }
  if (
    kind === 'condition' &&
    typeof column === 'string' &&
    typeof operator === 'string' &&
    Array.isArray(values) &&
    values.every((x) => typeof x === 'string')
  ) {
    return { kind, column, operator, values };
  }
  throw broken();
}
