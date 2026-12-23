import { useState } from 'react';
import type { GroupConfig } from '../groups/groupTypes';
import type { Item } from './api';

export interface Subject {
  type: 'user' | 'group';
  id: string;
}

export type Effect = 'allow' | 'deny';

export const EFFECT_LABELS: Record<Effect, string> = { allow: '許可', deny: '拒否' };

export const subjectKey = ({ type, id }: Subject) => `${type}:${id.toUpperCase()}`;

export const isSameSubject = (a: Subject, b: Subject) => subjectKey(a) === subjectKey(b);

export const nameOfSubject = ({ type, id }: Subject, groups: Item<GroupConfig>[]) =>
  type === 'user' ? id : (groups.find((x) => x.id === id)?.value.name ?? '（削除されたグループ）');

export function SubjectName({ subject, groups }: { subject: Subject; groups: Item<GroupConfig>[] }) {
  return (
    <>
      {nameOfSubject(subject, groups)}
      <small className="subject-type">{subject.type === 'user' ? 'ユーザー' : 'グループ'}</small>
    </>
  );
}

interface SubjectAdderProps {
  groups: Item<GroupConfig>[];
  existing: Subject[];
  onAdd: (subject: Subject) => void;
}

/** 権限を設定する相手を、一覧に加える。 */
export function SubjectAdder({ groups, existing, onAdd }: SubjectAdderProps) {
  const [groupId, setGroupId] = useState('');
  const [userId, setUserId] = useState('');
  const [error, setError] = useState('');
  const rest = groups.filter((x) => !existing.some((s) => s.type === 'group' && s.id === x.id));

  const addUser = () => {
    const subject: Subject = { type: 'user', id: userId.trim() };
    if (!subject.id) {
      setError('ユーザー ID を入力してください。');
    } else if (existing.some((x) => isSameSubject(x, subject))) {
      setError(`「${subject.id}」は、すでに一覧にあります。`);
    } else {
      setError('');
      setUserId('');
      onAdd(subject);
    }
  };

  return (
    <div className="subject-adder">
      <select
        className="input"
        aria-label="追加するグループ"
        value={groupId}
        disabled={rest.length === 0}
        onChange={(e) => setGroupId(e.target.value)}
      >
        <option value="">{rest.length === 0 ? 'グループはすべて追加済み' : 'グループを選ぶ…'}</option>
        {rest.map(({ id, value }) => (
          <option key={id} value={id}>
            {value.name}
          </option>
        ))}
      </select>
      {/* 選んだだけで追加すると、矢印キーで選ぶ途中のグループが加わる */}
      <button
        type="button"
        className="btn"
        disabled={!groupId}
        onClick={() => {
          setGroupId('');
          onAdd({ type: 'group', id: groupId });
        }}
      >
        グループを追加
      </button>
      <input
        className="input"
        aria-label="追加するユーザー ID"
        placeholder="ユーザー ID"
        autoComplete="off"
        maxLength={256}
        aria-invalid={error ? true : undefined}
        value={userId}
        onChange={(e) => {
          setError('');
          setUserId(e.target.value);
        }}
        onKeyDown={(e) => {
          // 設定の保存ではなく、ユーザーの追加として扱う。変換の確定では何もしない
          if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
            e.preventDefault();
            addUser();
          }
        }}
      />
      <button type="button" className="btn" onClick={addUser}>
        ユーザーを追加
      </button>
      <span role="status">{error && <span className="field-error">{error}</span>}</span>
    </div>
  );
}
