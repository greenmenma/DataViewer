import { useState } from 'react';
import { apiSend } from '../../../api/client';
import { Field } from '../../../ui/Field';
import { SqlEditor } from '../../../ui/SqlEditor';
import { editOf, type ScreenEdit, type UpdateMode, type UpdatePlan } from './screenTypes';
import type { ScreenTabProps } from './SourceTab';

interface Judged {
  plan: UpdatePlan;
  sql: string[];
}

const MODES: [UpdateMode, string][] = [
  ['auto', '自動で判定する'],
  ['table', '更新先の表を指定する'],
  ['sql', '更新の SQL を書く'],
];

/** 一覧での編集を許可するか、どの方法で DB を更新するか。 */
export function EditTab({ value, change, onError }: ScreenTabProps & { onError: (error: unknown) => void }) {
  const edit = editOf(value);
  const setEdit = (patch: Partial<ScreenEdit>) => change({ edit: { ...edit, ...patch } });
  const hasKey = value.source.keyColumns.length > 0;
  // 結果は、判定したときの定義と一緒に持つ。定義が変わったら古い結果は出さない（判定の最中に変えたときも）
  const [judged, setJudged] = useState<{ result: Judged; definition: string } | null>(null);
  const [isJudging, setIsJudging] = useState(false);
  const definition = JSON.stringify({ ...value, edit });
  const current = judged?.definition === definition ? judged.result : null;

  const judge = async () => {
    setIsJudging(true);
    try {
      const sent = definition;
      setJudged({ result: await apiSend<Judged>('POST', 'api/admin/screens/update-plan', { ...value, edit }), definition: sent });
    } catch (error) {
      onError(error);
    } finally {
      setIsJudging(false);
    }
  };

  // 判定の後に方法を変えたら、古い結果は見せない
  const setMode = (mode: UpdateMode) => {
    setJudged(null);
    setEdit({ mode });
  };

  return (
    <>
      <p className="settings-lead">
        利用者が一覧のセルを書き換え、「保存」を押したときだけ DB を更新します。保存には、接続の「更新用」のアカウントを使います。
        だれが編集・追加・削除できるかは、この画面の「権限」で決めます。
      </p>
      {!hasKey && <p className="settings-note">「検索の定義」で行を一意にする列を選ぶと、編集を許可できます。</p>}
      <div className="checks" data-field="edit.enabled">
        <label className="check">
          <input
            type="checkbox"
            checked={edit.enabled}
            disabled={!hasKey && !edit.enabled}
            onChange={(e) => setEdit({ enabled: e.target.checked })}
          />
          一覧での編集を許可する
        </label>
        <label className="check">
          <input type="checkbox" checked={edit.allowInsert} onChange={(e) => setEdit({ allowInsert: e.target.checked })} />
          行の追加を許可する
        </label>
        <label className="check">
          <input type="checkbox" checked={edit.allowDelete} onChange={(e) => setEdit({ allowDelete: e.target.checked })} />
          行の削除を許可する
        </label>
      </div>
      <fieldset className="field">
        <legend className="visually-hidden">更新の方法</legend>
        <span className="field-label" aria-hidden="true">
          更新の方法
        </span>
        <div className="checks">
          {MODES.map(([mode, label]) => (
            <label key={mode} className="check">
              <input type="radio" name="edit-mode" checked={edit.mode === mode} onChange={() => setMode(mode)} />
              {label}
            </label>
          ))}
        </div>
      </fieldset>
      {edit.mode === 'table' && (
        <>
          <Field name="edit.table" label="更新先の表" required hint="一覧の列と同じ名前の列を更新します。大文字と小文字は区別しません。">
            <input
              className="input"
              autoComplete="off"
              spellCheck={false}
              maxLength={128}
              value={edit.table?.name ?? ''}
              onChange={(e) => setEdit({ table: { schema: edit.table?.schema ?? null, name: e.target.value } })}
            />
          </Field>
          <Field name="edit.table.schema" label="更新先の所有者（スキーマ）" hint="空にすると、接続するユーザーの既定の場所を探します。">
            <input
              className="input"
              autoComplete="off"
              spellCheck={false}
              maxLength={128}
              value={edit.table?.schema ?? ''}
              onChange={(e) => setEdit({ table: { name: edit.table?.name ?? '', schema: e.target.value || null } })}
            />
          </Field>
        </>
      )}
      {edit.mode === 'sql' && <SqlFields edit={edit} setEdit={setEdit} />}
      <Field
        name="edit.versionColumn"
        label="競合の確認に使う列"
        hint="DB が更新のたびに自動で変える列（SQL Server の rowversion、トリガーで更新する更新日時など）を選びます。選ばなければ、変えた列の読み込んだときの値で、ほかの人が先に変えていないかを確かめます。"
      >
        <select className="input" value={edit.versionColumn ?? ''} onChange={(e) => setEdit({ versionColumn: e.target.value || null })}>
          <option value="">使わない</option>
          {value.columns.map((x) => (
            <option key={x.name} value={x.name}>
              {x.label}（{x.name}）
            </option>
          ))}
        </select>
      </Field>
      <div className="checks">
        <label className="check">
          <input type="checkbox" checked={edit.logValues} onChange={(e) => setEdit({ logValues: e.target.checked })} />
          変更の記録に、元の値と新しい値を残す
        </label>
      </div>
      <p className="field-hint">
        残さない場合も、だれが、いつ、どの行のどの列を変えたかは「履歴と記録」に残ります。個人情報を含む画面では残さないでください。
      </p>
      {value.restrictions.some((x) => x.rowFilterSql?.trim()) && (
        <p className="settings-note">
          行の制限があるグループの人は、見られる範囲の外へ出る変更や追加はできません。「更新の SQL を書く」方法では、そのグループの人は編集できません。
        </p>
      )}
      <div className="field" data-field="edit.mode">
        <button type="button" className="btn" disabled={isJudging || !value.connectionId} onClick={() => void judge()}>
          {isJudging ? '判定しています…' : '判定する'}
        </button>
        {current ? (
          <JudgedResult judged={current} mode={edit.mode} />
        ) : (
          <p className="field-hint">「判定する」を押すと、この定義で更新できるかを調べます。</p>
        )}
      </div>
    </>
  );
}

