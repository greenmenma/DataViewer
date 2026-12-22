import { useContext, useId } from 'react';
import { Check, FieldErrorsContext } from '../../../ui/Field';
import type { ScreenColumn } from './screenTypes';

interface ColumnChecksProps {
  name: string;
  label: string;
  hint: string;
  columns: ScreenColumn[];
  selected: string[];
  onChange: (selected: string[]) => void;
}

/** 列をいくつでも選べる欄。 */
export function ColumnChecks({ name, label, hint, columns, selected, onChange }: ColumnChecksProps) {
  const id = useId();
  const error = useContext(FieldErrorsContext).errors[name];
  return (
    <fieldset className="field field-wide" data-field={name} aria-describedby={`${id}-hint`}>
      <legend className="field-label">
        {label}
        {selected.length > 0 && <small aria-hidden="true">{selected.length} 列</small>}
      </legend>
      {error && <p className="field-error">{error}</p>}
      {columns.length === 0 ? (
        <p className="field-hint">試し実行をして列に反映すると、選べます。</p>
      ) : (
        <div className="checks column-checks">
          {columns.map((x) => (
            <Check
              key={x.name}
              label={x.label || x.name}
              checked={selected.includes(x.name)}
              onChange={(isChecked) => onChange(isChecked ? [...selected, x.name] : selected.filter((y) => y !== x.name))}
            />
          ))}
        </div>
      )}
      <p id={`${id}-hint`} className="field-hint">
        {hint}
      </p>
    </fieldset>
  );
}
