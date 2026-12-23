import { useQuery } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { ApiError, apiSend } from '../../../api/client';
import { Check, Field } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import { useAdminQuery } from '../shared/api';
import { SettingsForm } from '../shared/SettingsForm';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';

type Mode = 'windows' | 'entraId' | 'development';

interface UserIdRule {
  stripDomain: boolean;
  stripUpnSuffix: boolean;
  casing: 'keep' | 'upper' | 'lower';
}

interface EntraId {
  tenantId: string;
  clientId: string;
  userIdClaim: string;
}

interface AuthenticationSettings {
  mode: Mode;
  userIdRule: UserIdRule;
  entraId: EntraId | null;
}

interface AuthenticationSource extends Versioned<AuthenticationSettings> {
  /** 今動いている方式。保存した方式は再起動後に有効になる。 */
  running: { mode: Mode; userIdRule: UserIdRule };
  /** サーバーの設定ファイルで決まっている項目。 */
  overridden: string[];
  clientSecretConfigured: boolean;
}

const PATH = 'settings/authentication';

const MODE_NAMES: Record<Mode, string> = { windows: 'Windows 認証', entraId: 'Entra ID', development: '開発用ログイン' };

const EMPTY_ENTRA_ID: EntraId = { tenantId: '', clientId: '', userIdClaim: 'preferred_username' };

const LOCKED_HINT = 'サーバーの設定ファイルで決まっているため、ここでは変えられません。';

export function AuthenticationPage() {
  return (
    <Loaded query={useAdminQuery<AuthenticationSource>(PATH)}>{(source) => <Editor source={source} />}</Loaded>
  );
}

function Editor({ source }: { source: AuthenticationSource }) {
  const [savedMode, setSavedMode] = useState(source.value.mode);
  const form = useVersionedForm({
    source,
    save: async (value, version, isConfirmed) => {
      const query = isConfirmed ? '?confirmed=true' : '';
      const saved = await apiSend<{ version: number }>('PUT', `api/admin/${PATH}${query}`, { value, version });
      return { value, version: saved.version };
    },
    onSaved: (saved) => setSavedMode(saved.value.mode),
  });
  const { value, change } = form;
  const ruleLabelId = useId();
  const entraId = value.entraId ?? EMPTY_ENTRA_ID;
  const isLocked = (name: string) => source.overridden.includes(name);
  const lockHint = (name: string) => (isLocked(name) ? LOCKED_HINT : undefined);
  const changeRule = (patch: Partial<UserIdRule>) => change({ userIdRule: { ...value.userIdRule, ...patch } });
  // 設定ファイルで決まっている項目は、保存した値ではなく動いている値で示し、変換の確認にも使う
  const ruleOf = <K extends keyof UserIdRule>(key: K): UserIdRule[K] =>
    isLocked(`userIdRule.${key}`) ? source.running.userIdRule[key] : value.userIdRule[key];
  const effectiveRule: UserIdRule = { stripDomain: ruleOf('stripDomain'), stripUpnSuffix: ruleOf('stripUpnSuffix'), casing: ruleOf('casing') };
  const changeEntraId = (patch: Partial<EntraId>) => change({ entraId: { ...entraId, ...patch } });

  return (
    <SettingsForm form={form} title="認証">
      {/* 方式が設定ファイルで決まっているときは、再起動しても保存した方式にはならない */}
      {!isLocked('mode') && savedMode !== source.running.mode && (
        <p className="notice notice-warn">
          保存した方式（{MODE_NAMES[savedMode]}）は、アプリの再起動後に有効になります。今は「{MODE_NAMES[source.running.mode]}」で動いています。
        </p>
      )}
      <Field name="mode" label="方式" hint={lockHint('mode')}>
        <select
          className="input"
          value={value.mode}
          disabled={isLocked('mode')}
          onChange={(e) => change({ mode: e.target.value as Mode })}
        >
          {value.mode === 'development' && <option value="development">{MODE_NAMES.development}</option>}
          <option value="windows">{MODE_NAMES.windows}</option>
          <option value="entraId">{MODE_NAMES.entraId}</option>
        </select>
      </Field>
      {/* 読み上げでまとまりとして伝わるよう、見出しを名前にした group にする */}
      <div className="field" role="group" aria-labelledby={ruleLabelId}>
        <div className="field-label" id={ruleLabelId}>
          ユーザー ID の変換
        </div>
        <div className="field-body">
          <Check
            label="ドメインを除く"
            checked={effectiveRule.stripDomain}
            disabled={isLocked('userIdRule.stripDomain')}
            onChange={(stripDomain) => changeRule({ stripDomain })}
          />
          <Check
            label="@ より前を使う"
            checked={effectiveRule.stripUpnSuffix}
            disabled={isLocked('userIdRule.stripUpnSuffix')}
            onChange={(stripUpnSuffix) => changeRule({ stripUpnSuffix })}
          />
          <label className="check">
            大文字・小文字
            <select
              className="input"
              value={effectiveRule.casing}
              disabled={isLocked('userIdRule.casing')}
              onChange={(e) => changeRule({ casing: e.target.value as UserIdRule['casing'] })}
            >
              <option value="upper">大文字に統一</option>
              <option value="lower">小文字に統一</option>
              <option value="keep">そのまま</option>
            </select>
          </label>
          {['userIdRule.stripDomain', 'userIdRule.stripUpnSuffix', 'userIdRule.casing'].some(isLocked) && (
            <p className="field-hint">サーバーの設定ファイルで決まっている項目は、ここでは変えられません。</p>
          )}
        </div>
      </div>
      <ConvertPreview rule={effectiveRule} mode={value.mode} />

      <h3 className="settings-subhead">
        {value.mode === 'entraId' ? 'Entra ID の設定' : 'Entra ID の設定（切り替えるときに使う）'}
      </h3>
      <Field name="entraId.tenantId" label="テナント ID" required={value.mode === 'entraId'} hint={lockHint('entraId.tenantId')}>
        <input
          className="input input-long"
          value={entraId.tenantId}
          disabled={isLocked('entraId.tenantId')}
          onChange={(e) => changeEntraId({ tenantId: e.target.value })}
        />
      </Field>
      <Field name="entraId.clientId" label="クライアント ID" required={value.mode === 'entraId'} hint={lockHint('entraId.clientId')}>
        <input
          className="input input-long"
          value={entraId.clientId}
          disabled={isLocked('entraId.clientId')}
          onChange={(e) => changeEntraId({ clientId: e.target.value })}
        />
      </Field>
      <Field
        name="entraId.userIdClaim"
        label="ID に使う項目"
        hint={
          lockHint('entraId.userIdClaim') ??
          'preferred_username（サインインの名前）は変わることがあります。oid を選ぶと、ユーザー ID は GUID（00000000-0000-0000-0000-000000000000 の形）になります。その場合、利用許可・権限・グループには GUID を登録してください。'
        }
      >
        <select
          className="input"
          value={entraId.userIdClaim}
          disabled={isLocked('entraId.userIdClaim')}
          onChange={(e) => changeEntraId({ userIdClaim: e.target.value })}
        >
          <option value="preferred_username">preferred_username</option>
          <option value="oid">oid</option>
        </select>
      </Field>
      <TenantCheck tenantId={entraId.tenantId} />
      {source.clientSecretConfigured && <p>クライアントシークレットは、サーバーの設定にあります。</p>}
      <p className="settings-lead">
        変更はアプリの再起動後に有効になります。誤って入れなくなったときは、サーバーの appsettings.local.json の Authentication:Mode で戻せます。
      </p>
    </SettingsForm>
  );
}

