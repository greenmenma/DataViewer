interface PathInputProps {
  /** 「/sales/orders」の形の、全体の URL。 */
  value: string;
  /** 親の URL。最上位なら空。 */
  parentPath: string;
  onChange: (value: string) => void;
  [attribute: string]: unknown;
}

const isUnder = (path: string, parentPath: string) => path.toLowerCase().startsWith(`${parentPath}/`.toLowerCase());

/** URL の入力欄。親の部分は書き換えられず、その先だけを入力する。 */
export function PathInput({ value, parentPath, onChange, ...rest }: PathInputProps) {
  const prefix = `${parentPath}/`;
  if (!isUnder(value, parentPath)) {
    // 親を変えられるようになる前に登録した URL。勝手には変えず、そろえるかを選んでもらう
    return (
      <div className="path-input">
        <input className="input input-long" value={value} readOnly {...rest} />
        <button type="button" className="btn" onClick={() => onChange(parentPath + value.slice(Math.max(value.lastIndexOf('/'), 0)))}>
          親の URL に合わせる
        </button>
      </div>
    );
  }
  return (
    <div className="path-input">
      <span className="path-prefix" title={prefix}>
        {prefix}
      </span>
      <input
        className="input"
        autoComplete="off"
        spellCheck={false}
        value={value.slice(prefix.length)}
        // 全体を貼り付けたときも、親の部分を重ねない
        onChange={(e) => {
          const text = e.target.value.trimStart();
          onChange(prefix + (parentPath && isUnder(text, parentPath) ? text.slice(prefix.length) : text.replace(/^\/+/, '')));
        }}
        {...rest}
      />
    </div>
  );
}
