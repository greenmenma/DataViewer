import { useQueryClient } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { ApiError, apiSend } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';
import { Field, FieldErrorsContext, type FieldErrors } from '../../../ui/Field';
import { MEMBERSHIP_LABELS, type MembershipState } from '../groups/MembersPreview';
import { RIGHTS, type Right } from '../permissions/rights';

interface Decision {
  isAllowed: boolean;
  reason: string;
}

interface Evaluation {
  userId: string;
  displayName: string;
  department: string;
  isComplete: boolean;
  system: Decision;
  administrator: Decision;
  groups: { id: string; name: string; state: MembershipState; reason: string }[];
  /** Active Directory から取れなかった理由。 */
  directoryNote: string | null;
  /** rights は、検索画面でできること。フォルダーと外部の URL では null。 */
  menus: { id: string; name: string; depth: number; view: Decision; rights: Right[] | null }[];
}

export function PermissionCheckPage() {
  const { toast } = useFeedback();
  const queryClient = useQueryClient();
  const [userId, setUserId] = useState('');
  const [errors, setErrors] = useState<FieldErrors>({});
  const [isRunning, setIsRunning] = useState(false);
  const [result, setResult] = useState<Evaluation>();

  const attempt = async (action: () => Promise<void>) => {
    setIsRunning(true);
    setErrors({});
    try {
      await action();
    } catch (error) {
      if (!(error instanceof ApiError)) {
        throw error;
      }
      setErrors({ userId: error.errors[0]?.message ?? error.message });
    } finally {
      setIsRunning(false);
    }
  };

  const evaluate = () =>
    attempt(async () => {
      setResult(undefined);
      setResult(await apiSend<Evaluation>('POST', 'api/admin/permissions/evaluate', { userId }));
    });

  const clear = () =>
    attempt(async () => {
      await apiSend('POST', 'api/admin/permissions/cache/clear');
      await queryClient.invalidateQueries();
      toast('反映しました。全員の権限を、次の操作から判定し直します。');
    });

  return (
    <form
      className="settings-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        void evaluate();
      }}
    >
      <header className="settings-head">
        <h2>権限の確認</h2>
        <div className="settings-actions">
          <button type="button" className="btn" disabled={isRunning} onClick={() => void clear()}>
            すぐに反映
          </button>
        </div>
      </header>
      <p className="settings-lead">
        指定した人に何が見えるかと、その理由を表示します。所属などの判定結果は数分間使い回すため、人事異動などをすぐに反映したいときは「すぐに反映」を押してください。
      </p>
      <FieldErrorsContext value={{ errors, clear: () => setErrors({}) }}>
        <Field name="userId" label="ユーザー ID">
          <input className="input" autoComplete="off" value={userId} onChange={(e) => setUserId(e.target.value)} />
        </Field>
      </FieldErrorsContext>
      <button type="submit" className="btn btn-primary" disabled={isRunning}>
        {isRunning ? '確認中…' : '確認'}
      </button>
      {result && <Result {...result} />}
    </form>
  );
}

function Result({ userId, displayName, department, isComplete, system, administrator, groups, menus, directoryNote }: Evaluation) {
  return (
    <section className="check-result" aria-label="確認の結果">
      <h3 className="settings-subhead">
        {displayName}（{[userId, department].filter(Boolean).join('、')}）
      </h3>
      {!isComplete && (
        <p className="notice notice-warn">氏名や所属の一部を取得できませんでした。グループの条件に使っていると、正しく判定できません。</p>
      )}
      {directoryNote && <p className="notice notice-warn">Active Directory から取得できませんでした：{directoryNote}</p>}
      <Table head={['利用', '結果', '理由']}>
        <Row name="システム" ok="利用できる" ng="利用できない" {...system} />
        <Row name="設定画面" ok="利用できる" ng="利用できない" {...administrator} />
      </Table>
      {groups.length > 0 && (
        <Table head={['グループ', '結果', '理由']}>
          {groups.map(({ id, name, state, reason }) => (
            <tr key={id}>
              <td>{name}</td>
              <td className={state === 'member' ? 'result-ok' : state === 'unknown' ? 'result-ng' : 'muted'}>
                {MEMBERSHIP_LABELS[state]}
              </td>
              <td>{reason}</td>
            </tr>
          ))}
        </Table>
      )}
      {menus.length > 0 && (
        <Table head={['メニュー', '結果', '理由']}>
          {menus.map(({ id, name, depth, view, rights }) => (
            <Row key={id} name={name} depth={depth} ok="見える" ng="見えない" {...view} note={rights?.map((x) => RIGHTS[x]).join('、')} />
          ))}
        </Table>
      )}
    </section>
  );
}

function Table({ head, children }: { head: string[]; children: ReactNode }) {
  return (
    <table className="table check-table">
      <thead>
        <tr>
          {head.map((x) => (
            <th key={x}>{x}</th>
          ))}
        </tr>
      </thead>
      <tbody>{children}</tbody>
    </table>
  );
}

/** @param note できること。 */
function Row({ name, depth = 0, ok, ng, isAllowed, reason, note }: Decision & { name: string; depth?: number; ok: string; ng: string; note?: string }) {
  return (
    <tr>
      <td style={depth ? { paddingLeft: 10 + depth * 16 } : undefined}>{name}</td>
      <td className={isAllowed ? 'result-ok' : 'result-ng'}>{isAllowed ? ok : ng}</td>
      <td>
        {reason}
        {isAllowed && note && <small className="check-rights">できること：{note}</small>}
      </td>
    </tr>
  );
}
