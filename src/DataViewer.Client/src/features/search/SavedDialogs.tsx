import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useState, type ReactNode } from 'react';
import { ApiError, apiGet, apiSend } from '../../api/client';
import { Dialog } from '../../ui/Dialog';
import { useFeedback } from '../../ui/Feedback';
import { Loaded } from '../../ui/Loaded';

interface Named {
  id: string;
  name: string;
}

interface SaveDialogProps {
  title: string;
  /** 一覧と保存の API。 */
  path: string;
  /** 名前と一緒に送る中身。 */
  body: object;
  /** 一覧の応答から、名前付きのものを取り出す。 */
  itemsOf: (response: unknown) => Named[];
  onClose: () => void;
  /** 名前を付けて行う、ほかの操作。 */
  extra?: (name: string) => ReactNode;
}

/** 名前を付けて保存する。同じ名前があれば、上書きするかを確かめる。 */
export function SaveDialog({ title, path, body, itemsOf, onClose, extra }: SaveDialogProps) {
  const { toast, confirm } = useFeedback();
  const queryClient = useQueryClient();
  const formId = useId();
  const [name, setName] = useState('');
  const [error, setError] = useState<string>();
  const [isSaving, setIsSaving] = useState(false);

  const save = async () => {
    const trimmed = name.trim();
    try {
      await apiSend('POST', path, { name: trimmed, ...body });
    } catch (reason) {
      if (!(reason instanceof ApiError) || reason.code !== 'name_exists') throw reason;
      const same = itemsOf(await apiGet(path)).find((x) => x.name === trimmed);
      const isAccepted = await confirm({
        title: `「${trimmed}」を上書きしますか？`,
        body: '前に保存した内容は残りません。',
        action: '上書きする',
      });
      if (!same || !isAccepted) return;
      await apiSend('PUT', `${path}/${same.id}`, { name: trimmed, ...body });
    }
    await queryClient.invalidateQueries({ queryKey: [path] });
    toast(`「${trimmed}」を保存しました`);
    onClose();
  };

  return (
    <Dialog
      title={title}
      onClose={onClose}
      actions={
        <>
          <button type="button" className="btn" onClick={onClose}>
            キャンセル
          </button>
          <button type="submit" form={formId} className="btn btn-primary" disabled={isSaving || !name.trim()}>
            保存
          </button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={(e) => {
          e.preventDefault();
          setIsSaving(true);
          setError(undefined);
          save()
            .catch((reason: unknown) => setError(messageOf(reason)))
            .finally(() => setIsSaving(false));
        }}
      >
        <label className="stacked">
          名前
          <input className="input" maxLength={100} autoFocus value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        {error && (
          <p className="field-error" role="alert">
            {error}
          </p>
        )}
        <p className="field-hint">自分だけが使えます。</p>
      </form>
      {extra?.(name.trim())}
    </Dialog>
  );
}

interface LoadDialogProps<T extends Named> {
  title: string;
  path: string;
  itemsOf: (response: unknown) => T[];
  onSelect: (item: T) => void;
  onClose: () => void;
  extra?: ReactNode;
}

/** 名前を付けて保存したものを、呼び出すか削除する。 */
export function LoadDialog<T extends Named>({ title, path, itemsOf, onSelect, onClose, extra }: LoadDialogProps<T>) {
  const { toast, confirm } = useFeedback();
  const query = useQuery({ queryKey: [path], queryFn: ({ signal }) => apiGet<unknown>(path, signal) });

  const remove = async ({ id, name }: T) => {
    if (!(await confirm({ title: `「${name}」を削除しますか？`, body: '削除すると元に戻せません。', action: '削除', isDanger: true }))) {
      return;
    }
    try {
      await apiSend('DELETE', `${path}/${id}`);
      toast(`「${name}」を削除しました`);
    } catch (reason) {
      toast(messageOf(reason));
    }
    await query.refetch();
  };

  return (
    <Dialog
      title={title}
      onClose={onClose}
      actions={
        <button type="button" className="btn" onClick={onClose}>
          閉じる
        </button>
      }
    >
      <Loaded query={query}>
        {(response) => {
          const items = itemsOf(response);
          return items.length === 0 ? (
            <p className="muted">保存したものはまだありません。</p>
          ) : (
            <ul className="saved-list">
              {items.map((item) => (
                <li key={item.id}>
                  <button type="button" className="saved-name" onClick={() => onSelect(item)}>
                    {item.name}
                  </button>
                  <button type="button" className="btn btn-quiet" aria-label={`「${item.name}」を削除`} onClick={() => void remove(item)}>
                    削除
                  </button>
                </li>
              ))}
            </ul>
          );
        }}
      </Loaded>
      {extra}
    </Dialog>
  );
}

function messageOf(reason: unknown): string {
  if (reason instanceof ApiError && reason.errors.length > 0) return reason.errors[0]!.message;
  return reason instanceof Error ? reason.message : '処理できませんでした。';
}
