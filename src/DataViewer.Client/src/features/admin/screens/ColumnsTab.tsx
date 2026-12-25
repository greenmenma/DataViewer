import { memo, useCallback, useContext, useEffect, useRef, useState, type DragEvent } from 'react';
import { FieldErrorsContext } from '../../../ui/Field';
import { FILTER_THRESHOLD, ListFilter, matchesText } from '../../../ui/ListFilter';
import { ListInput } from '../../../ui/ListInput';
import { SqlEditor } from '../../../ui/SqlEditor';
import { withoutLostColumns } from './mergeColumns';
import {
  AGGREGATE_NAMES,
  aggregatesFor,
  canFormat,
  hasFilterMarker,
  TYPE_NAMES,
  editOf,
  type Aggregate,
  type ColumnDisplay,
  type ColumnLink,
  type ColumnType,
  type DisplaySource,
  type ColumnValidation,
  type OptionItem,
  type ScreenColumn,
} from './screenTypes';
import { ConnectionSelect } from '../shared/ConnectionSelect';
import { NumberInput, type ScreenTabProps } from './SourceTab';

const FORMATS: Partial<Record<ColumnType, string[]>> = {
  number: ['#,##0', '#,##0.00', '0', '0.0%'],
  date: ['yyyy/MM/dd', 'yyyy年M月d日', 'MM/dd'],
  dateTime: ['yyyy/MM/dd HH:mm', 'yyyy/MM/dd HH:mm:ss', 'yyyy/MM/dd'],
};

type DropSide = 'before' | 'after';

/** 列を、ほかの列の前か後ろへ移した一覧を返す。 */
function moveColumn(columns: ScreenColumn[], name: string, target: string, side: DropSide): ScreenColumn[] {
  const moving = columns.find((x) => x.name === name);
  if (!moving || name === target) {
    return columns;
  }
  const rest = columns.filter((x) => x !== moving);
  return rest.toSpliced(rest.findIndex((x) => x.name === target) + (side === 'after' ? 1 : 0), 0, moving);
}

