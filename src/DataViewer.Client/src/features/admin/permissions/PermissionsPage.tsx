import { useState } from 'react';
import { Navigate, NavLink, useParams } from 'react-router';
import { Loaded } from '../../../ui/Loaded';
import { Loading } from '../../../ui/Loading';
import type { GroupConfig } from '../groups/groupTypes';
import { flatten, type MenuItem } from '../menus/hierarchy';
import type { ScreenItem } from '../screens/screenTypes';
import { useAdminQuery, type Item } from '../shared/api';
import { saveOne } from '../shared/saveOne';
import { SettingsForm } from '../shared/SettingsForm';
import {
  EFFECT_LABELS,
  isSameSubject,
  nameOfSubject,
  SubjectAdder,
  subjectKey,
  SubjectName,
  type Effect,
  type Subject,
} from '../shared/subjects';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';
import { RIGHTS, type Right } from './rights';

interface Entry {
  subject: Subject;
  right: Right;
  effect: Effect;
}

interface Permissions extends Versioned<{ entries: Entry[] }> {
  /** 引き継ぐ元の設定。近い順。 */
  inherited: { key: string; label: string; entries: Entry[] }[];
}

const BASE = '/admin/permissions';

export function PermissionsPage() {
  const { id } = useParams();
  const menus = useAdminQuery<MenuItem[]>('menus');
  const screens = useAdminQuery<ScreenItem[]>('screens').data;
  const groups = useAdminQuery<Item<GroupConfig>[]>('groups');
  const configured = useAdminQuery<string[]>('permissions').data ?? [];

  return (
    <Loaded query={menus}>
      {(menuItems) => {
        const targets = [
          { key: 'Screen:*', name: 'すべての検索画面', depth: 0 },
          ...(screens ?? []).map((x) => ({ key: `Screen:${x.id}`, name: x.value.name, depth: 1 })),
          { key: 'Menu:*', name: 'すべてのメニュー', depth: 0 },
          ...flatten(menuItems).map((x) => ({ key: `Menu:${x.id}`, name: x.value.name, depth: x.depth + 1 })),
          { key: 'Admin:*', name: '設定画面', depth: 0 },
        ];
        const target = targets.find((x) => x.key === id);
        if (!target && id?.startsWith('Screen:') && !screens) {
          return <Loading />;
        }
        if (!target) {
          return <Navigate to={`${BASE}/${targets[0]!.key}`} replace />;
        }
        return (
          <div className="split-page">
            <div className="item-list">
              <ul aria-label="権限の対象">
                {targets.map(({ key, name, depth }) => (
                  <li key={key}>
                    <NavLink to={`${BASE}/${key}`} className="item item-marked" style={{ paddingLeft: 10 + depth * 16 }}>
                      <span title={name}>{name}</span>
                      {configured.includes(key) && <small>設定あり</small>}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
            <Loaded query={groups}>{(items) => <Target key={target.key} resource={target.key} name={target.name} groups={items} />}</Loaded>
          </div>
        );
      }}
    </Loaded>
  );
}

interface TargetProps {
  resource: string;
  name: string;
  groups: Item<GroupConfig>[];
}

function Target(props: TargetProps) {
  return (
    <Loaded query={useAdminQuery<Permissions>(`permissions/${props.resource}`)}>
      {(source) => <Editor {...props} source={source} />}
    </Loaded>
  );
}

function Editor({ resource, name, groups, source }: TargetProps & { source: Permissions }) {
  const form = useVersionedForm<{ entries: Entry[] }>({ source, save: saveOne(`permissions/${resource}`) });
  const { entries } = form.value;
  const [added, setAdded] = useState<Subject[]>([]);
  const rights = (Object.keys(RIGHTS) as Right[]).filter((x) => x === 'view' || resource.startsWith('Screen:'));

  // 未設定に戻しても、画面を開いている間は行を残す
  const subjects = [
    ...new Map(
      [
        ...source.value.entries.map((x) => x.subject),
        ...source.inherited.flatMap((x) => x.entries.map((y) => y.subject)),
        ...added,
        ...entries.map((x) => x.subject),
      ].map((x) => [subjectKey(x), x]),
    ).values(),
  ];

  const find = (list: Entry[], subject: Subject, right: Right) =>
    list.find((x) => x.right === right && isSameSubject(x.subject, subject));

  const cycle = (subject: Subject, right: Right) => {
    const current = find(entries, subject, right);
    const rest = entries.filter((x) => x !== current);
    const effect = !current ? 'allow' : current.effect === 'allow' ? 'deny' : undefined;
    form.change({ entries: effect ? [...rest, { subject, right, effect }] : rest });
  };

  const cell = (subject: Subject, right: Right) => {
    const effect = find(entries, subject, right)?.effect;
    const label = `${nameOfSubject(subject, groups)}の${RIGHTS[right]}`;
    const parent = effect
      ? undefined
      : source.inherited.map((x) => ({ from: x.label, entry: find(x.entries, subject, right) })).find((x) => x.entry);
    const note = parent && `${parent.from}の${EFFECT_LABELS[parent.entry!.effect]}を引き継ぐ`;
    return (
      <td key={right}>
        <button
          type="button"
          className={`effect effect-${effect ?? 'unset'}`}
          aria-label={`${label}：${effect ? EFFECT_LABELS[effect] : '未設定'}${note ? `（${note}）` : ''}`}
          title={note}
          onClick={() => cycle(subject, right)}
        >
          {effect ? EFFECT_LABELS[effect] : parent ? `（${EFFECT_LABELS[parent.entry!.effect]}）` : '未設定'}
        </button>
      </td>
    );
  };

  return (
    <SettingsForm form={form} title={`${name}の権限`}>
      <p className="settings-lead">
        欄を押すたびに「許可」「拒否」「未設定」と切り替わります。どこにも設定がない人は利用できません。
        {!resource.endsWith(':*') && 'かっこ付きの文字は、上位から引き継いだ設定です。'}
        {resource.startsWith('Screen:') &&
          '編集、行の追加と削除、出力、印刷は、それぞれの機能ができてから使われます。今は設定だけできます。'}
      </p>
      {subjects.length > 0 && (
        <div className="table-scroll">
          <table className="table permission-table">
            <thead>
              <tr>
                <th>相手</th>
                {rights.map((x) => (
                  <th key={x}>{RIGHTS[x]}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {subjects.map((subject) => (
                <tr key={subjectKey(subject)}>
                  <td>
                    <SubjectName subject={subject} groups={groups} />
                  </td>
                  {rights.map((right) => cell(subject, right))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <SubjectAdder groups={groups} existing={subjects} onAdd={(subject) => setAdded([...added, subject])} />
    </SettingsForm>
  );
}
