import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useBlocker, type Location } from 'react-router';
import { ApiError } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';
import type { FieldErrors } from '../../../ui/Field';

export interface Versioned<T> {
  value: T;
  /** まだ保存していなければ 0。 */
  version: number;
}

/** 新しく作ったときは、決まった ID も付ける。 */
type Saved<T> = Versioned<T> & { id?: string };

interface FormOptions<T> {
  /** サーバーから読み込んだ、または新しく作る内容。 */
  source: Versioned<T>;
  /** 新しく作る。何も変えなくても保存できる。 */
  isNew?: boolean;
  /** @param isConfirmed 自分が設定画面に入れなくなることや、確かめずに保存することを確認した。 */
  save: (value: T, version: number, isConfirmed: boolean) => Promise<Saved<T>>;
  /** 送る前に分かる誤りを返す。 */
  validate?: (value: T) => FieldErrors;
  onSaved?: (saved: Saved<T>) => void;
}

export interface VersionedForm<T> {
  value: T;
  change: (patch: Partial<T>) => void;
  isDirty: boolean;
  isNew: boolean;
  isSaving: boolean;
  errors: FieldErrors;
  clearError: (name: string) => void;
  submit: () => Promise<void>;
  /** 保存以外の操作の失敗を、保存と同じ形で表示する。 */
  fail: (error: unknown) => void;
}

/** 欄と結び付かない誤りの名前。 */
export const FORM_ERROR = '';

const isSame = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

/** 設定 1 件の編集。変更の有無、保存、競合や入力の誤りの案内をまとめて受け持つ。 */
export function useVersionedForm<T extends object>({
  source,
  isNew = false,
  save,
  validate,
  onSaved,
}: FormOptions<T>): VersionedForm<T> {
  const { toast, dismiss, confirm } = useFeedback();
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState<{ value: T; base: Versioned<T> }>();
  const [saved, setSaved] = useState<Versioned<T>>();
  const [errors, setErrors] = useState<FieldErrors>({});
  const [isSaving, setIsSaving] = useState(false);

  // 保存した直後は、読み直しが終わるまで保存した内容を使う
  const current = saved && saved.version > source.version ? saved : source;
  const editing = draft && !isSame(draft.value, draft.base.value) ? draft : { value: current.value, base: current };
  const isDirty = editing === draft;

  const guard = useUnsavedGuard(isDirty);

  const fail = (error: unknown) => {
    if (error instanceof ApiError && error.errors.length > 0) {
      // 同じ欄に複数あれば、最初の 1 つを出す
      setErrors(Object.fromEntries(error.errors.toReversed().map((x) => [x.field, x.message])));
      return;
    }
    const reference = error instanceof ApiError && error.traceId && `（問い合わせ番号：${error.traceId}）`;
    // ApiError でない失敗（応答が読めないなど）の文は、利用者に意味がないため出さない
    setErrors({ [FORM_ERROR]: `${error instanceof ApiError ? error.message : '保存できませんでした。もう一度お試しください。'}${reference || ''}` });
  };

  const submit = async (isConfirmed = false): Promise<void> => {
    // 前の「保存しました」が、今回の結果と紛れないようにする
    dismiss();
    const found = validate?.(editing.value) ?? {};
    setErrors(found);
    if (Object.keys(found).length > 0) {
      return;
    }

    setIsSaving(true);
    try {
      const result = await save(editing.value, editing.base.version, isConfirmed);
      guard.release();
      setSaved(result);
      setDraft(undefined);
      toast('保存しました');
      // 名前や権限はほかの画面にも表示されるため、すべて読み直す。
      // 追加したものを一覧で見つけられるよう、移動はその後にする
      await queryClient.invalidateQueries();
      onSaved?.(result);
    } catch (error) {
      setIsSaving(false);
      await recover(error, isConfirmed);
    } finally {
      setIsSaving(false);
    }
  };

  const recover = async (error: unknown, isConfirmed: boolean) => {
    if (!(error instanceof ApiError)) {
      fail(error);
      return;
    }
    if (error.status === 401) {
      const canRetry = await confirm({
        title: 'ログインの有効期限が切れました',
        body: (
          <p>
            入力した内容は残っています。
            <a href={document.baseURI} target="_blank" rel="noreferrer">
              別のタブでログインし直す
            </a>
            と、この画面から保存できます。
          </p>
        ),
        action: 'もう一度保存',
        cancel: '閉じる',
      });
      return canRetry ? submit(isConfirmed) : undefined;
    }
    if (error.code === 'self_lockout') {
      const isAccepted = await confirm({
        title: 'あなたは設定画面に入れなくなります',
        body: <p>{error.message}</p>,
        action: '入れなくなっても保存する',
        isDanger: true,
      });
      return isAccepted ? submit(true) : undefined;
    }
    if (error.code === 'user_ids_changed') {
      const isAccepted = await confirm({
        title: 'ユーザー ID が合わなくなる設定があります',
        body: <p>{error.message}</p>,
        action: '規則を変えて保存する',
        isDanger: true,
      });
      return isAccepted ? submit(true) : undefined;
    }
    if (error.code === 'definition_unchecked') {
      const isAccepted = await confirm({
        title: 'SQL を確かめられませんでした',
        body: (
          <>
            <p>{error.message}</p>
            <p>このまま保存すると、SQL に誤りがあっても、利用者が画面を開くまで分かりません。</p>
          </>
        ),
        action: '確かめずに保存',
        cancel: '編集を続ける',
      });
      return isAccepted ? submit(true) : undefined;
    }
    if (error.code === 'settings_conflict') {
      const discards = await confirm({
        title: 'ほかの管理者が先に変更しました',
        body: <p>このままでは保存できません。最新を読み込むと、入力した内容は消えます。</p>,
        action: '最新を読み込む',
        cancel: '入力を残して閉じる',
      });
      if (discards) {
        setDraft(undefined);
        void queryClient.invalidateQueries();
      }
      return;
    }
    fail(error);
  };

  return {
    value: editing.value,
    change: (patch) =>
      setDraft((previous) => {
        const from = previous && !isSame(previous.value, previous.base.value) ? previous : editing;
        return { value: { ...from.value, ...patch }, base: from.base };
      }),
    isDirty,
    isNew,
    isSaving,
    errors,
    clearError: useCallback(
      (name: string) => setErrors(({ [name]: _, ...rest }) => rest),
      [],
    ),
    submit: () => submit(),
    fail,
  };
}

const addressOf = ({ pathname, search }: Location) => pathname + search;

/** 保存していない変更があるとき、画面の移動とタブを閉じる前に確認する。 */
function useUnsavedGuard(isDirty: boolean) {
  const { confirm } = useFeedback();
  const isGuarding = useRef(false);

  useEffect(() => {
    isGuarding.current = isDirty;
    if (!isDirty) {
      return;
    }
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [isDirty]);

  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) =>
      isGuarding.current && addressOf(currentLocation) !== addressOf(nextLocation),
  );
  const latest = useRef(blocker);
  useEffect(() => {
    latest.current = blocker;
  });

  useEffect(() => {
    if (blocker.state !== 'blocked') {
      return;
    }
    void confirm({
      title: '保存していない変更があります',
      body: <p>移動すると、入力した内容は消えます。</p>,
      action: '変更を破棄して移動',
      cancel: '編集を続ける',
      isDanger: true,
    }).then((canLeave) => (canLeave ? latest.current.proceed?.() : latest.current.reset?.()));
  }, [blocker.state, confirm]);

  return {
    /** 保存できた直後の移動では確認しない。 */
    release: () => {
      isGuarding.current = false;
    },
  };
}