/** 列ごとの見せ方。よく変える項目は行に並べ、残りは「詳細」に入れる。 */
export function ColumnsTab({ value, change }: ScreenTabProps) {
  const { columns } = value;
  const hasMarker = hasFilterMarker(value.source);
  const edit = editOf(value);
  const lockOf = (name: string) =>
    value.source.keyColumns.includes(name)
      ? '行を一意にする列は、行を追加するときだけ入力できます。'
      : edit.plan?.generatedColumns.includes(name)
        ? '計算列や自動採番など、DB が値を決める列です。'
        : edit.plan?.readOnlyColumns.includes(name)
          ? '長い文字の列は、一覧では編集できません。'
          : undefined;

  // 列が 300 個あっても入力が遅れないよう、変えた行だけを描き直す
  const latest = useRef({ value, change });
  useEffect(() => {
    latest.current = { value, change };
  });
  const apply = useCallback((edit: (columns: ScreenColumn[]) => ScreenColumn[]) => {
    const { value: current, change: send } = latest.current;
    const next = edit(current.columns);
    const { source } = current;
    send({
      columns: next,
      ...withoutLostColumns(current, next),
      source: { ...source, keyColumns: source.keyColumns.filter((x) => next.some((c) => c.name === x)) },
    });
  }, []);

  const { errors } = useContext(FieldErrorsContext);
  const [query, setQuery] = useState('');
  const [dragging, setDragging] = useState<string>();
  const [drop, setDrop] = useState<{ name: string; side: DropSide }>();
  const hasFilter = columns.length > FILTER_THRESHOLD;
  const isFiltering = hasFilter && query.trim() !== '';
  // 誤りのある列は、絞り込んでいても隠さない
  const shown = columns
    .map((column, index) => ({ column, index }))
    .filter(
      ({ column, index }) =>
        !isFiltering || matchesText(query, column.name, column.label) || Object.keys(errors).some((x) => x.startsWith(`columns[${index}].`)),
    );
  const visibleCount = shown.filter((x) => x.column.visible).length;
  const setAllVisible = (visible: boolean) => {
    const names = new Set(shown.map((x) => x.column.name));
    apply((list) => list.map((x) => (names.has(x.name) ? { ...x, visible } : x)));
  };

  const dragStart = (e: DragEvent) => {
    const row = (e.target as HTMLElement).closest('tr');
    if (!row?.dataset.column) return;
    e.dataTransfer.effectAllowed = 'move';
    // 文字として渡すと、入力欄に落としたときに列名が入ってしまう
    e.dataTransfer.setData('application/x-dataviewer-column', row.dataset.column);
    e.dataTransfer.setDragImage(row, 12, 16);
    setDragging(row.dataset.column);
  };
  const dragOver = (e: DragEvent) => {
    const row = (e.target as HTMLElement).closest('tr');
    const name = row?.dataset.column;
    if (!dragging || !row || !name) return;
    e.preventDefault();
    const { top, height } = row.getBoundingClientRect();
    const side = e.clientY < top + height / 2 ? 'before' : 'after';
    if (drop?.name !== name || drop.side !== side) {
      setDrop({ name, side });
    }
  };
  const finishDrag = () => {
    setDragging(undefined);
    setDrop(undefined);
  };

  if (columns.length === 0) {
    return (
      <p className="settings-lead">
        まだ列がありません。「検索の定義」で試し実行をして、「列に反映」を押すと、ここに並びます。
      </p>
    );
  }
  return (
    <>
      <p className="settings-lead">
        上から順に、一覧の左から並びます。左端の印をドラッグしても並べ替えられます。利用者は、自分の一覧だけ順番や幅を変えられます。
        {hasMarker && 'SQL に「{{filter}}」があるため、条件に使う列は「詳細」で内側の列名を入力してください。'}
      </p>
      {hasFilter && (
        <div className="table-tools">
          <ListFilter label="列を絞り込む" placeholder="列名か表示名で探す" value={query} onChange={setQuery} />
          <span className="muted" role="status">
            {isFiltering ? `${columns.length} 列のうち ${shown.length} 列` : `${columns.length} 列`}
          </span>
          {isFiltering && <span className="muted">絞り込みを消すと、並べ替えられます。</span>}
        </div>
      )}
      <div className="table-scroll">
        <table className="table column-table">
          <thead>
            <tr>
              <th>列名</th>
              <th>表示名</th>
              <th>型</th>
              <th>幅</th>
              <th>
                <label className="check-all">
                  表示
                  <input
                    type="checkbox"
                    aria-label={isFiltering ? '見つかった列の表示をまとめて切り替える' : 'すべての列の表示をまとめて切り替える'}
                    ref={(x) => {
                      if (x) x.indeterminate = visibleCount > 0 && visibleCount < shown.length;
                    }}
                    disabled={shown.length === 0}
                    checked={shown.length > 0 && visibleCount === shown.length}
                    onChange={(e) => setAllVisible(e.target.checked)}
                  />
                </label>
              </th>
              <th>左に固定</th>
              <th>
                <span className="visually-hidden">操作</span>
              </th>
            </tr>
          </thead>
          <tbody
            onDragStart={dragStart}
            onDragOver={dragOver}
            onDragEnd={finishDrag}
            onDrop={(e) => {
              if (!dragging) return;
              e.preventDefault();
              if (drop) {
                apply((list) => moveColumn(list, dragging, drop.name, drop.side));
              }
              finishDrag();
            }}
          >
            {shown.map(({ column: x, index: i }) => (
              <Row
                key={x.name}
                column={x}
                index={i}
                isLast={i === columns.length - 1}
                canMove={!isFiltering}
                drop={dragging && dragging !== x.name && drop?.name === x.name ? drop.side : undefined}
                hasMarker={hasMarker}
                isEditing={edit.enabled}
                lock={lockOf(x.name)}
                apply={apply}
              />
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}

interface RowProps {
  column: ScreenColumn;
  index: number;
  isLast: boolean;
  /** 並べ替えられるか。絞り込んでいる間は、前後の列が見えないため止める。 */
  canMove: boolean;
  /** ドラッグ中の列が入る側。 */
  drop: DropSide | undefined;
  hasMarker: boolean;
  /** 一覧での編集を許可した画面か。 */
  isEditing: boolean;
  /** 編集できない理由。編集できる列なら undefined。 */
  lock: string | undefined;
  apply: (edit: (columns: ScreenColumn[]) => ScreenColumn[]) => void;
}

const DETAILS = ['format', 'filterExpression', 'options', 'aggregate', 'validation', 'display', 'link'];

const NO_RULE: ColumnValidation = { required: false, maxLength: null, min: null, max: null };

const Row = memo(function Row({ column, index, isLast, canMove, drop, hasMarker, isEditing, lock, apply }: RowProps) {
  const { name } = column;
  const { errors, clear } = useContext(FieldErrorsContext);
  const [isOpen, setIsOpen] = useState(false);
  const field = (key: string) => `columns[${index}].${key}`;
  const hasDetailError = DETAILS.some((x) => errors[field(x)]);
  const isExpanded = isOpen || hasDetailError;

  const set = (patch: Partial<ScreenColumn>) => {
    // 直した欄だけ、誤りの表示を消す
    Object.keys(patch).forEach((x) => clear(field(x)));
    // 誤りが消えても、入力中の「詳細」は閉じない
    if (hasDetailError) {
      setIsOpen(true);
    }
    apply((list) => list.with(index, { ...list[index]!, ...patch }));
  };
  const move = (to: number) => apply((list) => list.toSpliced(index, 1).toSpliced(to, 0, list[index]!));
  const invalid = (key: string) => (errors[field(key)] ? { 'aria-invalid': true, 'aria-describedby': `${field(key)}-error` } : {});
  const errorOf = (key: string) =>
    errors[field(key)] && (
      <p id={`${field(key)}-error`} className="field-error">
        {errors[field(key)]}
      </p>
    );

  return (
    <>
      <tr data-column={name} className={drop && `drop-${drop}`}>
        <td className="column-name" data-field={field('name')}>
          {canMove && (
            <i className="drag-handle" draggable aria-hidden="true" title="ドラッグして並べ替え">
              ⠿
            </i>
          )}
          <span title={column.dbType ? `${name}（${column.dbType}）` : name}>{name}</span>
          {errorOf('name')}
        </td>
        <td data-field={field('label')}>
          <input
            className="input"
            aria-label={`${name}の表示名`}
            maxLength={100}
            value={column.label}
            onChange={(e) => set({ label: e.target.value })}
            {...invalid('label')}
          />
          {errorOf('label')}
        </td>
        <td>
          <select
            className="input"
            aria-label={`${name}の型`}
            value={column.type}
            onChange={(e) => {
              const type = e.target.value as ColumnType;
              const canKeep = column.aggregate && aggregatesFor(type).includes(column.aggregate);
              set({ type, format: null, aggregate: canKeep ? column.aggregate : null });
            }}
          >
            {(Object.keys(TYPE_NAMES) as ColumnType[]).map((x) => (
              <option key={x} value={x}>
                {TYPE_NAMES[x]}
              </option>
            ))}
          </select>
        </td>
        <td data-field={field('width')}>
          <NumberInput aria-label={`${name}の幅`} value={column.width} onChange={(width) => set({ width })} {...invalid('width')} />
          {errorOf('width')}
        </td>
        <td>
          <input
            type="checkbox"
            aria-label={`${name}を表示`}
            checked={column.visible}
            onChange={(e) => set({ visible: e.target.checked })}
          />
        </td>
        <td>
          <input
            type="checkbox"
            aria-label={`${name}を左に固定`}
            checked={column.pinned}
            onChange={(e) => set({ pinned: e.target.checked })}
          />
        </td>
        <td className="column-actions">
          <button type="button" className="btn btn-quiet" aria-label={`${name}を上へ`} disabled={!canMove || index === 0} onClick={() => move(index - 1)}>
            ↑
          </button>
          <button type="button" className="btn btn-quiet" aria-label={`${name}を下へ`} disabled={!canMove || isLast} onClick={() => move(index + 1)}>
            ↓
          </button>
          <button
            type="button"
            className="btn btn-quiet"
            aria-label={`${name}の詳細`}
            aria-expanded={isExpanded}
            onClick={() => setIsOpen(!isExpanded)}
          >
            詳細
          </button>
        </td>
      </tr>
      {isExpanded && (
        <tr className="column-details">
          <td colSpan={7}>
            <div className="checks">
              <label className="check">
                <input
                  type="checkbox"
                  checked={column.filterable}
                  onChange={(e) => {
                    clear(field('filterExpression'));
                    set({ filterable: e.target.checked });
                  }}
                />
                検索条件に使う
              </label>
              <label className="check">
                <input type="checkbox" checked={column.sortable} onChange={(e) => set({ sortable: e.target.checked })} />
                並べ替えに使う
              </label>
            </div>
            {canFormat(column.type) && (
              <div className="detail-field" data-field={field('format')}>
                <label htmlFor={field('format')}>書式</label>
                <input
                  id={field('format')}
                  className="input"
                  aria-label={`${name}の書式`}
                  list={`${field('format')}-list`}
                  autoComplete="off"
                  placeholder={column.type === 'number' ? 'DB の値のまま' : FORMATS[column.type]![0]}
                  value={column.format ?? ''}
                  onChange={(e) => set({ format: e.target.value || null })}
                  {...invalid('format')}
                />
                <datalist id={`${field('format')}-list`}>
                  {FORMATS[column.type]!.map((x) => (
                    <option key={x} value={x} />
                  ))}
                </datalist>
                {errorOf('format')}
              </div>
            )}
            {!canFormat(column.type) && errors[field('format')] && (
              <div className="detail-field" data-field={field('format')}>
                <label htmlFor={field('format')}>書式</label>
                <input
                  id={field('format')}
                  className="input"
                  aria-label={`${name}の書式`}
                  value={column.format ?? ''}
                  onChange={(e) => set({ format: e.target.value || null })}
                  {...invalid('format')}
                />
                {errorOf('format')}
              </div>
            )}
            <div className="detail-field" data-field={field('aggregate')}>
              <label htmlFor={field('aggregate')}>合計の行</label>
              <select
                id={field('aggregate')}
                className="input"
                aria-label={`${name}の集計`}
                value={column.aggregate ?? ''}
                onChange={(e) => set({ aggregate: (e.target.value || null) as Aggregate | null })}
                {...invalid('aggregate')}
              >
                <option value="">出さない</option>
                {aggregatesFor(column.type).map((x) => (
                  <option key={x} value={x}>
                    {AGGREGATE_NAMES[x]}
                  </option>
                ))}
              </select>
              {errorOf('aggregate')}
            </div>
            {(hasMarker || column.filterExpression || errors[field('filterExpression')]) && (
              <div className="detail-field" data-field={field('filterExpression')}>
                <label htmlFor={field('filterExpression')}>内側の列名</label>
                <input
                  id={field('filterExpression')}
                  className="input"
                  aria-label={`${name}の内側の列名`}
                  autoComplete="off"
                  spellCheck={false}
                  placeholder="例：o.CUSTOMER_NAME"
                  value={column.filterExpression ?? ''}
                  onChange={(e) => set({ filterExpression: e.target.value || null })}
                  {...invalid('filterExpression')}
                />
                {errorOf('filterExpression')}
              </div>
            )}
            {(isEditing || errors[field('validation')]) && (
              <EditFields column={column} lock={lock} set={set} error={errorOf('validation')} invalid={invalid('validation')} />
            )}
            <OptionsFields column={column} field={field('options')} error={errorOf('options')} isInvalid={!!errors[field('options')]} onChange={(options) => set({ options })} />
            <DisplayFields column={column} field={field('display')} error={errorOf('display')} isInvalid={!!errors[field('display')]} onChange={(display) => set({ display })} />
            <LinkFields column={column} field={field('link')} error={errorOf('link')} isInvalid={!!errors[field('link')]} onChange={(link) => set({ link })} />
            <button type="button" className="btn" onClick={() => apply((list) => list.toSpliced(index, 1))}>
              この列を一覧から外す
            </button>
          </td>
        </tr>
      )}
    </>
  );
});

interface EditFieldsProps {
  column: ScreenColumn;
  lock: string | undefined;
  set: (patch: Partial<ScreenColumn>) => void;
  error: React.ReactNode;
  invalid: Record<string, unknown>;
}

/** 一覧で編集できるかと、入力の検査。 */
function EditFields({ column, lock, set, error, invalid }: EditFieldsProps) {
  const { name } = column;
  const rule = column.validation ?? NO_RULE;
  const setRule = (patch: Partial<ColumnValidation>) => {
    const next = { ...rule, ...patch };
    // 何も決めていなければ、検査なしとして保存する
    set({ validation: Object.values(next).some((x) => x !== null && x !== false) ? next : null });
  };
  const hasRange = column.type === 'number' || column.type === 'date' || column.type === 'dateTime';
  const placeholder = column.type === 'number' ? '例：0' : column.type === 'date' ? '例：2026-01-01' : '例：2026-01-01T09:00';
  const id = `column-${name}-validation`;
  return (
    <div className="detail-group" data-field={`validation-${name}`}>
      <div className="checks">
        <label className="check">
          <input
            type="checkbox"
            aria-label={`${name}を編集できる`}
            checked={!lock && column.editable}
            disabled={!!lock}
            onChange={(e) => set({ editable: e.target.checked })}
          />
          編集できる
        </label>
        <label className="check">
          <input
            type="checkbox"
            aria-label={`${name}は入力が必須`}
            checked={rule.required}
            onChange={(e) => setRule({ required: e.target.checked })}
          />
          入力が必須
        </label>
      </div>
      {lock && <p className="field-hint">{lock}</p>}
      {column.type === 'text' && (
        <div className="detail-field">
          <label htmlFor={`${id}-max-length`}>最大文字数</label>
          <NumberInput
            id={`${id}-max-length`}
            aria-label={`${name}の最大文字数`}
            value={rule.maxLength ?? 0}
            onChange={(maxLength) => setRule({ maxLength: maxLength || null })}
            {...invalid}
          />
        </div>
      )}
      {hasRange &&
        (['min', 'max'] as const).map((key) => (
          <div key={key} className="detail-field">
            <label htmlFor={`${id}-${key}`}>{key === 'min' ? '最小' : '最大'}</label>
            <input
              id={`${id}-${key}`}
              className="input input-short"
              aria-label={`${name}の${key === 'min' ? '最小' : '最大'}`}
              autoComplete="off"
              placeholder={placeholder}
              value={rule[key] ?? ''}
              onChange={(e) => setRule({ [key]: e.target.value.trim() || null })}
              {...invalid}
            />
          </div>
        ))}
      {error}
    </div>
  );
}

interface OptionsFieldsProps {
  column: ScreenColumn;
  field: string;
  error: React.ReactNode;
  isInvalid: boolean;
  onChange: (options: ScreenColumn['options']) => void;
}

const toLines = (items: OptionItem[]) => items.map((x) => (x.label === x.value ? x.value : `${x.value}\t${x.label}`));

const parseItem = (line: string): OptionItem => {
  const [value = '', label = ''] = line.split('\t').map((x) => x.trim());
  return { value, label: label || value };
};

/** 条件の値を、一覧から選べるようにする。 */
function OptionsFields({ column: { name, options }, field, error, isInvalid, onChange }: OptionsFieldsProps) {
  const kind = !options ? 'none' : options.sql !== null ? 'sql' : 'items';
  const attributes = { 'aria-invalid': isInvalid || undefined, 'aria-describedby': `${field}-hint` };
  return (
    <div className="detail-field" data-field={field}>
      <label htmlFor={field}>選択肢</label>
      <select
        id={field}
        className="input"
        aria-label={`${name}の選択肢`}
        value={kind}
        onChange={(e) =>
          onChange(e.target.value === 'none' ? null : { items: [], sql: e.target.value === 'sql' ? '' : null })
        }
      >
        <option value="none">使わない</option>
        <option value="items">決まった一覧</option>
        <option value="sql">SQL で取得</option>
      </select>
      {kind === 'items' && (
        <>
          <ListInput
            aria-label={`${name}の選択肢の一覧`}
            separator="line"
            rows={5}
            values={toLines(options!.items)}
            onChange={(lines) => onChange({ items: lines.map(parseItem), sql: null })}
            {...attributes}
          />
          <p id={`${field}-hint`} className="field-hint">
            1 行に 1 つ、「値」と「表示名」をタブで区切ります。Excel の 2 列をそのまま貼り付けられます。
          </p>
        </>
      )}
      {kind === 'sql' && (
        <>
          <SqlEditor
            aria-label={`${name}の選択肢の SQL`}
            value={options!.sql!}
            onChange={(sql) => onChange({ items: [], sql })}
            {...attributes}
          />
          <p id={`${field}-hint`} className="field-hint">
            1 列目を値、2 列目を表示名として使います。
          </p>
        </>
      )}
      {error}
    </div>
  );
}

interface DetailProps<T> {
  column: ScreenColumn;
  field: string;
  error: React.ReactNode;
  isInvalid: boolean;
  onChange: (value: T | null) => void;
}

/** 値の代わりに、マスタの名前や Active Directory の表示名を見せる。 */
function DisplayFields({ column: { name, display }, field, error, isInvalid, onChange }: DetailProps<ColumnDisplay>) {
  const attributes = { 'aria-invalid': isInvalid || undefined, 'aria-describedby': `${field}-hint` };
  return (
    <div className="detail-field" data-field={field}>
      <label htmlFor={field}>表示の置き換え</label>
      <select
        id={field}
        className="input"
        aria-label={`${name}の表示の置き換え`}
        value={display?.source ?? 'none'}
        onChange={(e) => {
          const source = e.target.value;
          onChange(
            source === 'none'
              ? null
              : { source: source as DisplaySource, connectionId: null, sql: source === 'sql' ? (display?.sql ?? '') : null },
          );
        }}
      >
        <option value="none">使わない（値のまま）</option>
        <option value="sql">マスタの名前（SQL で取得）</option>
        <option value="directoryName">Active Directory の表示名</option>
        <option value="directoryDepartment">Active Directory の所属名</option>
      </select>
      {display?.source === 'sql' && (
        <>
          <ConnectionSelect
            aria-label={`${name}の表示を読む接続`}
            emptyLabel="この検索画面と同じ接続"
            value={display.connectionId ?? ''}
            onChange={(connectionId) => onChange({ ...display, connectionId: connectionId || null })}
          />
          <SqlEditor aria-label={`${name}の表示の SQL`} value={display.sql ?? ''} onChange={(sql) => onChange({ ...display, sql })} {...attributes} />
        </>
      )}
      {display && (
        <p id={`${field}-hint`} className="field-hint">
          {display.source === 'sql'
            ? '1 列目を値、2 列目を表示する文字として使います。例：SELECT CODE, NAME FROM CUSTOMERS。'
            : '列の値をユーザー ID として調べます。「ドメイン\\ID」の形でもかまいません。'}
          見つからない値は、そのまま表示します。検索条件、並べ替え、編集には元の値を使います。
        </p>
      )}
      {error}
    </div>
  );
}

/** 列の値を押すと、ほかの画面やシステムを開けるようにする。 */
function LinkFields({ column: { name, link }, field, error, isInvalid, onChange }: DetailProps<ColumnLink>) {
  return (
    <div className="detail-field" data-field={field}>
      <label htmlFor={field}>リンク</label>
      <input
        id={field}
        className="input input-long"
        aria-label={`${name}のリンクの URL`}
        autoComplete="off"
        spellCheck={false}
        placeholder="例：https://example.co.jp/items/{ITEM_NO}"
        aria-invalid={isInvalid || undefined}
        aria-describedby={`${field}-hint`}
        value={link?.url ?? ''}
        onChange={(e) => onChange(e.target.value ? { url: e.target.value, newTab: link?.newTab ?? true } : null)}
      />
      {link && (
        <label className="check">
          <input
            type="checkbox"
            aria-label={`${name}のリンクを別のタブで開く`}
            checked={link.newTab}
            onChange={(e) => onChange({ ...link, newTab: e.target.checked })}
          />
          別のタブで開く
        </label>
      )}
      <p id={`${field}-hint`} className="field-hint">
        {'「{列名}」は、その行の値に置き換わります。このシステムの画面は「/sales/orders」のように書きます。URL が入っている列なら「{列名}」だけにします。'}
      </p>
      {error}
    </div>
  );
}
