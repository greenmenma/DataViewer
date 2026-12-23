import { useState } from 'react';
import { apiSend } from '../../../api/client';
import { Field } from '../../../ui/Field';
import type { GroupConfig } from './groupTypes';

export type MembershipState = 'member' | 'notMember' | 'unknown';

export const MEMBERSHIP_LABELS: Record<MembershipState, string> = {
  member: '所属する',
  notMember: '所属しない',
  unknown: '判定できない',
};

interface PreviewResult {
  members: string[];
  hasMore: boolean;
  notes: string[];
  user: { userId: string; state: MembershipState; reason: string } | null;
}

interface MembersPreviewProps {
  id: string | null;
  value: GroupConfig;
  onError: (error: unknown) => void;
}

/** 保存する前の内容で、誰が所属するか確かめる。 */
export function MembersPreview({ id, value, onError }: MembersPreviewProps) {
  const [userId, setUserId] = useState('');
  const [isRunning, setIsRunning] = useState(false);
  // 結果は、確かめたときの条件と ID と一緒に持つ。変わったら古い結果は出さない
  const [checked, setChecked] = useState<{ result: PreviewResult; input: string }>();
  const input = JSON.stringify({ id, value, userId });
  const result = checked?.input === input ? checked.result : undefined;

  const run = async () => {
    if (isRunning) return;
    setIsRunning(true);
    setChecked(undefined);
    try {
      const sent = input;
      setChecked({ result: await apiSend<PreviewResult>('POST', 'api/admin/groups/members/preview', { id, value, userId }), input: sent });
    } catch (error) {
      onError(error);
    } finally {
      setIsRunning(false);
    }
  };

  return (
    <section className="tryout" aria-label="所属者の確認">
      <h3>所属者の確認</h3>
      <Field label="調べるユーザー ID" hint="入力すると、その人が所属するかと、その理由も表示します。">
        <input
          className="input"
          autoComplete="off"
          value={userId}
          onChange={(e) => setUserId(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
              e.preventDefault();
              void run();
            }
          }}
        />
      </Field>
      <button type="button" className="btn" disabled={isRunning} onClick={() => void run()}>
        {isRunning ? '確認中…' : '所属者を確認'}
      </button>
      <div role="status">
        {result?.user && (
          <p>
            {result.user.userId}：
            <span className={result.user.state === 'member' ? 'result-ok' : 'result-ng'}>
              {MEMBERSHIP_LABELS[result.user.state]}
            </span>
            {result.user.reason && `（${result.user.reason}）`}
          </p>
        )}
        {result?.notes.map((note) => (
          <p key={note} className="field-hint">
            {note}
          </p>
        ))}
        {result && result.members.length > 0 && (
          <>
            <p>
              一覧にできる所属者：{result.members.length} 人{result.hasMore && '以上（先頭だけを表示）'}
            </p>
            <ul className="member-list">
              {result.members.map((x) => (
                <li key={x}>{x}</li>
              ))}
            </ul>
          </>
        )}
        {result && result.members.length === 0 && result.notes.length === 0 && <p>所属者がいません。</p>}
      </div>
    </section>
  );
}
