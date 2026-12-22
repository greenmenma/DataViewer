import { Loaded } from '../../../ui/Loaded';
import type { GroupConfig } from '../groups/groupTypes';
import { useAdminQuery, type Item } from '../shared/api';
import { saveOne } from '../shared/saveOne';
import { SettingsForm } from '../shared/SettingsForm';
import { EFFECT_LABELS, nameOfSubject, SubjectAdder, subjectKey, SubjectName, type Effect, type Subject } from '../shared/subjects';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';

interface AccessRules {
  rules: { subject: Subject; effect: Effect }[];
}

export function AccessPage() {
  const groups = useAdminQuery<Item<GroupConfig>[]>('groups');
  const rules = useAdminQuery<Versioned<AccessRules>>('access-rules');
  return (
    <Loaded query={groups}>
      {(groupItems) => <Loaded query={rules}>{(source) => <Editor source={source} groups={groupItems} />}</Loaded>}
    </Loaded>
  );
}

function Editor({ source, groups }: { source: Versioned<AccessRules>; groups: Item<GroupConfig>[] }) {
  const form = useVersionedForm<AccessRules>({ source, save: saveOne('access-rules') });
  const { rules } = form.value;
  const setRules = (next: AccessRules['rules']) => form.change({ rules: next });

  return (
    <SettingsForm form={form} title="利用許可">
      <p className="settings-lead">
        ここで許可した人だけが、このシステムを利用できます。許可と拒否の両方に当てはまる人は、利用できません。
      </p>
      {!rules.some((x) => x.effect === 'allow') && (
        <p className="notice notice-warn">誰も許可していません。このままでは、設定ファイルで指定した管理者だけが利用できます。</p>
      )}
      {rules.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th>相手</th>
              <th>利用</th>
              <th>
                <span className="visually-hidden">操作</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {rules.map(({ subject, effect }, i) => {
              const name = nameOfSubject(subject, groups);
              return (
                <tr key={subjectKey(subject)}>
                  <td>
                    <SubjectName subject={subject} groups={groups} />
                  </td>
                  <td>
                    <button
                      type="button"
                      className={`effect effect-${effect}`}
                      aria-label={`${name}の利用：${EFFECT_LABELS[effect]}`}
                      onClick={() => setRules(rules.with(i, { subject, effect: effect === 'allow' ? 'deny' : 'allow' }))}
                    >
                      {EFFECT_LABELS[effect]}
                    </button>
                  </td>
                  <td>
                    <button
                      type="button"
                      className="btn btn-quiet"
                      aria-label={`「${name}」を外す`}
                      onClick={() => setRules(rules.toSpliced(i, 1))}
                    >
                      外す
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
      <SubjectAdder
        groups={groups}
        existing={rules.map((x) => x.subject)}
        onAdd={(subject) => setRules([...rules, { subject, effect: 'allow' }])}
      />
      <p className="field-hint">「許可」「拒否」のボタンを押すと切り替わります。</p>
    </SettingsForm>
  );
}
