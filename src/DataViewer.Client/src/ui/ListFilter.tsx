/** これより多く並ぶときだけ、絞り込みの欄を出す。 */
export const FILTER_THRESHOLD = 10;

const normalize = (text: string) => text.normalize('NFKC').toLowerCase();

/** 全角と半角、大文字と小文字を区別せずに探す。空白で区切ると、すべてを含むものを探す。 */
export function matchesText(query: string, ...texts: string[]): boolean {
  const target = normalize(texts.join('\n'));
  return normalize(query).split(/\s+/).every((word) => target.includes(word));
}

interface ListFilterProps {
  label: string;
  placeholder: string;
  value: string;
  onChange: (value: string) => void;
}

/** 長い一覧の上に置く、絞り込みの欄。 */
export function ListFilter({ label, placeholder, value, onChange }: ListFilterProps) {
  return (
    <input
      type="search"
      className="input list-filter"
      aria-label={label}
      placeholder={placeholder}
      autoComplete="off"
      value={value}
      onChange={(e) => onChange(e.target.value)}
      onKeyDown={(e) => {
        // 設定のフォームの中に置いても、Enter で保存しない
        if (e.key === 'Enter' && !e.nativeEvent.isComposing) e.preventDefault();
      }}
    />
  );
}
