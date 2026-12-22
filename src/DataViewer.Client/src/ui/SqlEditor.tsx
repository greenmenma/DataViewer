import { lazy, Suspense } from 'react';

export interface SqlEditorProps {
  value: string;
  onChange: (value: string) => void;
  id?: string;
  'aria-label'?: string;
  'aria-describedby'?: string;
  'aria-invalid'?: boolean;
  'aria-required'?: boolean;
}

const View = lazy(() => import('./SqlEditorView'));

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
