import { memo, useCallback, useContext, useEffect, useRef, useState } from 'react';
import { FieldErrorsContext } from '../../../ui/Field';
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
  type ColumnType,
  type ColumnValidation,
  type OptionItem,
  type ScreenColumn,
} from './screenTypes';
import { NumberInput, type ScreenTabProps } from './SourceTab';

const FORMATS: Partial<Record<ColumnType, string[]>> = {
  number: ['#,##0', '#,##0.00', '0', '0.0%'],
  date: ['yyyy/MM/dd', 'yyyy年M月d日', 'MM/dd'],
  dateTime: ['yyyy/MM/dd HH:mm', 'yyyy/MM/dd HH:mm:ss', 'yyyy/MM/dd'],
};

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
        上から順に、一覧の左から並びます。利用者は、自分の一覧だけ順番や幅を変えられます。
        {hasMarker && 'SQL に「{{filter}}」があるため、条件に使う列は「詳細」で内側の列名を入力してください。'}
      </p>
      <div className="table-scroll">
        <table className="table column-table">
          <thead>
            <tr>
              <th>列名</th>
              <th>表示名</th>
              <th>型</th>
              <th>幅</th>
              <th>表示</th>
              <th>左に固定</th>
              <th>
                <span className="visually-hidden">操作</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {columns.map((x, i) => (
              <Row
                key={x.name}
                column={x}
                index={i}
                isLast={i === columns.length - 1}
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
  hasMarker: boolean;
  /** 一覧での編集を許可した画面か。 */
  isEditing: boolean;
  /** 編集できない理由。編集できる列なら undefined。 */
  lock: string | undefined;
  apply: (edit: (columns: ScreenColumn[]) => ScreenColumn[]) => void;
}

const DETAILS = ['format', 'filterExpression', 'options', 'aggregate', 'validation'];

const NO_RULE: ColumnValidation = { required: false, maxLength: null, min: null, max: null };

const Row = memo(function Row({ column, index, isLast, hasMarker, isEditing, lock, apply }: RowProps) {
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
      <tr>
        <td className="column-name" data-field={field('name')}>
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
          <button type="button" className="btn btn-quiet" aria-label={`${name}を上へ`} disabled={index === 0} onClick={() => move(index - 1)}>
            ↑
          </button>
          <button type="button" className="btn btn-quiet" aria-label={`${name}を下へ`} disabled={isLast} onClick={() => move(index + 1)}>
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
