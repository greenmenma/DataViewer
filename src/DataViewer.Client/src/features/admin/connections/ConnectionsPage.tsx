import { useState } from 'react';
import { Navigate, useNavigate, useParams } from 'react-router';
import { apiSend } from '../../../api/client';
import { Check, Field, type FieldErrors } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import { useAdminQuery, type Item } from '../shared/api';
import { EmptyItems, ItemList } from '../shared/ItemList';
import { SettingsForm } from '../shared/SettingsForm';
import { useRemove } from '../shared/useRemove';
import { useVersionedForm } from '../shared/useVersionedForm';

type Provider = 'sqlServer' | 'oracle' | 'postgreSql';

interface Account {
  userName: string;
  hasPassword: boolean;
}

export interface Connection {
  name: string;
  provider: Provider;
  host: string;
  port: number | null;
  database: string;
  integratedSecurity: boolean;
  trustServerCertificate: boolean;
  read: Account | null;
  write: Account | null;
}

type AccountForm = Account & { password: string };

/** 入力欄に合わせた形。数値も入力中は文字で持つ。 */
interface ConnectionForm extends Omit<Connection, 'port' | 'read' | 'write'> {
  port: string;
  read: AccountForm;
  hasWrite: boolean;
  write: AccountForm;
}

const PROVIDERS: Record<Provider, { name: string; port: number; database: string }> = {
  sqlServer: { name: 'SQL Server', port: 1433, database: 'データベース' },
  oracle: { name: 'Oracle', port: 1521, database: 'サービス名' },
  postgreSql: { name: 'PostgreSQL', port: 5432, database: 'データベース' },
};

const NO_ACCOUNT: Account = { userName: '', hasPassword: false };

const NEW: Item<Connection> = {
  id: '',
  version: 0,
  value: {
    name: '',
    provider: 'sqlServer',
    host: '',
    port: null,
    database: '',
    integratedSecurity: false,
    trustServerCertificate: false,
    read: null,
    write: null,
  },
};

const BASE = '/admin/connections';

export function ConnectionsPage() {
  const { id } = useParams();
  const list = useAdminQuery<Item<Connection>[]>('connections');
  return (
    <Loaded query={list}>
      {(items) => {
        const selected = id === 'new' ? NEW : items.find((x) => x.id === id);
        if (!selected && items[0]) {
          return <Navigate to={`${BASE}/${items[0].id}`} replace />;
        }
        return (
          <div className="split-page">
            <ItemList
              label="接続の一覧"
              base={BASE}
              addLabel="接続を追加"
              items={items.map((x) => ({ id: x.id, name: x.value.name, note: PROVIDERS[x.value.provider].name }))}
            />
            {selected ? (
              <Editor key={selected.id} item={selected} />
            ) : (
              <EmptyItems
                title="接続がまだありません"
                body="「接続を追加」から、検索するデータベースや、表示名のマスタを読むデータベースを登録してください。"
              />
            )}
          </div>
        );
      }}
    </Loaded>
  );
}

function toForm({ port, read, write, ...rest }: Connection): ConnectionForm {
  return {
    ...rest,
    port: port?.toString() ?? '',
    read: { ...(read ?? NO_ACCOUNT), password: '' },
    hasWrite: write !== null,
    write: { ...(write ?? NO_ACCOUNT), password: '' },
  };
}

function toInput({ port, read, hasWrite, write, ...rest }: ConnectionForm) {
  const account = ({ userName, password }: AccountForm) => ({ userName, password: password || null });
  return { ...rest, port: port ? Number(port) : null, read: account(read), write: hasWrite ? account(write) : null };
}

/** 接続先かユーザー名が変わると、保存済みのパスワードは使えない。 */
function keepsPassword(form: ConnectionForm, saved: ConnectionForm, account: 'read' | 'write') {
  const port = (x: ConnectionForm) => Number(x.port) || PROVIDERS[x.provider].port;
  return (
    saved[account].hasPassword &&
    form.provider === saved.provider &&
    form.host.trim().toLowerCase() === saved.host.toLowerCase() &&
    port(form) === port(saved) &&
    form.database.trim() === saved.database &&
    form[account].userName.trim() === saved[account].userName
  );
}