function ConvertPreview({ rule, mode }: { rule: UserIdRule; mode: Mode }) {
  const [sample, setSample] = useState(mode === 'entraId' ? 'u1001@example.co.jp' : 'EXAMPLE\\u1001');
  const converted = useQuery({
    queryKey: ['admin', 'authentication-convert', rule, sample],
    queryFn: ({ signal }) =>
      apiSend<{ userId: string }>('POST', `api/admin/${PATH}/convert`, { rule, sample }, { signal }),
    enabled: sample.trim().length > 0,
    retry: false,
  });
  return (
    <>
      <Field label="試すログイン名" hint="ログインの名前を入れると、変換後のユーザー ID を示します。">
        <input className="input" value={sample} onChange={(e) => setSample(e.target.value)} />
      </Field>
      <div className="field">
        <div className="field-label">変換の確認</div>
        <p role="status" className="field-body">
          {converted.data
            ? `${sample} は ${converted.data.userId} になります`
            : converted.error instanceof ApiError
              ? 'このログイン名からは、ユーザー ID を取り出せません。'
              : ''}
        </p>
      </div>
    </>
  );
}

function TenantCheck({ tenantId }: { tenantId: string }) {
  const [result, setResult] = useState<{ ok: boolean; message: string | null }>();
  const [isChecking, setIsChecking] = useState(false);
  return (
    <div className="field">
      <div className="field-label" />
      <div className="field-body">
        <button
          type="button"
          className="btn"
          disabled={isChecking || tenantId.trim().length === 0}
          onClick={async () => {
            setIsChecking(true);
            try {
              setResult(await apiSend('POST', `api/admin/${PATH}/check`, { tenantId }));
            } catch {
              setResult({ ok: false, message: '確認できませんでした。もう一度お試しください。' });
            } finally {
              setIsChecking(false);
            }
          }}
        >
          {isChecking ? '確認中…' : '設定を確認'}
        </button>
        {result && (
          <p role="status" className={result.ok ? 'field-hint' : 'notice notice-error'}>
            {result.ok ? 'テナントが見つかりました。クライアント ID の正しさは、実際にサインインして確かめてください。' : result.message}
          </p>
        )}
      </div>
    </div>
  );
}
