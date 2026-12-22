import { ListInput } from '../../../ui/ListInput';

export interface FilterGroup {
  kind: 'group';
  op: 'and' | 'or';
  items: FilterNode[];
}

export interface FilterCondition {
  kind: 'condition';
  column: string;
  operator: string;
  values: string[];
}

export type FilterNode = FilterGroup | FilterCondition;

export interface FilterOperator {
  key: string;
  label: string;
  /** 値の入れ方。 */
  input: 'none' | 'text' | 'list';
}

/** 文字の項目に使える比較。 */
export const TEXT_OPERATORS: FilterOperator[] = [
  { key: 'eq', label: 'と等しい', input: 'text' },
  { key: 'ne', label: 'と等しくない', input: 'text' },
  { key: 'contains', label: 'を含む', input: 'text' },
  { key: 'notContains', label: 'を含まない', input: 'text' },
  { key: 'startsWith', label: 'で始まる', input: 'text' },
  { key: 'notStartsWith', label: 'で始まらない', input: 'text' },
  { key: 'endsWith', label: 'で終わる', input: 'text' },
  { key: 'notEndsWith', label: 'で終わらない', input: 'text' },
  { key: 'in', label: 'のいずれか', input: 'list' },
  { key: 'isNull', label: 'が空', input: 'none' },
  { key: 'isNotNull', label: 'が空でない', input: 'none' },
];

const MAX_DEPTH = 5;

export const emptyGroup = (): FilterGroup => ({ kind: 'group', op: 'and', items: [] });

interface FilterBuilderProps {
  value: FilterGroup;
  onChange: (value: FilterGroup) => void;
  columns: { name: string; label: string }[];
  operators: FilterOperator[];
}

/** 「すべて」「どれか」を入れ子にできる条件の入力欄。 */
export function FilterBuilder(props: FilterBuilderProps) {
  return <Group {...props} level={1} />;
}

function Group({
  value,
  onChange,
  columns,
  operators,
  level,
  onRemove,
}: FilterBuilderProps & { level: number; onRemove?: () => void }) {
  const newCondition = (): FilterCondition => ({
    kind: 'condition',
    column: columns[0]?.name ?? '',
    operator: operators[0]!.key,
    values: [],
  });
  // 1 段目が空のままだと何を入れるか分からないため、書きかけの条件を 1 つ出す
  const items = value.items.length > 0 || level > 1 ? value.items : [newCondition()];
  const setItems = (next: FilterNode[]) => onChange({ ...value, items: next });
  const replace = (index: number, item: FilterNode) => setItems(items.with(index, item));
  const remove = (index: number) => setItems(items.toSpliced(index, 1));

  return (
    <div className="filter-group" role="group" aria-label={`条件のまとまり（${level} 段目）`}>
      <div className="filter-row">
        <select
          className="input"
          aria-label="つなぎ方"
          value={value.op}
          onChange={(e) => onChange({ ...value, items, op: e.target.value as FilterGroup['op'] })}
        >
          <option value="and">すべてに当てはまる</option>
          <option value="or">どれかに当てはまる</option>
        </select>
        {onRemove && (
          <button type="button" className="btn btn-quiet" onClick={onRemove}>
            まとまりを削除
          </button>
        )}
      </div>
      {items.map((item, index) =>
        item.kind === 'group' ? (
          <Group
            key={index}
            value={item}
            onChange={(next) => replace(index, next)}
            columns={columns}
            operators={operators}
            level={level + 1}
            onRemove={() => remove(index)}
          />
        ) : (
          <Condition
            key={index}
            value={item}
            onChange={(next) => replace(index, next)}
            columns={columns}
            operators={operators}
            onRemove={() => remove(index)}
          />
        ),
      )}
      <div className="filter-row">
        <button type="button" className="btn" onClick={() => setItems([...items, newCondition()])}>
          条件を追加
        </button>
        {level < MAX_DEPTH && (
          <button
            type="button"
            className="btn"
            onClick={() => setItems([...items, { ...emptyGroup(), items: [newCondition()] }])}
          >
            まとまりを追加
          </button>
        )}
      </div>
    </div>
  );
}

interface ConditionProps extends Omit<FilterBuilderProps, 'value' | 'onChange'> {
  value: FilterCondition;
  onChange: (value: FilterCondition) => void;
  onRemove: () => void;
}

function Condition({ value, onChange, columns, operators, onRemove }: ConditionProps) {
  const input = operators.find((x) => x.key === value.operator)?.input ?? 'text';
  const isKnown = columns.some((x) => x.name.toLowerCase() === value.column.toLowerCase());
  return (
    <div className="filter-row">
      <select
        className="input"
        aria-label="項目"
        value={value.column}
        onChange={(e) => onChange({ ...value, column: e.target.value })}
      >
        {!isKnown && <option value={value.column}>{value.column || '選んでください'}（使えません）</option>}
        {columns.map(({ name, label }) => (
          <option key={name} value={name}>
            {label}
          </option>
        ))}
      </select>
      <select
        className="input"
        aria-label="比較"
        value={value.operator}
        onChange={(e) => {
          const next = operators.find((x) => x.key === e.target.value)!;
          const values = next.input === 'none' ? [] : next.input === 'text' ? value.values.slice(0, 1) : value.values;
          onChange({ ...value, operator: next.key, values });
        }}
      >
        {operators.map(({ key, label }) => (
          <option key={key} value={key}>
            {label}
          </option>
        ))}
      </select>
      {input === 'text' && (
        <input
          className="input"
          aria-label="値"
          value={value.values[0] ?? ''}
          onChange={(e) => onChange({ ...value, values: e.target.value ? [e.target.value] : [] })}
        />
      )}
      {input === 'list' && (
        <ListInput aria-label="値" rows={3} values={value.values} onChange={(values) => onChange({ ...value, values })} />
      )}
      <button type="button" className="btn btn-quiet" aria-label="この条件を削除" onClick={onRemove}>
        削除
      </button>
    </div>
  );
}
