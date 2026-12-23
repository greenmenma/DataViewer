import { cloneElement, createContext, useContext, useId, type ReactElement, type ReactNode } from 'react';

export type FieldErrors = Record<string, string>;

interface FieldErrorsValue {
  errors: FieldErrors;
  clear: (name: string) => void;
}

/** フォームの誤りを、欄の名前で受け取る。 */
export const FieldErrorsContext = createContext<FieldErrorsValue>({ errors: {}, clear: () => {} });

interface FieldProps {
  /** 入力の誤りと結び付ける名前。サーバーの field と同じにする。 */
  name?: string;
  label: string;
  hint?: ReactNode;
  required?: boolean;
  /** 見出しを上に置き、横幅いっぱいを使う。 */
  isWide?: boolean;
  /** id と aria 属性を受け取れる入力欄 1 つ。 */
  children: ReactElement<Record<string, unknown>>;
}

export function Field({ name, label, hint, required = false, isWide = false, children }: FieldProps) {
  const id = useId();
  const { errors, clear } = useContext(FieldErrorsContext);
  const error = name ? errors[name] : undefined;
  const descriptions = [hint && `${id}-hint`, error && `${id}-error`].filter(Boolean).join(' ');

  return (
    <div
      className={isWide ? 'field field-wide' : 'field'}
      data-field={name}
      onInput={error && name ? () => clear(name) : undefined}
    >
      <div className="field-label">
        <label id={`${id}-label`} htmlFor={id}>{label}</label>
        {required && <span className="field-required">必須</span>}
      </div>
      <div className="field-body">
        {cloneElement(children, {
          id,
          // SQL の入力欄は input ではないため、label の for だけでは名前が付かない
          'aria-labelledby': `${id}-label`,
          'aria-describedby': descriptions || undefined,
          'aria-invalid': error ? true : undefined,
          'aria-required': required || undefined,
        })}
        {error && (
          <p id={`${id}-error`} className="field-error">
            {error}
          </p>
        )}
        {hint && (
          <p id={`${id}-hint`} className="field-hint">
            {hint}
          </p>
        )}
      </div>
    </div>
  );
}

interface CheckProps {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
}

export function Check({ label, checked, onChange, disabled = false }: CheckProps) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
      {label}
    </label>
  );
}
