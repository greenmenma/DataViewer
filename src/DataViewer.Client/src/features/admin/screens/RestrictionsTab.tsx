import { useState } from 'react';
import { Link } from 'react-router';
import { Field } from '../../../ui/Field';
import { SqlEditor } from '../../../ui/SqlEditor';
import type { GroupConfig } from '../groups/groupTypes';
import { useAdminQuery, type Item } from '../shared/api';
import { ColumnChecks } from './ColumnChecks';
import type { ScreenRestriction } from './screenTypes';
import type { ScreenTabProps } from './SourceTab';

/** グループごとに見せない列と、見られる行の範囲。 */
export function RestrictionsTab({ value, change }: ScreenTabProps) {
  const { columns, restrictions } = value;
  const { data: groups = [] } = useAdminQuery<Item<GroupConfig>[]>('groups');
  const [groupId, setGroupId] = useState('');
  const rest = groups.filter((x) => !restrictions.some((r) => r.groupId === x.id));
  const set = (i: number, patch: Partial<ScreenRestriction>) =>
    change({ restrictions: restrictions.with(i, { ...restrictions[i]!, ...patch }) });

  return (
    <>
      <p className="settings-lead">
        選んだグループの人にだけかかります。複数のグループに入っている人には、すべての制限が重なります。画面を開けるかどうかは「
        <Link to="/admin/permissions">権限の割り当て</Link>」で決めます。
      </p>
      {restrictions.map((x, i) => {
        const name = groups.find((g) => g.id === x.groupId)?.value.name ?? '（削除されたグループ）';
        return (
          <section key={x.groupId} className="panel" role="group" aria-label={`${name}の制限`} data-field={`restrictions[${i}].groupId`}>
            <header>
              <h3>{name}</h3>
              <button
                type="button"
                className="btn btn-quiet"
                onClick={() => change({ restrictions: restrictions.toSpliced(i, 1) })}
              >
                この制限を削除
              </button>
            </header>
            <ColumnChecks
              name={`restrictions[${i}].hiddenColumns`}
              label="見せない列"
              hint="一覧、検索条件、並べ替えのどこにも出ません。"
              columns={columns}
              selected={x.hiddenColumns}
              onChange={(hiddenColumns) => set(i, { hiddenColumns })}
            />
            <ColumnChecks
              name={`restrictions[${i}].readOnlyColumns`}
              label="編集させない列"
              hint="編集を許可した画面で、このグループの人には変えさせない列です。行を追加するときも入力できません。"
              columns={columns}
              selected={x.readOnlyColumns}
              onChange={(readOnlyColumns) => set(i, { readOnlyColumns })}
            />
            <Field
              name={`restrictions[${i}].rowFilterSql`}
              label="見られる行の条件"
              isWide
              hint={
                <>
                  例：<code>DEPT_NAME = :department</code>。一覧にある列名で書きます。空にすると、行は制限しません。
                </>
              }
            >
              <SqlEditor value={x.rowFilterSql ?? ''} onChange={(sql) => set(i, { rowFilterSql: sql || null })} />
            </Field>
          </section>
        );
      })}
      <div className="rule-adder">
        <select
          className="input"
          aria-label="制限を加えるグループ"
          value={groupId}
          disabled={rest.length === 0}
          onChange={(e) => setGroupId(e.target.value)}
        >
          <option value="">{rest.length === 0 ? 'グループはすべて追加済み' : 'グループを選ぶ…'}</option>
          {rest.map((x) => (
            <option key={x.id} value={x.id}>
              {x.value.name}
            </option>
          ))}
        </select>
        <button
          type="button"
          className="btn"
          disabled={!groupId}
          onClick={() => {
            change({ restrictions: [...restrictions, { groupId, hiddenColumns: [], readOnlyColumns: [], rowFilterSql: null }] });
            setGroupId('');
          }}
        >
          制限を追加
        </button>
      </div>
    </>
  );
}
