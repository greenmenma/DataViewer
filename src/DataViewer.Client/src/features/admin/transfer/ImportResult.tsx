import { useEffect, useRef } from 'react';
import { TYPES } from '../history/historyTypes';
import type { ImportNote, ImportPreview } from './transferTypes';

/** 取り込みの確認の結果。変わる件数の表と、手直しが必要なもの・移行できないもの。 */
export function ImportResult({ preview }: { preview: ImportPreview }) {
  const review = preview.notes.filter((x) => x.level === 'review');
  const unsupported = preview.notes.filter((x) => x.level === 'unsupported');
  const extras = [
    preview.icons > 0 && `アイコン ${preview.icons} 件`,
    (preview.userViews ?? 0) > 0 && `利用者が保存した条件と表示設定 ${preview.userViews} 件`,
  ].filter(Boolean);
  // 確認した後、結果の先頭に移る（押したボタンは処理中に無効になり、フォーカスが外れるため）
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => heading.current?.focus(), []);
  return (
    <>
      <h4 ref={heading} tabIndex={-1} className="settings-subhead">
        取り込むと変わる内容
      </h4>
      <table className="table" aria-label="取り込むと変わる設定">
        <thead>
          <tr>
            <th scope="col">項目</th>
            <th scope="col">追加</th>
            <th scope="col">変更</th>
            <th scope="col">削除</th>
            <th scope="col">変わらない</th>
          </tr>
        </thead>
        <tbody>
          {preview.summary.map((x) => (
            <tr key={x.type}>
              <td>{TYPES[x.type] ?? x.type}</td>
              <td className="cell-number">{x.added}</td>
              <td className="cell-number">{x.changed}</td>
              <td className="cell-number">{x.deleted}</td>
              <td className="cell-number">{x.unchanged}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {extras.length > 0 && <p>{extras.join('、')}も取り込みます。</p>}
      {preview.userViews !== null && (
        <p>
          {preview.userViews > 0
            ? '利用者が保存した条件と表示設定は、ファイルの内容に置き換わります。'
            : 'ファイルには利用者が保存した条件と表示設定が 1 件もないため、今ある分はすべて削除されます。'}
        </p>
      )}
      {preview.errors.length > 0 && (
        <div className="notice notice-error" role="alert">
          <p>次の誤りがあるため、反映できません。ファイルを直してから、もう一度確認してください。</p>
          <ul>
            {preview.errors.map((x, i) => (
              <li key={i}>{x.message}</li>
            ))}
          </ul>
        </div>
      )}
      <Notes title="手直しが必要" notes={review} />
      <Notes title="移行できない" notes={unsupported} />
    </>
  );
}

function Notes({ title, notes }: { title: string; notes: ImportNote[] }) {
  if (notes.length === 0) {
    return null;
  }
  return (
    <section aria-label={title} className="notice notice-warn">
      <h4>{title}</h4>
      <ul>
        {notes.map((x, i) => (
          <li key={i}>{x.message}</li>
        ))}
      </ul>
    </section>
  );
}