function SqlFields({ edit, setEdit }: { edit: ScreenEdit; setEdit: (patch: Partial<ScreenEdit>) => void }) {
  const hint = (
    <>
      <code>:列名</code> に新しい値（変えていない列は読み込んだときの値）、<code>:old_列名</code> に読み込んだときの値が入ります。
      <code>:userId</code> なども使えます。1 行だけを変える SQL にしてください。
    </>
  );
  return (
    <>
      <Field name="edit.updateSql" label="変更の SQL" isWide required hint={hint}>
        <SqlEditor value={edit.updateSql ?? ''} onChange={(updateSql) => setEdit({ updateSql: updateSql || null })} />
      </Field>
      {edit.allowInsert && (
        <Field name="edit.insertSql" label="追加の SQL" isWide required>
          <SqlEditor value={edit.insertSql ?? ''} onChange={(insertSql) => setEdit({ insertSql: insertSql || null })} />
        </Field>
      )}
      {edit.allowDelete && (
        <Field name="edit.deleteSql" label="削除の SQL" isWide required>
          <SqlEditor value={edit.deleteSql ?? ''} onChange={(deleteSql) => setEdit({ deleteSql: deleteSql || null })} />
        </Field>
      )}
    </>
  );
}

function JudgedResult({ judged: { plan, sql }, mode }: { judged: Judged; mode: UpdateMode }) {
  return (
    <section className="judged" aria-label="判定の結果">
      {plan.canEdit ? (
        <>
          <p>{plan.table ? `更新できます。更新先：${plan.table.schema ? `${plan.table.schema}.` : ''}${plan.table.name}` : '更新できます。'}</p>
          {plan.readOnlyColumns.length > 0 && <p>自動で編集できない列：{plan.readOnlyColumns.join('、')}</p>}
          {sql.length > 0 && (
            <>
              <p className="field-hint">保存のときに実行する SQL（値はパラメーターで渡します）</p>
              <pre className="sql-preview">{sql.join('\n\n')}</pre>
            </>
          )}
        </>
      ) : (
        <>
          <ul className="field-error">
            {plan.reasons.map((x) => (
              <li key={x}>{x}</li>
            ))}
          </ul>
          {mode === 'auto' && <p>「更新先の表を指定する」か「更新の SQL を書く」に切り替えると、更新できるようになります。</p>}
        </>
      )}
    </section>
  );
}
