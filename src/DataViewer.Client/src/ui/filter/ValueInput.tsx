import { ListInput } from '../ListInput';
import type { FilterOperator } from './operators';
import type { FilterColumn, OptionItem } from './types';

interface Props {
  column: FilterColumn | undefined;
  input: FilterOperator['input'];
  values: string[];
  onChange: (values: string[]) => void;
}

const YES_NO: OptionItem[] = [
  { value: 'true', label: 'はい' },
  { value: 'false', label: 'いいえ' },
];

/** 項目の型と比較に合う、値の入力欄。 */
export function ValueInput({ column, input, values, onChange }: Props) {
  const type = column?.type ?? 'text';
  const options = type === 'boolean' ? YES_NO : column?.options;
  switch (input) {
    case 'none':
      return null;
    case 'days':
      return (
        <label className="filter-days">
          <input
            className="input"
            aria-label="日数"
            inputMode="numeric"
            value={values[0] ?? ''}
            onChange={(e) => onChange(e.target.value ? [e.target.value] : [])}
          />
          日
        </label>
      );
    case 'range':
      return (
        <span className="filter-range">
          <One label="値（から）" type={type} value={values[0] ?? ''} onChange={(x) => onChange([x, values[1] ?? ''])} />
          〜
          <One label="値（まで）" type={type} value={values[1] ?? ''} onChange={(x) => onChange([values[0] ?? '', x])} />
        </span>
      );
    case 'list':
      return options ? (
        <div className="filter-options" role="group" aria-label="値">
          {options.map(({ value, label }) => (
            <label key={value} className="check">
              <input
                type="checkbox"
                checked={values.includes(value)}
                onChange={(e) => onChange(e.target.checked ? [...values, value] : values.filter((x) => x !== value))}
              />
              {label}
            </label>
          ))}
        </div>
      ) : (
        <ListInput aria-label="値" rows={3} values={values} onChange={onChange} />
      );
    case 'one':
      if (!options) return <One label="値" type={type} value={values[0] ?? ''} onChange={(x) => onChange(x ? [x] : [])} />;
      return (
        <select
          className="input"
          aria-label="値"
          value={values[0] ?? ''}
          onChange={(e) => onChange(e.target.value ? [e.target.value] : [])}
        >
          <option value="">選んでください</option>
          {values[0] && !options.some((x) => x.value === values[0]) && <option value={values[0]}>{values[0]}</option>}
          {options.map(({ value, label }) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </select>
      );
  }
}

const INPUT_TYPES: Partial<Record<string, string>> = { date: 'date', dateTime: 'datetime-local' };

function One({ label, type, value, onChange }: { label: string; type: string; value: string; onChange: (value: string) => void }) {
  return (
    <input
      // 種類が変わったら、前の書きかけを残さない
      key={type}
      className="input"
      aria-label={label}
      type={INPUT_TYPES[type] ?? 'text'}
      inputMode={type === 'number' ? 'decimal' : undefined}
      max={type === 'date' ? '9998-12-31' : type === 'dateTime' ? '9998-12-31T23:59' : undefined}
      value={value}
      onChange={(e) => onChange(e.target.value)}
    />
  );
}
