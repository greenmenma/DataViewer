import {
  editOf,
  ganttOf,
  type GanttColorRule,
  type ScreenGantt,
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
  /** 列名のままの表示名を、DB のコメントに変える列。 */
  labeled: { name: string; label: string }[];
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

/** DB のコメント。なければ列名。 */
const labelOf = ({ name, comment }: PreviewColumn) => comment || name;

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
    // 管理者が直した表示名は変えない
    labeled: columns.flatMap(({ name, label }) => {
      const next = found.get(name);
      return next && label === name && labelOf(next) !== name ? [{ name, label: labelOf(next) }] : [];
    }),
    unsupported: preview.columns.filter((x) => !x.isSupported).map((x) => x.name),
  };
}

/** 試し実行の結果を列に反映する。残る列の幅、順番などと、管理者が直した表示名は変えない。 */
export function mergeColumns(
  config: ScreenConfig,
  preview: ScreenPreview,
): Pick<ScreenConfig, 'source' | 'columns' | 'initialSort' | 'restrictions'> {
  const found = new Map(preview.columns.filter((x) => x.isSupported).map((x) => [x.name, x]));
  const { added, changed, labeled } = diffColumns(config.columns, preview);
  const hasMarker = hasFilterMarker(config.source);

  const kept = config.columns.flatMap((column): ScreenColumn[] => {
    const next = found.get(column.name);
    if (!next) {
      return [];
    }
    const dbType = next.dbType;
    const label = labeled.find((x) => x.name === column.name)?.label ?? column.label;
    if (!changed.some((x) => x.name === column.name)) {
      return [{ ...column, label, dbType }];
    }
    const canKeep = column.aggregate && aggregatesFor(next.type).includes(column.aggregate);
    return [{ ...column, label, dbType, type: next.type, format: null, aggregate: canKeep ? column.aggregate : null }];
  });
  const columns = [
    ...kept,
    ...added.map((name): ScreenColumn => {
      const next = found.get(name)!;
      const { type, dbType, sortable, filterable } = next;
      return {
        name,
        label: labelOf(next),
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
        display: null,
        link: null,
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
): Pick<ScreenConfig, 'initialSort' | 'restrictions' | 'edit'> & { gantt: ScreenGantt } {
  const { initialSort, restrictions } = config;
  const keep = keepOnly(columns.map((x) => x.name));
  const edit = editOf(config);
  return {
    edit: edit.versionColumn && !columns.some((x) => x.name === edit.versionColumn) ? { ...edit, versionColumn: null } : edit,
    gantt: ganttWithout(ganttOf(config), new Set(columns.map((x) => x.name))),
    initialSort: initialSort.filter((x) => columns.some((c) => c.name === x.column && c.sortable)),
    restrictions: restrictions.map((x) => ({
      ...x,
      hiddenColumns: keep(x.hiddenColumns),
      readOnlyColumns: keep(x.readOnlyColumns),
    })),
  };
}

/** なくなった列を空にして、保存の検査で気付けるようにする。ラベルは出さないだけなので外す。 */
function ganttWithout(gantt: ScreenGantt, names: Set<string>): ScreenGantt {
  const keep = (name: string) => (names.has(name) ? name : '');
  const rules = (list: GanttColorRule[]) => list.map((x) => ({ ...x, column: keep(x.column) }));
  return {
    ...gantt,
    bars: gantt.bars.map((x) => ({
      ...x,
      start: keep(x.start),
      end: keep(x.end),
      label: x.label && names.has(x.label) ? x.label : null,
      colorRules: rules(x.colorRules),
    })),
    milestones: gantt.milestones.map((x) => ({ ...x, date: keep(x.date), colorRules: rules(x.colorRules) })),
  };
}
