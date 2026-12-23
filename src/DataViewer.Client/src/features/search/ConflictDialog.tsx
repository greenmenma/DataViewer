import { useState } from 'react';
import type { RowId } from '../../grid/edit/EditBuffer';
import { Dialog } from '../../ui/Dialog';
import type { SearchScreen } from './types';
import type { ChangeRowResult, EditSession } from './useEditSession';

interface Props {
  screen: SearchScreen;
  session: EditSession;
  rows: ChangeRowResult[];
}

/** ほかの人が先に変えていた行ごとに、どちらの値を使うかを選んでもらう。 */
export function ConflictDialog({ screen, session, rows }: Props) {
  const [choices, setChoices] = useState<Record<RowId, 'theirs' | 'mine'>>({});
  const labelOf = (name: string) => screen.columns.find((x) => x.name === name)?.label ?? name;
  const first = screen.columns[0];
  const isReady = rows.every((x) => choices[x.clientId]);
  const show = (value: string | null) => (value === null ? '（空）' : value);

  return (
    <Dialog
      title="ほかの人が先に変更していました"
      isWide
      onClose={session.closeConflicts}
      actions={
        <>
          <button type="button" className="btn" onClick={session.closeConflicts}>
            あとで決める
          </button>
          <button
            type="button"
            className="btn btn-primary"
            disabled={!isReady || session.isSaving}
            onClick={() => void session.resolveConflicts(choices)}
          >
            この内容で保存
          </button>
        </>
      }
    >
      <p>保存はすべて取り消しました。行ごとに、どちらの値を使うかを選んでください。</p>
      {rows.map((row) => {
        // 行を見分けるため、最初の列の値を出す
        const snapshot = session.buffer.rowOf(row.clientId)?.row;
        const isDelete = session.buffer.rowOf(row.clientId)?.kind === 'delete';
        const name = first && snapshot ? `${first.label} ${snapshot[first.name] ?? ''}` : row.clientId;
        return (
          <fieldset key={row.clientId} className="conflict-row" aria-label={name}>
            <legend>{name}</legend>
            <table className="table">
              <thead>
                <tr>
                  <th>列</th>
                  <th>読み込んだときの値</th>
                  <th>相手の値</th>
                  <th>自分の値</th>
                </tr>
              </thead>
              <tbody>
                {row.conflicts.map((x) => (
                  <tr key={x.name}>
                    <th scope="row">{labelOf(x.name)}</th>
                    <td>{show(x.original)}</td>
                    <td>{show(x.current)}</td>
                    <td>{isDelete ? '（削除する）' : show(x.yours)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            <div className="checks">
              {(
                (isDelete
                  ? [
                      ['theirs', '削除をやめる'],
                      ['mine', 'そのまま削除する'],
                    ]
                  : [
                      ['theirs', '相手の値を使う'],
                      ['mine', '自分の値で上書きする'],
                    ]) as [ 'theirs' | 'mine', string ][]
              ).map(([choice, label]) => (
                <label key={choice} className="check">
                  <input
                    type="radio"
                    name={`conflict-${row.clientId}`}
                    checked={choices[row.clientId] === choice}
                    onChange={() => setChoices({ ...choices, [row.clientId]: choice })}
                  />
                  {label}
                </label>
              ))}
            </div>
          </fieldset>
        );
      })}
    </Dialog>
  );
}
