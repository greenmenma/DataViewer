import { useContext } from 'react';
import { Check, Field, FieldErrorsContext } from '../../../ui/Field';
import { ListInput } from '../../../ui/ListInput';
import { SqlEditor } from '../../../ui/SqlEditor';
import { useAdminQuery, type Item } from '../shared/api';
import { KNOWN_ATTRIBUTES } from '../shared/attributes';
import { ConnectionSelect } from '../shared/ConnectionSelect';
import { FilterBuilder, TEXT_OPERATORS } from '../shared/FilterBuilder';
import type { Versioned } from '../shared/useVersionedForm';
import type { UserSourceConfig } from '../user-source/UserSourcePage';
import type { GroupConfig, GroupRule } from './groupTypes';

export const RULE_NAMES: Record<GroupRule['kind'], string> = {
  sqlPerUser: 'SQL（1 人ずつ）',
  sqlList: 'SQL（一覧）',
  attribute: '属性の条件',
  users: 'ユーザーの指定',
  groups: '他のグループ',
};

const PARAMETERS = ':userId、:displayName、:department、:today を使えます。';

interface RuleFieldsProps {
  /** 例："rules[0]" */
  name: string;
  rule: GroupRule;
  /** 含められるほかのグループ。 */
  groups: Item<GroupConfig>[];
  onChange: (rule: GroupRule) => void;
}

export function RuleFields({ name, rule, groups, onChange }: RuleFieldsProps) {
  switch (rule.kind) {
    case 'sqlPerUser':
    case 'sqlList':
      return (
        <>
          <Field name={`${name}.connectionId`} label="接続" required>
            <ConnectionSelect value={rule.connectionId} onChange={(connectionId) => onChange({ ...rule, connectionId })} />
          </Field>
          <Field
            name={`${name}.sql`}
            label="SQL"
            required
            isWide
            hint={
              rule.kind === 'sqlPerUser'
                ? `1 行でも返れば所属します。${PARAMETERS}`
                : `最初の列に、所属する人のユーザー ID を返します。${PARAMETERS}`
            }
          >
            <SqlEditor value={rule.sql} onChange={(sql) => onChange({ ...rule, sql })} />
          </Field>
        </>
      );
    case 'attribute':
      return <AttributeFields name={`${name}.condition`} rule={rule} onChange={onChange} />;
    case 'users':
      return (
        <Field name={`${name}.userIds`} label="ユーザー ID" required hint="改行かカンマで区切ります。Excel の列をそのまま貼り付けられます。">
          <ListInput values={rule.userIds} onChange={(userIds) => onChange({ ...rule, userIds })} />
        </Field>
      );
    case 'groups':
      return <NestedGroups name={`${name}.groupIds`} rule={rule} groups={groups} onChange={onChange} />;
  }
}

function AttributeFields({
  name,
  rule,
  onChange,
}: {
  name: string;
  rule: GroupRule & { kind: 'attribute' };
  onChange: (rule: GroupRule) => void;
}) {
  const { errors, clear } = useContext(FieldErrorsContext);
  const { data } = useAdminQuery<Versioned<UserSourceConfig>>('user-source');
  const names = new Set([
    'department',
    'displayName',
    'userId',
    ...(data?.value.items.flatMap((x) => Object.values(x.mapping)) ?? []),
  ]);
  return (
    <div data-field={name} onInput={errors[name] ? () => clear(name) : undefined}>
      <FilterBuilder
        value={rule.condition}
        onChange={(condition) => onChange({ ...rule, condition })}
        columns={[...names].map((x) => ({ name: x, label: KNOWN_ATTRIBUTES[x] ?? x }))}
        operators={TEXT_OPERATORS}
      />
      {errors[name] && <p className="field-error">{errors[name]}</p>}
    </div>
  );
}

function NestedGroups({
  name,
  rule,
  groups,
  onChange,
}: {
  name: string;
  rule: GroupRule & { kind: 'groups' };
  groups: Item<GroupConfig>[];
  onChange: (rule: GroupRule) => void;
}) {
  const { errors, clear } = useContext(FieldErrorsContext);
  return (
    <div data-field={name} onInput={errors[name] ? () => clear(name) : undefined}>
      {groups.length === 0 && <p>ほかのグループがまだありません。</p>}
      <div className="checks">
        {groups.map(({ id, value }) => (
          <Check
            key={id}
            label={value.name}
            checked={rule.groupIds.includes(id)}
            onChange={(isOn) =>
              onChange({ ...rule, groupIds: isOn ? [...rule.groupIds, id] : rule.groupIds.filter((x) => x !== id) })
            }
          />
        ))}
      </div>
      {errors[name] && <p className="field-error">{errors[name]}</p>}
    </div>
  );
}
