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
}

const PATH = 'settings/system';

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
    </SettingsForm>
  );
}
