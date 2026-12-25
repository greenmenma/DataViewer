import { useSaveShortcut } from '../../ui/useSaveShortcut';
import type { EditSession } from './useEditSession';
import type { EditInfo } from './types';

interface Props {
  session: EditSession;
  edit: EditInfo;
  /** 合計の行を出している画面か。 */
  hasTotals: boolean;
}

/** 編集中に一覧の上に出す帯。 */
export function EditBar({ session, edit, hasTotals }: Props) {
  const { size, isSaving, error, selectedId, buffer } = session;
  const isDeleted = selectedId !== undefined && buffer.rowOf(selectedId)?.kind === 'delete';
  useSaveShortcut(() => {
    if (isSaving) return;
    // 入力中のセルを確定してから保存し、一覧の操作を続けられるようにする
    const editor = document.activeElement;
    if (editor instanceof HTMLElement && editor.matches('.grid-editor-open')) {
      const grid = editor.closest<HTMLElement>('[role="grid"]');
      editor.blur();
      grid?.focus({ preventScroll: true });
    }
    void session.save();
  });
  return (
    <div className="edit-bar" role="region" aria-label="編集">
      <strong className="edit-badge">編集中</strong>
      <span className="edit-count" aria-live="polite">
        {size > 0 ? `保存していない行：${size.toLocaleString()}` : '変更はありません'}
      </span>
      {hasTotals && <span className="edit-note">合計に、保存していない変更は含まれません</span>}
      <span className="search-spacer" />
      <button type="button" className="btn btn-primary" disabled={isSaving || size === 0} title="Ctrl+S でも保存できます" aria-keyshortcuts="Control+S Meta+S" onClick={() => void session.save()}>
        {isSaving ? '保存しています…' : '保存'}
      </button>
      <button type="button" className="btn" disabled={isSaving || size === 0} onClick={() => void session.undo()}>
        元に戻す
      </button>
      {edit.canInsert && (
        <button type="button" className="btn" disabled={isSaving} onClick={session.addRow}>
          行を追加
        </button>
      )}
      {edit.canDelete && (
        <button type="button" className="btn" disabled={isSaving || selectedId === undefined} onClick={session.toggleDelete}>
          {isDeleted ? '削除を取り消す' : '行を削除'}
        </button>
      )}
      <button type="button" className="btn" disabled={isSaving} onClick={() => void session.finish()}>
        編集終了
      </button>
      {error && (
        <p className="edit-error" role="alert">
          {error}
        </p>
      )}
    </div>
  );
}
