import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError, apiSend } from '../../../api/client';
import { Dialog } from '../../../ui/Dialog';
import { Check } from '../../../ui/Field';
import { useFeedback } from '../../../ui/Feedback';
import { Loading } from '../../../ui/Loading';
import { useAdminQuery, type Item } from '../shared/api';
import { diffRows } from './describe';
import { actionOf, formatTime, TYPES, type HistoryEntry } from './historyTypes';

interface Detail {
  entry: HistoryEntry;
  before: unknown;
  after: unknown;
  /** 今の版番号。削除済みなら 0。 */
  currentVersion: number;
}

/** 変更前後を並べ、確かめたうえで元に戻す。 */
export function HistoryDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const { toast, confirm } = useFeedback();
  const queryClient = useQueryClient();
  const [isSaving, setIsSaving] = useState(false);
  const [showsAll, setShowsAll] = useState(false);
  const { data, error } = useAdminQuery<Detail>(`history/${id}`);
  const nameOf = useNames();

  if (!data) {
    return (
      <Dialog title="変更前後" onClose={onClose} actions={<CloseButton onClose={onClose} />}>
        {error ? <p className="field-error">{error.message}</p> : <Loading />}
      </Dialog>
    );
  }

  const { entry, before, after, currentVersion } = data;
  const isDelete = entry.action === 'delete';
  const rows = diffRows(before, after, nameOf).filter((x) => showsAll || x.before !== x.after);
  const isCurrent = !isDelete && entry.version === currentVersion;

  const restore = async (isConfirmed = false): Promise<void> => {
    setIsSaving(true);
    try {
      await apiSend('POST', `api/admin/history/${id}/restore${isConfirmed ? '?confirmed=true' : ''}`, { version: currentVersion });
      toast('元に戻しました');
      onClose();
      await queryClient.invalidateQueries();
    } catch (e) {
      setIsSaving(false);
      if (!(e instanceof ApiError)) {
        throw e;
      }
      if (e.code === 'self_lockout') {
        const isAccepted = await confirm({
          title: 'あなたは設定画面に入れなくなります',
          body: <p>{e.message}</p>,
          action: '入れなくなっても戻す',
          isDanger: true,
        });
        return isAccepted ? restore(true) : undefined;
      }
      const messages = e.errors.length > 0 ? e.errors.map((x) => x.message) : [e.message];
      await confirm({ title: '元に戻せません', body: messages.map((x) => <p key={x}>{x}</p>) });
      if (e.code === 'settings_conflict') {
        await queryClient.invalidateQueries();
      }
    }
  };

  return (
    <Dialog
      isWide
      title={`${titleOf(entry.type, entry.name)}の第 ${entry.version} 版`}
      onClose={onClose}
      actions={
        <>
          {isCurrent && <span className="muted">今の内容です</span>}
          <CloseButton onClose={onClose} />
          {!isCurrent && (
            <button type="button" className="btn btn-primary" disabled={isSaving} onClick={() => void restore()}>
              {isDelete ? '削除する前の内容に戻す' : 'この変更後の内容に戻す'}
            </button>
          )}
        </>
      }
    >
      <p>
        {formatTime(entry.changedAt)}　{entry.changedBy} が{actionOf(entry)}
      </p>
      {before !== null && after !== null && (
        <Check label="変わらない項目も表示する" checked={showsAll} onChange={setShowsAll} />
      )}
      <div className="table-scroll">
        <table className="table diff-table">
          <thead>
            <tr>
              <th>項目</th>
              <th>変更前</th>
              <th>変更後</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((x) => (
              <tr key={x.path} className={x.before === x.after ? undefined : 'is-changed'}>
                <td>{x.path}</td>
                <td>{x.before}</td>
                <td>{x.after}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}

function CloseButton({ onClose }: { onClose: () => void }) {
  return (
    <button type="button" className="btn" autoFocus onClick={onClose}>
      閉じる
    </button>
  );
}

/** 設定の中の ID を名前に直す。 */
function useNames() {
  const lists = [
    useAdminQuery<Item<{ name: string }>[]>('connections').data,
    useAdminQuery<Item<{ name: string }>[]>('groups').data,
    useAdminQuery<Item<{ name: string }>[]>('menus').data,
    useAdminQuery<Item<{ name: string }>[]>('screens').data,
  ];
  const names = new Map(lists.flatMap((x) => x ?? []).map((x) => [x.id, x.value.name]));
  return (id: string) => names.get(id);
}

/** サーバーが種類を含めた名前を返す設定（「検索画面「受注」の権限」「認証」など）。 */
const LABELED_TYPES = new Set(['permissions', 'appSetting', 'userSource', 'accessRules']);

/** 「グループ「営業部」」の形。名前に種類を含む設定は、名前だけにする。 */
function titleOf(type: string, name: string) {
  const kind = TYPES[type] ?? type;
  return LABELED_TYPES.has(type) || name === kind ? name : `${kind}「${name}」`;
}
