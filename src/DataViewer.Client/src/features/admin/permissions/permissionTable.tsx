import type { ReactNode } from 'react';
import type { GroupConfig } from '../groups/groupTypes';
import type { Item } from '../shared/api';
import { EFFECT_LABELS, isSameSubject, nameOfSubject, subjectKey, SubjectName, type Effect, type Subject } from '../shared/subjects';
import type { Right } from './rights';

export interface Entry {
  subject: Subject;
  right: Right;
  effect: Effect;
}

export const findEntry = (list: Entry[], subject: Subject, right: Right) =>
  list.find((x) => x.right === right && isSameSubject(x.subject, subject));

/** 許可、拒否、未設定の順に切り替えた一覧を返す。 */
export function cycleEntry(entries: Entry[], subject: Subject, right: Right): Entry[] {
  const current = findEntry(entries, subject, right);
  const rest = entries.filter((x) => x !== current);
  const effect = nextEffect(current?.effect);
  return effect ? [...rest, { subject, right, effect }] : rest;
}

export const nextEffect = (effect: Effect | undefined): Effect | undefined =>
  !effect ? 'allow' : effect === 'allow' ? 'deny' : undefined;

/** 重なりを除いた相手。最初に出てきた順。 */
export const uniqueSubjects = (subjects: Subject[]): Subject[] => [...new Map(subjects.map((x) => [subjectKey(x), x])).values()];

interface EffectCellProps {
  /** 例：「営業部の閲覧」 */
  label: string;
  effect: Effect | undefined;
  /** 未設定のときに引き継ぐ結果。 */
  inherited?: { from: string; effect: Effect };
  onCycle: () => void;
}

/** 押すたびに切り替わる欄。 */
export function EffectCell({ label, effect, inherited, onCycle }: EffectCellProps) {
  const parent = effect ? undefined : inherited;
  const note = parent && `${parent.from}の${EFFECT_LABELS[parent.effect]}を引き継ぐ`;
  return (
    <td>
      <button
        type="button"
        className={`effect effect-${effect ?? 'unset'}`}
        aria-label={`${label}：${effect ? EFFECT_LABELS[effect] : '未設定'}${note ? `（${note}）` : ''}`}
        title={note}
        onClick={onCycle}
      >
        {effect ? EFFECT_LABELS[effect] : parent ? `（${EFFECT_LABELS[parent.effect]}）` : '未設定'}
      </button>
    </td>
  );
}

interface PermissionTableProps {
  heads: string[];
  subjects: Subject[];
  groups: Item<GroupConfig>[];
  cells: (subject: Subject, name: string) => ReactNode;
}

/** 相手ごとの行に、権限の欄を並べた表。 */
export function PermissionTable({ heads, subjects, groups, cells }: PermissionTableProps) {
  if (subjects.length === 0) {
    return null;
  }
  return (
    <div className="table-scroll">
      <table className="table permission-table">
        <thead>
          <tr>
            <th>相手</th>
            {heads.map((x, i) => (
              <th key={i}>{x || <span className="visually-hidden">操作</span>}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {subjects.map((subject) => (
            <tr key={subjectKey(subject)}>
              <td>
                <SubjectName subject={subject} groups={groups} />
              </td>
              {cells(subject, nameOfSubject(subject, groups))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
