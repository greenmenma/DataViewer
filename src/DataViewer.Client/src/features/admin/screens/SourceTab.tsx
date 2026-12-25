import { useState } from 'react';
import { apiGet } from '../../../api/client';
import { Field } from '../../../ui/Field';
import { SqlEditor } from '../../../ui/SqlEditor';
import { useAdminQuery, type Item } from '../shared/api';
import { ConnectionSelect } from '../shared/ConnectionSelect';
import { PathInput } from '../shared/PathInput';
import { ColumnChecks } from './ColumnChecks';
import { PreviewPanel } from './PreviewPanel';
import type { ScreenConfig, ScreenSource } from './screenTypes';

export interface ScreenTabProps {
  value: ScreenConfig;
  change: (patch: Partial<ScreenConfig>) => void;
}

interface SourceTabProps extends ScreenTabProps {
  /** 親の URL。最上位なら空。 */
  parentPath: string;
  onError: (error: unknown) => void;
}

/** 名前と URL、どこから行を取るか。 */
export function SourceTab({ value, change, parentPath, onError }: SourceTabProps) {
  const { source } = value;
  const setSource = (patch: Partial<ScreenSource>) => change({ source: { ...source, ...patch } });

  const caseNote = caseNoteOf(useProviderOf(value.connectionId));
  return (
    <>
      <Field name="name" label="名前" required>
        <input className="input" maxLength={100} value={value.name} onChange={(e) => change({ name: e.target.value })} />
      </Field>
      <Field name="path" label="URL" required hint={`${parentPath ? '親の部分は、親のフォルダーで変えます。' : ''}日本語も使えます。`}>
        <PathInput value={value.path} parentPath={parentPath} onChange={(path) => change({ path })} />
      </Field>
      <Field name="connectionId" label="接続" required hint={caseNote}>
        <ConnectionSelect value={value.connectionId} onChange={(connectionId) => change({ connectionId })} />
      </Field>
      <fieldset className="field">
        <legend className="visually-hidden">行の取り方</legend>
        <span className="field-label" aria-hidden="true">
          行の取り方
        </span>
        <div className="checks">
          {(
            [
              ['table', '表かビューを選ぶ'],
              ['sql', 'SQL を書く'],
            ] as const
          ).map(([mode, label]) => (
            <label key={mode} className="check">
              <input type="radio" name="source-mode" checked={source.mode === mode} onChange={() => setSource({ mode })} />
              {label}
            </label>
          ))}
        </div>
      </fieldset>
      {source.mode === 'table' ? (
        <TableFields connectionId={value.connectionId} source={source} onChange={setSource} />
      ) : (
        <>
          <Field
            name="source.withClause"
            label="WITH 句"
            isWide
            hint="なくてもかまいません。先頭の「WITH」は書かずに、「名前 AS (SELECT …)」から始めます。"
          >
            <SqlEditor value={source.withClause} onChange={(withClause) => setSource({ withClause })} />
          </Field>
          <Field
            name="source.sql"
            label="SQL"
            isWide
            required
            hint={
              <>
                SELECT 文を 1 つ書きます。<code>:userId</code>、<code>:displayName</code>、<code>:department</code>、
                <code>:today</code> には、開いた人の情報と今日の日付が入ります。集計の前に絞り込むときは、
                <code>{'WHERE {{filter}}'}</code> と書いた位置に利用者の条件が入ります。
              </>
            }
          >
            <SqlEditor value={source.sql} onChange={(sql) => setSource({ sql })} />
          </Field>
        </>
      )}
      <Field name="source.timeoutSeconds" label="制限時間（秒）" hint="1〜300 秒。超えると検索を止めて、条件を絞るよう案内します。">
        <NumberInput value={source.timeoutSeconds} onChange={(timeoutSeconds) => setSource({ timeoutSeconds })} />
      </Field>
      <PreviewPanel value={value} change={change} onError={onError} />
      <ColumnChecks
        name="source.keyColumns"
        label="行を一意にする列"
        hint="主キーのように、組み合わせが重ならない列を選びます。スクロールで続きを読むときに、行の抜けや重複を防ぎます。"
        columns={value.columns}
        selected={source.keyColumns}
        onChange={(keyColumns) => setSource({ keyColumns })}
      />
    </>
  );
}

interface NumberInputProps {
  value: number;
  onChange: (value: number) => void;
  [attribute: string]: unknown;
}