function Editor({ item }: { item: Item<Connection> }) {
  const navigate = useNavigate();
  const remove = useRemove();
  // 結果は、確かめたときの入力と一緒に持つ。入力が変わったら当てにならないため出さない
  const [test, setTest] = useState<
    { isRunning: true; input: string } | { isRunning: false; input: string; ok: boolean; message: string }
  >();
  const saved = toForm(item.value);
  const validate = (value: ConnectionForm) => {
    const errors: FieldErrors = {};
    for (const account of ['read', 'write'] as const) {
      const isUsed = !value.integratedSecurity && (account === 'read' || value.hasWrite);
      if (isUsed && !value[account].password && !keepsPassword(value, saved, account)) {
        errors[`${account}.password`] = saved[account].hasPassword
          ? '接続先かユーザー名を変えたため、パスワードを入力し直してください。'
          : 'パスワードを入力してください。';
      }
    }
    return errors;
  };
  const form = useVersionedForm<ConnectionForm>({
    source: { value: saved, version: item.version },
    isNew: !item.id,
    validate,
    save: async (value, version, isConfirmed) => {
      const body = { value: toInput(value), version };
      const result = item.id
        ? await apiSend<Item<Connection>>('PUT', `api/admin/connections/${item.id}${isConfirmed ? '?confirmed=true' : ''}`, body)
        : await apiSend<Item<Connection>>('POST', 'api/admin/connections', body);
      return { id: result.id, value: toForm(result.value), version: result.version };
    },
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(`${BASE}/${id}`);
      }
    },
  });
  const { value } = form;
  const provider = PROVIDERS[value.provider];

  const change = (patch: Partial<ConnectionForm>) => {
    // 確認中の印は残す（結果は、入力が違えば出さない）
    setTest((x) => (x?.isRunning ? x : undefined));
    form.change(patch);
  };

  const runTest = async () => {
    const input = toInput(value);
    const key = JSON.stringify(input);
    setTest({ isRunning: true, input: key });
    try {
      const result = await apiSend<{ ok: boolean; message: string }>('POST', 'api/admin/connections/test', {
        id: item.id || null,
        value: input,
      });
      setTest((x) => (x?.input === key ? { isRunning: false, input: key, ...result } : x));
    } catch (error) {
      setTest((x) => (x?.input === key ? undefined : x));
      form.fail(error);
    }
  };
  const isCurrentTest = test?.input === JSON.stringify(toInput(value));

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : '新しい接続'}
      actions={
        item.id && (
          <button
            type="button"
            className="btn"
            onClick={() =>
              void remove({
                path: `api/admin/connections/${item.id}?version=${item.version}`,
                name: item.value.name,
                onRemoved: () => void navigate(BASE),
              })
            }
          >
            削除
          </button>
        )
      }
    >
      <Field name="name" label="名前" required>
        <input className="input" maxLength={100} value={value.name} onChange={(e) => change({ name: e.target.value })} />
      </Field>
      <Field name="provider" label="種類">
        <select
          className="input"
          value={value.provider}
          onChange={(e) => {
            const next = e.target.value as Provider;
            change({ provider: next, ...(next !== 'sqlServer' && { integratedSecurity: false, trustServerCertificate: false }) });
          }}
        >
          {Object.entries(PROVIDERS).map(([key, { name }]) => (
            <option key={key} value={key}>
              {name}
            </option>
          ))}
        </select>
      </Field>
      <Field name="host" label="サーバー" required>
        <input
          className="input input-long"
          autoComplete="off"
          value={value.host}
          onChange={(e) => change({ host: e.target.value })}
        />
      </Field>
      <Field name="port" label="ポート" hint={`空欄なら ${provider.port} を使います。`}>
        <input
          className="input input-short"
          inputMode="numeric"
          value={value.port}
          onChange={(e) => change({ port: e.target.value.replace(/\D/g, '') })}
        />
      </Field>
      <Field name="database" label={provider.database} required>
        <input className="input" autoComplete="off" value={value.database} onChange={(e) => change({ database: e.target.value })} />
      </Field>
      {value.provider === 'sqlServer' && (
        <div className="field">
          <div className="field-label">接続の方法</div>
          <div className="field-body">
            <Check
              label="Windows 認証で接続する"
              checked={value.integratedSecurity}
              onChange={(integratedSecurity) => change({ integratedSecurity })}
            />
            <Check
              label="サーバー証明書を確かめない"
              checked={value.trustServerCertificate}
              onChange={(trustServerCertificate) => change({ trustServerCertificate })}
            />
            {value.trustServerCertificate && (
              <p className="field-hint">なりすましを見抜けなくなります。社内の信頼できるサーバーだけで使ってください。</p>
            )}
          </div>
        </div>
      )}
      {!value.integratedSecurity && (
        <>
          <AccountFields
            name="read"
            label="参照用"
            account={value.read}
            keepsPassword={keepsPassword(value, saved, 'read')}
            onChange={(read) => change({ read })}
          />
          <div className="field">
            <div className="field-label">更新用</div>
            <Check
              label="更新には別のアカウントを使う"
              checked={value.hasWrite}
              onChange={(hasWrite) => change({ hasWrite })}
            />
          </div>
          {value.hasWrite && (
            <AccountFields
              name="write"
              label="更新用"
              account={value.write}
              keepsPassword={keepsPassword(value, saved, 'write')}
              onChange={(write) => change({ write })}
            />
          )}
        </>
      )}
      <div className="field">
        <div className="field-label" />
        <div className="field-body field-inline">
          <button type="button" className="btn" disabled={test?.isRunning} onClick={() => void runTest()}>
            {test?.isRunning ? '確認中…' : '接続を確認'}
          </button>
          <span role="status">
            {test && !test.isRunning && isCurrentTest && <span className={test.ok ? 'result-ok' : 'result-ng'}>{test.message}</span>}
          </span>
        </div>
      </div>
    </SettingsForm>
  );
}

interface AccountFieldsProps {
  name: 'read' | 'write';
  label: string;
  account: AccountForm;
  keepsPassword: boolean;
  onChange: (account: AccountForm) => void;
}

function AccountFields({ name, label, account, keepsPassword, onChange }: AccountFieldsProps) {
  return (
    <>
      <Field name={`${name}.userName`} label={`${label}のユーザー名`} required>
        <input
          className="input"
          autoComplete="off"
          value={account.userName}
          onChange={(e) => onChange({ ...account, userName: e.target.value })}
        />
      </Field>
      <Field
        name={`${name}.password`}
        label={`${label}のパスワード`}
        required={!keepsPassword}
        hint={keepsPassword ? '変えるときだけ入力してください。' : undefined}
      >
        <input
          className="input"
          type="password"
          // ブラウザーに保存した、ログイン用のパスワードを入れさせない
          autoComplete="new-password"
          placeholder={keepsPassword ? '保存済み' : ''}
          value={account.password}
          onChange={(e) => onChange({ ...account, password: e.target.value })}
        />
      </Field>
    </>
  );
}
