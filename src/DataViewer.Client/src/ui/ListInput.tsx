import { useState } from 'react';

interface ListInputProps {
  values: string[];
  onChange: (values: string[]) => void;
  id?: string;
  rows?: number;
  /** 値にカンマやタブを含むときは、改行だけで区切る。 */
  separator?: 'any' | 'line';
  'aria-label'?: string;
  'aria-labelledby'?: string;
  'aria-describedby'?: string;
  'aria-invalid'?: boolean;
  'aria-required'?: boolean;
}

const split = (text: string, pattern: RegExp) =>
  text
    .split(pattern)
    .map((x) => x.trim())
    .filter(Boolean);

/** 改行かカンマで区切って、複数の値を入れる欄。Excel の列からも貼り付けられる。 */
export function ListInput({ values, onChange, rows = 4, separator = 'any', ...rest }: ListInputProps) {
  const parse = (x: string) => split(x, separator === 'line' ? /\n/ : /[\n\t,、]/);
  const [text, setText] = useState(() => values.join('\n'));
  // 入力途中の空行は残し、外から内容が変わったときだけ書き換える
  const shown = parse(text).join('\n') === values.join('\n') ? text : values.join('\n');
  return (
    <textarea
      className="input list-input"
      rows={rows}
      spellCheck={false}
      value={shown}
      onChange={(e) => {
        setText(e.target.value);
        onChange(parse(e.target.value));
      }}
      {...rest}
    />
  );
}
