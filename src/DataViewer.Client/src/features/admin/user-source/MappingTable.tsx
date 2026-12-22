import { useContext } from 'react';
import { FieldErrorsContext } from '../../../ui/Field';
import { KNOWN_ATTRIBUTES } from '../shared/attributes';

export interface MappingRow {
  column: string;
  attribute: string;
}

interface MappingTableProps {
  name: string;
  rows: MappingRow[];
  onChange: (rows: MappingRow[]) => void;
}

const CUSTOM = '(custom)';

/** SQL の列を、どの属性として使うか。 */
export function MappingTable({ name, rows, onChange }: MappingTableProps) {
  const { errors, clear } = useContext(FieldErrorsContext);
  const error = errors[name];
  return (
    <div data-field={name} onInput={error ? () => clear(name) : undefined}>
      <table className="table table-form">
        <thead>
          <tr>
            <th>SQL の列名</th>
            <th>使い道</th>
            <th>
              <span className="visually-hidden">操作</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => {
            const change = (patch: Partial<MappingRow>) => onChange(rows.with(i, { ...row, ...patch }));
            const isKnown = row.attribute === 'displayName' || row.attribute === 'department';
            return (
              <tr key={i}>
                <td>
                  <input
                    className="input"
                    aria-label="列名"
                    aria-invalid={error ? true : undefined}
                    autoComplete="off"
                    value={row.column}
                    onChange={(e) => change({ column: e.target.value })}
                  />
                </td>
                <td>
                  <div className="field-inline">
                    <select
                      className="input"
                      aria-label="属性"
                      value={isKnown ? row.attribute : CUSTOM}
                      onChange={(e) => change({ attribute: e.target.value === CUSTOM ? '' : e.target.value })}
                    >
                      <option value="displayName">{KNOWN_ATTRIBUTES.displayName}</option>
                      <option value="department">{KNOWN_ATTRIBUTES.department}</option>
                      <option value={CUSTOM}>その他の属性</option>
                    </select>
                    {!isKnown && (
                      <input
                        className="input"
                        aria-label="属性の名前"
                        placeholder="例：役職"
                        maxLength={50}
                        value={row.attribute}
                        onChange={(e) => change({ attribute: e.target.value })}
                      />
                    )}
                  </div>
                </td>
                <td>
                  <button
                    type="button"
                    className="btn btn-quiet"
                    aria-label="この列を削除"
                    onClick={() => onChange(rows.toSpliced(i, 1))}
                  >
                    削除
                  </button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      {error && <p className="field-error">{error}</p>}
      <button type="button" className="btn" onClick={() => onChange([...rows, { column: '', attribute: '' }])}>
        列を追加
      </button>
    </div>
  );
}
