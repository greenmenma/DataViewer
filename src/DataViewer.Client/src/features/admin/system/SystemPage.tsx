import { apiSend } from '../../../api/client';
import { Check, Field } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import { useAdminQuery } from '../shared/api';
import { SettingsForm } from '../shared/SettingsForm';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';

interface SystemSettings {
  systemName: string;
  showConfidential: boolean;
  confidentialText: string;
  timeZone: string;
}

const PATH = 'settings/system';

const TIME_ZONES = Intl.supportedValuesOf('timeZone');

export function SystemPage() {
  return <Loaded query={useAdminQuery<Versioned<SystemSettings>>(PATH)}>{(source) => <Editor source={source} />}</Loaded>;
}

function Editor({ source }: { source: Versioned<SystemSettings> }) {
  const form = useVersionedForm({
    source,
    save: async (value, version) => {
      const saved = await apiSend<{ version: number }>('PUT', `api/admin/${PATH}`, { value, version });
      return { value, version: saved.version };
    },
  });
  const { value, change } = form;
  return (
    <SettingsForm form={form} title="システム">
      <Field name="systemName" label="システム名" required hint="ヘッダとブラウザーのタブに表示します。">
        <input
          className="input input-long"
          maxLength={100}
          value={value.systemName}
          onChange={(e) => change({ systemName: e.target.value })}
        />
      </Field>
      <div className="field">
        <div className="field-label">機密表示</div>
        <Check
          label="ヘッダの右側に表示する"
          checked={value.showConfidential}
          onChange={(showConfidential) => change({ showConfidential })}
        />
      </div>
      <Field name="confidentialText" label="機密表示の文字" required={value.showConfidential}>
        <input
          className="input"
          maxLength={50}
          value={value.confidentialText}
          onChange={(e) => change({ confidentialText: e.target.value })}
        />
      </Field>
      <Field name="timeZone" label="地域" required hint="「今日」や「今週」の条件と、時差のある日時の表示に使います。">
        <select className="input" value={value.timeZone} onChange={(e) => change({ timeZone: e.target.value })}>
          {(TIME_ZONES.includes(value.timeZone) ? TIME_ZONES : [value.timeZone, ...TIME_ZONES]).map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
      </Field>
    </SettingsForm>
  );
}
