import { lazy, Suspense } from 'react';

export interface SqlEditorProps {
  value: string;
  onChange: (value: string) => void;
  id?: string;
  'aria-label'?: string;
  'aria-labelledby'?: string;
  'aria-describedby'?: string;
  'aria-invalid'?: boolean;
  'aria-required'?: boolean;
}

// 入力の途中で部品が入れ替わらないよう、設定画面を開いた時点で読み込み始める
const loading = import('./SqlEditorView');
const View = lazy(() => loading);

/** SQL の入力欄。色分けの部品が届くまでは、普通の入力欄で始められる。 */
export function SqlEditor(props: SqlEditorProps) {
  const { value, onChange, ...rest } = props;
  return (
    <Suspense
      fallback={
        <textarea className="sql-fallback" rows={6} value={value} onChange={(e) => onChange(e.target.value)} {...rest} />
      }
    >
      <View {...props} />
    </Suspense>
  );
}