/** 整数の入力欄。空のときは 0 として扱い、範囲はサーバーが確かめる。 */
export function NumberInput({ value, onChange, ...rest }: NumberInputProps) {
  return (
    <input
      className="input input-short"
      inputMode="numeric"
      autoComplete="off"
      value={value === 0 ? '' : value}
      onChange={(e) => onChange(Number(e.target.value.normalize('NFKC').replace(/\D/g, '').slice(0, 6)))}
      {...rest}
    />
  );
}

interface TableName {
  schema: string | null;
  name: string;
  isView: boolean;
}

interface TableFieldsProps {
  connectionId: string;
  source: ScreenSource;
  onChange: (patch: Partial<ScreenSource>) => void;
}

const MAX_TABLES = 200;

function TableFields({ connectionId, source, onChange }: TableFieldsProps) {
  // 一覧は、探したときの接続と一緒に持つ。接続を変えたら、前の接続の一覧は出さない
  const [state, setFound] = useState<{ tables?: TableName[]; error?: string; isLoading?: boolean; connectionId?: string }>({});
  const found = state.connectionId === connectionId ? state : {};

  const search = async () => {
    if (!connectionId || found.isLoading) return;
    setFound({ isLoading: true, connectionId });
    try {
      const query = new URLSearchParams({ search: source.table ?? '' });
      const tables = await apiGet<TableName[]>(`api/admin/connections/${connectionId}/tables?${query}`);
      setFound((x) => (x.connectionId === connectionId ? { tables, connectionId } : x));
    } catch (error) {
      const message = error instanceof Error ? error.message : '一覧を取得できませんでした。';
      setFound((x) => (x.connectionId === connectionId ? { error: message, connectionId } : x));
    }
  };

  return (
    <>
      <Field
        name="source.table"
        label="表かビューの名前"
        required
        hint="名前の一部を入れて「一覧から探す」を押すと、選べます。大文字と小文字は、DB にある名前と同じにします。"
      >
        <input
          className="input"
          autoComplete="off"
          spellCheck={false}
          maxLength={128}
          value={source.table ?? ''}
          onChange={(e) => onChange({ table: e.target.value })}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
              e.preventDefault();
              void search();
            }
          }}
        />
      </Field>
      <div className="table-finder">
        <button type="button" className="btn" disabled={!connectionId || found.isLoading} onClick={() => void search()}>
          {found.isLoading ? '探しています…' : '一覧から探す'}
        </button>
        <div role="status">
          {found.error && <span className="field-error">{found.error}</span>}
          {found.tables?.length === 0 && '見つかりません。名前の一部だけにするか、権限を確かめてください。'}
          {found.tables && found.tables.length >= MAX_TABLES && `先頭の ${MAX_TABLES} 件です。名前を長くすると絞れます。`}
        </div>
        {found.tables && found.tables.length > 0 && (
          <ul aria-label="見つかった表とビュー">
            {found.tables.map((x) => (
              <li key={`${x.schema}.${x.name}`}>
                <button
                  type="button"
                  className="btn btn-quiet"
                  onClick={() => {
                    onChange({ schema: x.schema, table: x.name });
                    setFound({});
                  }}
                >
                  {x.schema && `${x.schema}.`}
                  {x.name}
                  {x.isView && '（ビュー）'}
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
      <Field name="source.schema" label="所有者（スキーマ）" hint="空にすると、接続するユーザーの既定の場所を探します。">
        <input
          className="input"
          autoComplete="off"
          spellCheck={false}
          maxLength={128}
          value={source.schema ?? ''}
          onChange={(e) => onChange({ schema: e.target.value || null })}
        />
      </Field>
    </>
  );
}

/** 選んだ接続の DB の種類。まだ選んでいなければ undefined。 */
function useProviderOf(connectionId: string): string | undefined {
  const { data = [] } = useAdminQuery<Item<{ provider: string }>[]>('connections');
  return data.find((x) => x.id === connectionId)?.value.provider;
}

/** 文字の検索で大文字と小文字を区別するかは DB によって違うため、利用者に起きることを示す。 */
function caseNoteOf(provider: string | undefined): string | undefined {
  switch (provider) {
    case 'oracle':
      return 'Oracle では、文字の検索で大文字と小文字を区別します（「abc を含む」で「ABC」は出ません）。';
    case 'postgreSql':
      return 'PostgreSQL では、文字の検索で大文字と小文字を区別します（「abc を含む」で「ABC」は出ません）。';
    case 'sqlServer':
      return 'SQL Server では、文字の検索で大文字と小文字を区別するかは DB の照合順序によります（多くは区別しません）。';
    default:
      return undefined;
  }
}
