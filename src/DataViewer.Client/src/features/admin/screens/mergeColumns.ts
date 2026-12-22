import {
  editOf,
  aggregatesFor,
  hasFilterMarker,
  type ColumnType,
  type PreviewColumn,
  type ScreenColumn,
  type ScreenConfig,
  type ScreenPreview,
} from './screenTypes';

const WIDTHS: Record<ColumnType, number> = { text: 140, number: 110, date: 110, dateTime: 150, boolean: 90 };

export interface ColumnsDiff {
  added: string[];
  removed: string[];
  changed: { name: string; before: ColumnType; after: ColumnType }[];
  /** 画像など、画面に出せない型の列。 */
  unsupported: string[];
}

/** 管理者がわざと変えた型か、DB の型が変わったのかを見分ける。 */
function isTypeChanged(column: ScreenColumn, found: PreviewColumn): boolean {
  if (column.type === found.type) {
    return false;
  }
  const isDate = (type: ColumnType) => type === 'date' || type === 'dateTime';
  const isChosen = (isDate(column.type) && isDate(found.type)) || (column.type === 'boolean' && found.type === 'number');
  return !isChosen && (column.dbType !== found.dbType || found.type === 'text');
}

/** 今の列と、試し実行で見つかった列の違い。 */
export function diffColumns(columns: ScreenColumn[], preview: ScreenPreview): ColumnsDiff {
  const found = new Map(preview.columns.filter((x) => x.isSupported).map((x) => [x.name, x]));
  const names = new Set(columns.map((x) => x.name));
  return {
    added: [...found.keys()].filter((x) => !names.has(x)),
    removed: columns.filter((x) => !found.has(x.name)).map((x) => x.name),
    changed: columns.flatMap((x) => {
      const next = found.get(x.name);
      return next && isTypeChanged(x, next) ? [{ name: x.name, before: x.type, after: next.type }] : [];
    }),
    unsupported: preview.columns.filter((x) => !x.isSupported).map((x) => x.name),
  };
}

/** 試し実行の結果を列に反映する。残る列の表示名、幅、順番などは変えない。 */
export function mergeColumns(
  config: ScreenConfig,
  preview: ScreenPreview,
): Pick<ScreenConfig, 'source' | 'columns' | 'initialSort' | 'restrictions'> {
  const found = new Map(preview.columns.filter((x) => x.isSupported).map((x) => [x.name, x]));
  const { added, changed } = diffColumns(config.columns, preview);
  const hasMarker = hasFilterMarker(config.source);

  const kept = config.columns.flatMap((column): ScreenColumn[] => {
    const next = found.get(column.name);
    if (!next) {
      return [];
    }
    const dbType = next.dbType;
    if (!changed.some((x) => x.name === column.name)) {
      return [{ ...column, dbType }];
    }
    const canKeep = column.aggregate && aggregatesFor(next.type).includes(column.aggregate);
    return [{ ...column, dbType, type: next.type, format: null, aggregate: canKeep ? column.aggregate : null }];
  });
  const columns = [
    ...kept,
    ...added.map((name): ScreenColumn => {
      const { type, dbType, sortable, filterable } = found.get(name)!;
      return {
        name,
        label: name,
        type,
        dbType,
        format: null,
        width: WIDTHS[type],
        visible: true,
        pinned: false,
        // 内側の列名を書くまでは、条件に使えない
        filterable: filterable && !hasMarker,
        sortable,
        filterExpression: null,
        options: null,
        aggregate: null,
        editable: true,
        validation: null,
      };
    }),
  ];

  const keep = keepOnly(columns.map((x) => x.name));
  const keyColumns = keep(config.source.keyColumns);
  return {
    columns,
    source: { ...config.source, keyColumns: keyColumns.length > 0 ? keyColumns : keep(preview.suggestedKeyColumns) },
    ...withoutLostColumns(config, columns),
  };
}

const keepOnly = (names: string[]) => (list: string[]) => list.filter((x) => names.includes(x));

/** なくなった列や、並べ替えできなくなった列を、並び順と制限から外す。 */
export function withoutLostColumns(
  config: ScreenConfig,
  columns: ScreenColumn[],
): Pick<ScreenConfig, 'initialSort' | 'restrictions' | 'edit'> {
  const { initialSort, restrictions } = config;
  const keep = keepOnly(columns.map((x) => x.name));
  const edit = editOf(config);
  return {
    edit: edit.versionColumn && !columns.some((x) => x.name === edit.versionColumn) ? { ...edit, versionColumn: null } : edit,
    initialSort: initialSort.filter((x) => columns.some((c) => c.name === x.column && c.sortable)),
    restrictions: restrictions.map((x) => ({
      ...x,
      hiddenColumns: keep(x.hiddenColumns),
      readOnlyColumns: keep(x.readOnlyColumns),
    })),
  };
}
