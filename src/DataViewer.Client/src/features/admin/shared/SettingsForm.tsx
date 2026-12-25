import { useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useFeedback } from '../../../ui/Feedback';
import { FieldErrorsContext } from '../../../ui/Field';
import { useSaveShortcut } from '../../../ui/useSaveShortcut';
import type { VersionedForm } from './useVersionedForm';

interface SettingsFormProps<T> {
  form: VersionedForm<T>;
  title: string;
  /** 保存ボタンの左に置くボタン。 */
  actions?: ReactNode;
  children: ReactNode;
}

/** 設定画面の入力欄の枠。見出し、保存ボタン、誤りの表示をそろえる。 */
export function SettingsForm<T>({ form, title, actions, children }: SettingsFormProps<T>) {
  const ref = useRef<HTMLFormElement>(null);
  const [orphans, setOrphans] = useState<string[]>([]);
  const { errors, isSaving, isDirty, isNew, clearError, submitCount } = form;
  const { confirm } = useFeedback();
  const canSave = !isSaving && (isDirty || isNew);
  useSaveShortcut(() => canSave && ref.current!.requestSubmit());

  // 誤りが変わらない限り、欄を描き直さない
  const context = useMemo(() => ({ errors, clear: clearError }), [errors, clearError]);

  // 欄が見つからない誤りは、上にまとめて表示する
  useLayoutEffect(() => {
    const names = new Set([...ref.current!.querySelectorAll<HTMLElement>('[data-field]')].map((x) => x.dataset.field));
    setOrphans(Object.entries(errors).filter(([name]) => !names.has(name)).map(([, message]) => message));
  }, [errors]);

  // 送信した後、最初の誤りへ移動する。入力中に誤りが減ったときは動かさない
  const focused = useRef<Element>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    const invalid = ref.current!.querySelector<HTMLElement>('[aria-invalid="true"]');
    if (submitCount === 0 && isNew) {
      // 新しく作る画面を開いたら、最初の欄から入力できるようにする
      ref.current!.querySelector<HTMLElement>('input:not([type="hidden"]):not(:disabled), select:not(:disabled), textarea:not(:disabled)')?.focus();
    } else if (invalid) {
      invalid.focus();
    } else {
      // 保存中に外れたフォーカスを、元の欄に戻す。戻す先が無効になった保存ボタンなら、見出しに移す
      // （ブラウザーは無効になったボタンからフォーカスを外し、キーボードで操作する人が場所を見失う）
      const active = document.activeElement;
      const isLost = active === document.body || (active instanceof HTMLButtonElement && active.disabled);
      const back = focused.current;
      if (isLost && back instanceof HTMLElement && back.isConnected && !(back instanceof HTMLButtonElement && back.disabled)) {
        back.focus();
      } else if (isLost) {
        heading.current?.focus();
      }
    }
  }, [submitCount]);

  const reset = async () => {
    const isAccepted = await confirm({
      title: '変更を元に戻しますか',
      body: <p>保存していない変更が消えます。</p>,
      action: '元に戻す',
      cancel: 'やめる',
      isDanger: true,
    });
    if (isAccepted) {
      form.reset();
      // 押したボタンは消えるため、見出しに移す
      heading.current?.focus();
    }
  };

  return (
    <form
      ref={ref}
      className="settings-form"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        focused.current = document.activeElement;
        void form.submit();
      }}
    >
      <header className="settings-head">
        <h2 ref={heading} tabIndex={-1}>
          {title}
        </h2>
        {isDirty && <span className="settings-dirty">保存していない変更があります</span>}
        <div className="settings-actions">
          {actions}
          {isDirty && !isNew && (
            <button type="button" className="btn" disabled={isSaving} onClick={() => void reset()}>
              元に戻す
            </button>
          )}
          <button type="submit" className="btn btn-primary" disabled={!canSave} title="Ctrl+S でも保存できます" aria-keyshortcuts="Control+S Meta+S">
            {isSaving ? '保存中…' : '保存'}
          </button>
        </div>
      </header>
      {orphans.length > 0 && (
        <div className="notice notice-error" role="alert">
          {orphans.map((message) => (
            <p key={message}>{message}</p>
          ))}
        </div>
      )}
      {/* 保存中に入力した内容は残せないため、終わるまで操作できなくする */}
      <div inert={isSaving}>
        <FieldErrorsContext value={context}>{children}</FieldErrorsContext>
      </div>
    </form>
  );
}
