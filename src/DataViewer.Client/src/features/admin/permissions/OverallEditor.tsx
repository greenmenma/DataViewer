import { useState } from 'react';
import { apiSend } from '../../../api/client';
import { Loaded } from '../../../ui/Loaded';
import type { GroupConfig } from '../groups/groupTypes';
import { useAdminQuery, type Item } from '../shared/api';
import { SettingsForm } from '../shared/SettingsForm';
import { isSameSubject, SubjectAdder, type Effect, type Subject } from '../shared/subjects';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';
import { cycleEntry, EffectCell, findEntry, nextEffect, PermissionTable, uniqueSubjects, type Entry } from './permissionTable';
import { RIGHTS, type Right } from './rights';

interface Overall {
  /** 利用（システムに入れるか）。 */
  rules: { subject: Subject; effect: Effect }[];
  /** すべてのフォルダーと検索画面に引き継ぐ権限。 */
  entries: Entry[];
  /** 設定画面の利用。 */
  admins: Entry[];
  /** 3 つの設定それぞれの版番号。 */
  versions: { rules: number; entries: number; admins: number };
}

const PATH = 'permissions/overall';

const ALL_RIGHTS = Object.keys(RIGHTS) as Right[];

/** 「全体」：誰がこのシステムを使えて、何をできるか。 */
export function OverallEditor() {
  const groups = useAdminQuery<Item<GroupConfig>[]>('groups');
  const overall = useAdminQuery<Versioned<Overall>>(PATH);
  return (
    <Loaded query={groups}>
      {(items) => <Loaded query={overall}>{(source) => <Editor source={source} groups={items} />}</Loaded>}
    </Loaded>
  );
}

function Editor({ source, groups }: { source: Versioned<Overall>; groups: Item<GroupConfig>[] }) {
  const form = useVersionedForm<Overall>({
    source,
    save: (value, version, isConfirmed) =>
      apiSend<Versioned<Overall>>('PUT', `api/admin/${PATH}${isConfirmed ? '?confirmed=true' : ''}`, { value, version }),
  });
  const { rules, entries, admins } = form.value;
  const [added, setAdded] = useState<Subject[]>([]);
  const subjects = uniqueSubjects([...[...rules, ...entries, ...admins].map((x) => x.subject), ...added]);
  const ruleOf = (subject: Subject) => rules.find((x) => isSameSubject(x.subject, subject));

  const cycleRule = (subject: Subject) => {
    const current = ruleOf(subject);
    const effect = nextEffect(current?.effect);
    const rest = rules.filter((x) => x !== current);
    keep(subject);
    form.change({ rules: effect ? [...rest, { subject, effect }] : rest });
  };
  // すべて未設定に戻しても、画面を開いている間は行を残す
  const keep = (subject: Subject) => setAdded((x) => uniqueSubjects([...x, subject]));
  const remove = (subject: Subject) => {
    const others = <T extends { subject: Subject }>(list: T[]) => list.filter((x) => !isSameSubject(x.subject, subject));
    setAdded((x) => x.filter((y) => !isSameSubject(y, subject)));
    form.change({ rules: others(rules), entries: others(entries), admins: others(admins) });
  };

  return (
    <SettingsForm form={form} title="全体">
      <p className="settings-lead">
        「利用」を許可した人だけが、このシステムに入れます。「閲覧」から「印刷」までは、すべてのフォルダーと検索画面に引き継がれます。違うところだけ、それぞれの「権限」で変えてください。「設定画面」を許可した人は、管理者として設定を変えられます。
      </p>
      {!rules.some((x) => x.effect === 'allow') && (
        <p className="notice notice-warn">「利用」を誰にも許可していません。このままでは、設定ファイルで指定した管理者だけが利用できます。</p>
      )}
      <PermissionTable
        heads={['利用', ...ALL_RIGHTS.map((x) => RIGHTS[x]), '設定画面', '']}
        subjects={subjects}
        groups={groups}
        cells={(subject, name) => (
          <>
            <EffectCell label={`${name}の利用`} effect={ruleOf(subject)?.effect} onCycle={() => cycleRule(subject)} />
            {ALL_RIGHTS.map((right) => (
              <EffectCell
                key={right}
                label={`${name}の${RIGHTS[right]}`}
                effect={findEntry(entries, subject, right)?.effect}
                onCycle={() => {
                  keep(subject);
                  form.change({ entries: cycleEntry(entries, subject, right) });
                }}
              />
            ))}
            <EffectCell
              label={`${name}の設定画面`}
              effect={findEntry(admins, subject, 'view')?.effect}
              onCycle={() => {
                keep(subject);
                form.change({ admins: cycleEntry(admins, subject, 'view') });
              }}
            />
            <td>
              <button type="button" className="btn btn-quiet" aria-label={`「${name}」を外す`} onClick={() => remove(subject)}>
                外す
              </button>
            </td>
          </>
        )}
      />
      <SubjectAdder
        groups={groups}
        existing={subjects}
        onAdd={(subject) =>
          form.change({
            rules: [...rules, { subject, effect: 'allow' }],
            entries: [...entries, { subject, right: 'view', effect: 'allow' }],
          })
        }
      />
      <p className="field-hint">
        追加した相手は、すべてを閲覧できる状態で始まります。一部だけを見せるときは、「閲覧」を「未設定」にして、見せるフォルダーか検索画面の「権限」で許可します。拒否は許可より優先します。
      </p>
    </SettingsForm>
  );
}
