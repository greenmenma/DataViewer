import './filter.css';
import { operatorsFor } from './operators';
import { emptyGroup, type FilterColumn, type FilterCondition, type FilterGroup, type FilterNode } from './types';
import { ValueInput } from './ValueInput';

const MAX_DEPTH = 5;

interface FilterBuilderProps {
  value: FilterGroup;
  onChange: (value: FilterGroup) => void;
  columns: FilterColumn[];
  /** 文字の項目で、最初に選んでおく比較。 */
  defaultTextOperator?: 'eq' | 'contains';
}

/** 「すべて」「どれか」を入れ子にできる条件の入力欄。 */
export function FilterBuilder(props: FilterBuilderProps) {
  return <Group {...props} level={1} />;
}

function Group({
  value,
  onChange,
  columns,
  defaultTextOperator = 'eq',
  level,
  onRemove,
}: FilterBuilderProps & { level: number; onRemove?: () => void }) {
  const newCondition = (): FilterCondition => {
    const operators = operatorsFor(columns[0] ?? {});
    const operator = operators.find((x) => x.key === defaultTextOperator) ?? operators[0]!;
    return { kind: 'condition', column: columns[0]?.name ?? '', operator: operator.key, values: [] };
  };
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
            defaultTextOperator={defaultTextOperator}
            level={level + 1}
            onRemove={() => remove(index)}
          />
        ) : (
          <Condition
            key={index}
            value={item}
            onChange={(next) => replace(index, next)}
            columns={columns}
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

interface ConditionProps {
  columns: FilterColumn[];
  value: FilterCondition;
  onChange: (value: FilterCondition) => void;
  onRemove: () => void;
}

function Condition({ value, onChange, columns, onRemove }: ConditionProps) {
  const column = columns.find((x) => x.name.toLowerCase() === value.column.toLowerCase());
  const operators = operatorsFor(column ?? {});
  const input = operators.find((x) => x.key === value.operator)?.input ?? 'one';

  const changeColumn = (name: string) => {
    const next = columns.find((x) => x.name === name)!;
    const nextOperators = operatorsFor(next);
    const operator = nextOperators.find((x) => x.key === value.operator) ?? nextOperators[0]!;
    // 型や選択肢が違うと、前の値は意味を持たない
    const isSameKind = column && (column.type ?? 'text') === (next.type ?? 'text') && !column.options && !next.options;
    onChange({ ...value, column: name, operator: operator.key, values: isSameKind ? value.values : [] });
  };
  const changeOperator = (key: string) => {
    const next = operators.find((x) => x.key === key)!;
    const kept = { none: 0, one: 1, days: 0, range: 2, list: Infinity }[next.input];
    onChange({ ...value, operator: key, values: input === 'days' && next.input !== 'days' ? [] : value.values.slice(0, kept) });
  };

  return (
    <div className="filter-row">
      <select
        className="input"
        aria-label="項目"
        value={column?.name ?? value.column}
        onChange={(e) => changeColumn(e.target.value)}
      >
        {!column && <option value={value.column}>{value.column || '選んでください'}（使えません）</option>}
        {columns.map(({ name, label }) => (
          <option key={name} value={name}>
            {label}
          </option>
        ))}
      </select>
      <select className="input" aria-label="比較" value={value.operator} onChange={(e) => changeOperator(e.target.value)}>
        {operators.map(({ key, label }) => (
          <option key={key} value={key}>
            {label}
          </option>
        ))}
      </select>
      <ValueInput column={column} input={input} values={value.values} onChange={(values) => onChange({ ...value, values })} />
      <button type="button" className="btn btn-quiet" aria-label="この条件を削除" onClick={onRemove}>
        削除
      </button>
    </div>
  );
}
