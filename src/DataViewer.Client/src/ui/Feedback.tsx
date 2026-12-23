import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Dialog } from './Dialog';

interface ConfirmOptions {
  title: string;
  body: ReactNode;
  /** 進めるボタンの文字。省略すると、知らせるだけのダイアログになる。 */
  action?: string;
  cancel?: string;
  /** 取り返しにくい操作。 */
  isDanger?: boolean;
}

interface Feedback {
  toast: (message: string) => void;
  /** 出ている通知を消す。次の操作を始めたときに、前の結果と紛れないようにする。 */
  dismiss: () => void;
  /** 進めるなら true。 */
  confirm: (options: ConfirmOptions) => Promise<boolean>;
}

const FeedbackContext = createContext<Feedback | null>(null);

export function useFeedback(): Feedback {
  const feedback = useContext(FeedbackContext);
  if (!feedback) {
    throw new Error('useFeedback は FeedbackProvider の中で使ってください');
  }
  return feedback;
}

const TOAST_MS = 4000;

/** 短い通知と、確認のダイアログ。 */
export function FeedbackProvider({ children }: { children: ReactNode }) {
  const [message, setMessage] = useState<{ text: string }>();
  const [asking, setAsking] = useState<ConfirmOptions & { answer: (value: boolean) => void }>();

  useEffect(() => {
    if (!message) {
      return;
    }
    const timer = setTimeout(() => setMessage(undefined), TOAST_MS);
    return () => clearTimeout(timer);
  }, [message]);

  const toast = useCallback((text: string) => setMessage({ text }), []);
  const dismiss = useCallback(() => setMessage(undefined), []);
  const confirm = useCallback(
    (options: ConfirmOptions) =>
      new Promise<boolean>((resolve) => {
        setAsking({
          ...options,
          answer: (value) => {
            setAsking(undefined);
            resolve(value);
          },
        });
      }),
    [],
  );
  const feedback = useMemo(() => ({ toast, dismiss, confirm }), [toast, dismiss, confirm]);

  return (
    <FeedbackContext value={feedback}>
      {children}
      {/* 読み上げられるよう、入れ物は常に置いておく */}
      <div className="toast" role="status">
        {message && <p>{message.text}</p>}
      </div>
      {asking && (
        <Dialog
          title={asking.title}
          onClose={() => asking.answer(false)}
          actions={
            <>
              <button type="button" className="btn" autoFocus onClick={() => asking.answer(false)}>
                {asking.cancel ?? (asking.action ? 'キャンセル' : '閉じる')}
              </button>
              {asking.action && (
                <button
                  type="button"
                  className={asking.isDanger ? 'btn btn-danger' : 'btn btn-primary'}
                  onClick={() => asking.answer(true)}
                >
                  {asking.action}
                </button>
              )}
            </>
          }
        >
          {asking.body}
        </Dialog>
      )}
    </FeedbackContext>
  );
}
