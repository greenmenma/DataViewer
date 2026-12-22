import { useState } from 'react';
import { apiSend } from '../../../api/client';
import { Field, type FieldErrors } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import { SqlEditor } from '../../../ui/SqlEditor';
import { useAdminQuery } from '../shared/api';
import { KNOWN_ATTRIBUTES } from '../shared/attributes';
import { ConnectionSelect } from '../shared/ConnectionSelect';
import { MappingTable, type MappingRow } from './MappingTable';
import { saveOne } from '../shared/saveOne';
import { SettingsForm } from '../shared/SettingsForm';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';

export interface UserSourceConfig {
  items: { connectionId: string; sql: string; mapping: Record<string, string> }[];
}

/** 列と属性の対応は、入力の途中で重なってもよいように行で持つ。 */
interface UserSourceForm {
  items: { connectionId: string; sql: string; mapping: MappingRow[] }[];
}

const toForm = ({ items }: UserSourceConfig): UserSourceForm => ({
  items: items.map((x) => ({
    ...x,
    mapping: Object.entries(x.mapping).map(([column, attribute]) => ({ column, attribute })),
  })),
});

const toConfig = ({ items }: UserSourceForm): UserSourceConfig => ({
  items: items.map((x) => ({
    ...x,
    mapping: Object.fromEntries(x.mapping.map(({ column, attribute }) => [column.trim(), attribute.trim()])),
  })),
});

/** 送ると 1 つにまとまって消えてしまう、列の重なりを見つける。 */
function validate({ items }: UserSourceForm): FieldErrors {
  return Object.fromEntries(
    items.flatMap(({ mapping }, i) => {
      const columns = mapping.map((x) => x.column.trim());
      const same = columns.find((x, n) => x && columns.slice(0, n).some((y) => y.toLowerCase() === x.toLowerCase()));
      return same ? [[`items[${i}].mapping`, `列「${same}」が重複しています。`]] : [];
    }),
  );
}

export function UserSourcePage() {
  return (
    <Loaded query={useAdminQuery<Versioned<UserSourceConfig>>('user-source')}>{(source) => <Editor source={source} />}</Loaded>
  );
}

function Editor({ source }: { source: Versioned<UserSourceConfig> }) {
  const form = useVersionedForm<UserSourceForm>({
    source: { value: toForm(source.value), version: source.version },
    validate,
    save: saveOne('user-source', toConfig),
  });
  const { items } = form.value;
  const setItems = (next: UserSourceForm['items']) => form.change({ items: next });

  return (
    <SettingsForm form={form} title="ユーザー情報">
      <p className="settings-lead">
        ログインした人の表示名や所属名を、社内のデータベースから取得します。ここで決めた属性は、グループの条件にも使えます。
      </p>
      {items.map((item, i) => {
        const change = (patch: Partial<typeof item>) => setItems(items.with(i, { ...item, ...patch }));
        return (
          <section key={i} className="panel" role="group" aria-label={`取得元 ${i + 1}`}>
            <header>
              <h3>取得元 {i + 1}</h3>
              <button type="button" className="btn btn-quiet" onClick={() => setItems(items.toSpliced(i, 1))}>
                この取得元を削除
              </button>
            </header>
            <Field name={`items[${i}].connectionId`} label="接続" required>
              <ConnectionSelect value={item.connectionId} onChange={(connectionId) => change({ connectionId })} />
            </Field>
            <Field
              name={`items[${i}].sql`}
              label="SQL"
              required
              isWide
              hint=":userId にログインした人のユーザー ID が、:today に今日の日付が入ります。最初の 1 行だけを使います。"
            >
              <SqlEditor value={item.sql} onChange={(sql) => change({ sql })} />
            </Field>
            <MappingTable name={`items[${i}].mapping`} rows={item.mapping} onChange={(mapping) => change({ mapping })} />
          </section>
        );
      })}
      <button
        type="button"
        className="btn"
        onClick={() =>
          setItems([...items, { connectionId: '', sql: '', mapping: [{ column: '', attribute: 'displayName' }] }])
        }
      >
        取得元を追加
      </button>
      {items.length > 1 && <p className="field-hint">同じ属性が複数の取得元にあるときは、上の取得元を優先します。</p>}
      {items.length > 0 && <Preview config={toConfig(form.value)} onError={form.fail} />}
    </SettingsForm>
  );
}

interface PreviewResult {
  userId: string;
  displayName: string;
  department: string;
  attributes: { name: string; value: string | null }[];
  sources: { columns: string[]; isFound: boolean; error: string | null }[];
}

/** 保存する前の内容で、取得できるか確かめる。 */
function Preview({ config, onError }: { config: UserSourceConfig; onError: (error: unknown) => void }) {
  const [userId, setUserId] = useState('');
  const [isRunning, setIsRunning] = useState(false);
  const [result, setResult] = useState<PreviewResult>();

  const run = async () => {
    setIsRunning(true);
    setResult(undefined);
    try {
      setResult(await apiSend<PreviewResult>('POST', 'api/admin/user-source/preview', { config, userId }));
    } catch (error) {
      onError(error);
    } finally {
      setIsRunning(false);
    }
  };

  const rows = result && [
    { name: 'displayName', value: result.displayName },
    { name: 'department', value: result.department },
    ...result.attributes.filter((x) => !(x.name in KNOWN_ATTRIBUTES)),
  ];

  return (
    <section className="tryout" aria-label="取得の確認">
      <h3>取得の確認</h3>
      <Field name="userId" label="ユーザー ID">
        <input
          className="input"
          autoComplete="off"
          value={userId}
          onChange={(e) => setUserId(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
              e.preventDefault();
              void run();
            }
          }}
        />
      </Field>
      <button type="button" className="btn" disabled={isRunning} onClick={() => void run()}>
        {isRunning ? '取得中…' : 'この内容で試す'}
      </button>
      <div role="status">
        {result?.sources.map(({ columns, isFound, error }, i) => (
          <p key={i} className={error || !isFound ? 'result-ng' : 'result-ok'}>
            取得元 {i + 1}：{error ?? (isFound ? `取得できました（列：${columns.join('、')}）` : '該当する行がありません')}
          </p>
        ))}
        {rows && (
          <table className="table">
            <thead>
              <tr>
                <th>属性</th>
                <th>値</th>
              </tr>
            </thead>
            <tbody>
              {rows.map(({ name, value }) => (
                <tr key={name}>
                  <td>{KNOWN_ATTRIBUTES[name] ?? name}</td>
                  <td>{value || <span className="muted">（空）</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </section>
  );
}
