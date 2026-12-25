import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { ApiError, apiSend } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';
import { Check } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import type { GroupConfig } from '../groups/groupTypes';
import { nodePath, OVERALL } from '../menus/nodes';
import { useAdminQuery, type Item } from '../shared/api';
import { saveOne } from '../shared/saveOne';
import { SettingsForm } from '../shared/SettingsForm';
import { SubjectAdder, type Subject } from '../shared/subjects';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';
import { cycleEntry, EffectCell, findEntry, PermissionTable, uniqueSubjects, type Entry } from './permissionTable';
import { RIGHTS, type Right } from './rights';

interface PermissionsValue {
  entries: Entry[];
  /** 上のフォルダーと「全体」の設定を引き継ぐか。 */
  inherits: boolean;
}

interface Permissions extends Versioned<PermissionsValue> {
  /** 引き継ぐ元の設定。近い順。 */
  inherited: { key: string; label: string; entries: Entry[] }[];
  /** 前の版で、検索画面を開くボタンだけに付けた権限。残っていなければ null。 */
  button?: string | null;
}

interface PermissionEditorProps {
  /** 「Menu:…」か「Screen:…」。 */
  resource: string;
  name: string;
  /** 外部の URL。見えるかどうかだけを決める。 */
  isLink?: boolean;
}

/** フォルダーか検索画面の、個別の権限。 */
export function PermissionEditor(props: PermissionEditorProps) {
  const groups = useAdminQuery<Item<GroupConfig>[]>('groups');
  const permissions = useAdminQuery<Permissions>(`permissions/${props.resource}`);
  return (
    <Loaded query={groups}>
      {(items) => <Loaded query={permissions}>{(source) => <Editor {...props} source={source} groups={items} />}</Loaded>}
    </Loaded>
  );
}

function Editor({ resource, name, isLink = false, groups, source }: PermissionEditorProps & { source: Permissions; groups: Item<GroupConfig>[] }) {
  const form = useVersionedForm<PermissionsValue>({ source, save: saveOne(`permissions/${resource}`) });
  const { entries, inherits } = form.value;
  const [added, setAdded] = useState<Subject[]>([]);
  const rights = isLink ? (['view'] as const) : (Object.keys(RIGHTS) as Right[]);
  const inherited = inherits ? source.inherited : [];

  // 未設定に戻しても、画面を開いている間は行を残す
  const subjects = uniqueSubjects([
    ...source.value.entries.map((x) => x.subject),
    ...inherited.flatMap((x) => x.entries.map((y) => y.subject)),
    ...added,
    ...entries.map((x) => x.subject),
  ]);
  const parentOf = (subject: Subject, right: Right) => {
    const found = inherited.map((x) => ({ from: x.label, entry: findEntry(x.entries, subject, right) })).find((x) => x.entry);
    return found && { from: found.from, effect: found.entry!.effect };
  };

  return (
    <SettingsForm form={form} title={`${name}の権限`}>
      <p className="settings-lead">
        違うところだけを設定します。欄を押すたびに「許可」「拒否」「未設定」と切り替わります。かっこ付きの文字は、上から引き継いだ結果です。「
        <Link to={nodePath(OVERALL)}>全体</Link>」で利用を許可していない人は、ここで許可しても使えません。
      </p>
      {source.button && <ButtonPermission resource={source.button} canRemove={!form.isDirty} />}
      <Check
        label="上のフォルダーと「全体」の設定を引き継ぐ"
        checked={inherits}
        onChange={(next) => form.change({ inherits: next })}
      />
      {!inherits && <p className="notice notice-warn">引き継がないため、ここで「許可」にした人だけが使えます。</p>}
      <PermissionTable
        heads={rights.map((x) => RIGHTS[x])}
        subjects={subjects}
        groups={groups}
        cells={(subject, subjectName) =>
          rights.map((right) => (
            <EffectCell
              key={right}
              label={`${subjectName}の${RIGHTS[right]}`}
              effect={findEntry(entries, subject, right)?.effect}
              inherited={parentOf(subject, right)}
              onCycle={() => form.change({ entries: cycleEntry(entries, subject, right) })}
            />
          ))
        }
      />
      <SubjectAdder groups={groups} existing={subjects} onAdd={(subject) => setAdded([...added, subject])} />
    </SettingsForm>
  );
}

/** 前の版で、ボタンだけに付けた権限の案内。今は画面の権限だけで決めるため、消せるようにする。 */
function ButtonPermission({ resource, canRemove }: { resource: string; canRemove: boolean }) {
  const { toast, confirm } = useFeedback();
  const queryClient = useQueryClient();
  const remove = async () => {
    const isAccepted = await confirm({
      title: 'ボタンだけの権限を消しますか？',
      body: <p>消すと、この検索画面を見られる人には、メニューのボタンも見えるようになります。</p>,
      action: '消す',
      isDanger: true,
    });
    if (!isAccepted) return;
    try {
      await apiSend('DELETE', `api/admin/permissions/${resource}`);
      toast('ボタンだけの権限を消しました');
      await queryClient.invalidateQueries();
    } catch (error) {
      if (!(error instanceof ApiError)) throw error;
      await confirm({ title: '消せませんでした', body: <p>{error.message}</p> });
    }
  };
  return (
    <div className="notice notice-warn">
      <p>以前の設定で、メニューのボタンだけに別の権限が付いています。ボタンは、下の権限とその権限の両方で許可された人だけに見えます。</p>
      <button type="button" className="btn" disabled={!canRemove} onClick={() => void remove()}>
        ボタンだけの権限を消す
      </button>
    </div>
  );
}
