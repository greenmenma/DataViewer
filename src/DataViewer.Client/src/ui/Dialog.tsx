import { useId, useLayoutEffect, useRef, type ReactNode } from 'react';

interface DialogProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  actions: ReactNode;
  isWide?: boolean;
}

/** 表示している間だけ描画する。閉じるときは、ブラウザーが元のボタンへフォーカスを戻す。 */
export function Dialog({ title, onClose, children, actions, isWide = false }: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useLayoutEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    return () => dialog.close();
  }, []);

  return (
    <dialog
      ref={ref}
      className={isWide ? 'dialog-wide' : undefined}
      aria-labelledby={titleId}
      onCancel={(e) => {
        // 開閉は描画する側が決める
        e.preventDefault();
        onClose();
      }}
    >
      <h1 id={titleId}>{title}</h1>
      <div className="dialog-body">{children}</div>
      <div className="dialog-actions">{actions}</div>
    </dialog>
  );
}
