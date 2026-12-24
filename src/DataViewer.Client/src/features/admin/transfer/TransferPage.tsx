import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { ApiError, apiDownload, apiSend } from '../../../api/client';
import { Check } from '../../../ui/Field';
import { useFeedback } from '../../../ui/Feedback';
import { Loaded } from '../../../ui/Loaded';
import { useAdminQuery } from '../shared/api';
import { ImportResult } from './ImportResult';
import { IMPORT_FORMATS, type Backups, type ImportPreview } from './transferTypes';

/** 設定の書き出しと取り込み、自動バックアップの状況。 */
export function TransferPage() {
  return (
    <div className="settings-form">
      <header className="settings-head">
        <h2>移行・バックアップ</h2>
      </header>
      <ExportSection />
      <ImportSection />
      <BackupSection />
    </div>
  );
}

/** 値が出たら、その要素にフォーカスを移す。押したボタンが処理中に無効になっても、場所を見失わない。 */
function useFocusWhenShown<T extends HTMLElement>(value: unknown) {
  const ref = useRef<T>(null);
  useEffect(() => {
    if (value) {
      ref.current?.focus();
    }
  }, [value]);
  return ref;
}

/** 取り込むファイルの上限。サーバーの TransferApi.MaxFileBytes と同じ。 */
const MAX_FILE_BYTES = 20 * 1024 * 1024;

const messageOf = (error: unknown) =>
  error instanceof ApiError || (error instanceof Error && error.message.startsWith('ファイルが大きすぎます'))
    ? error.message
    : '処理できませんでした。もう一度お試しください。';

function ExportSection() {
  const [includeUserViews, setIncludeUserViews] = useState(true);
  const [isBusy, setIsBusy] = useState(false);
  const [result, setResult] = useState<{ text: string; isError: boolean }>();
  const resultRef = useFocusWhenShown<HTMLParagraphElement>(result);
  return (
    <section aria-labelledby="transfer-export">
      <h3 id="transfer-export" className="settings-subhead">
        設定の書き出し
      </h3>
      <p className="settings-lead">全設定を 1 つのファイルに書き出します。パスワードと認証の設定は含みません。</p>
      <Check
        label="利用者が保存した条件と表示設定も含める"
        checked={includeUserViews}
        onChange={setIncludeUserViews}
      />
      <p>
        <button
          type="button"
          className="btn"
          disabled={isBusy}
          onClick={async () => {
            setIsBusy(true);
            setResult(undefined);
            try {
              const { blob, fileName } = await apiDownload('api/admin/transfer/export', { includeUserViews });
              const url = URL.createObjectURL(blob);
              const link = document.createElement('a');
              link.href = url;
              link.download = fileName;
              link.click();
              // すぐに消すと、ダウンロードが始まる前に URL が無効になるブラウザーがある
              setTimeout(() => URL.revokeObjectURL(url), 10_000);
              setResult({ text: `書き出しました：${fileName}`, isError: false });
            } catch (error) {
              setResult({ text: messageOf(error), isError: true });
            } finally {
              setIsBusy(false);
            }
          }}
        >
          {isBusy ? '書き出し中…' : '書き出す'}
        </button>
      </p>
      {result && (
        <p
          ref={resultRef}
          tabIndex={-1}
          className={result.isError ? 'notice notice-error' : undefined}
          role={result.isError ? 'alert' : 'status'}
        >
          {result.text}
        </p>
      )}
    </section>
  );
}

function ImportSection() {
  const fileId = useId();
  const formatId = useId();
  const feedback = useFeedback();
  const queryClient = useQueryClient();
  const [format, setFormat] = useState<string>('json');
  const [file, setFile] = useState<File>();
  // 確認したファイルと形式を結果と一緒に持ち、反映ではそれを送る（確認していないファイルを反映しない）
  const [checked, setChecked] = useState<{ preview: ImportPreview; file: File; format: string }>();
  const preview = checked?.preview;
  const [error, setError] = useState<string>();
  const [done, setDone] = useState<string>();
  const [isBusy, setIsBusy] = useState(false);
  const errorRef = useFocusWhenShown<HTMLParagraphElement>(error);
  const doneRef = useFocusWhenShown<HTMLParagraphElement>(done);
  const accept = IMPORT_FORMATS.find((x) => x.value === format)?.accept;

  const formOf = (target: { file: File; format: string }, extra: Record<string, string> = {}) => {
    const form = new FormData();
    form.append('format', target.format);
    form.append('file', target.file);
    for (const [key, value] of Object.entries(extra)) {
      form.append(key, value);
    }
    return form;
  };

  const run = async (action: () => Promise<void>) => {
    setIsBusy(true);
    setError(undefined);
    setDone(undefined);
    try {
      await action();
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setIsBusy(false);
    }
  };

  const check = (target: { file: File; format: string }) =>
    run(async () => {
      // サーバーやIIS の上限で理由の分からない誤りにならないよう、送る前に断る
      if (target.file.size > MAX_FILE_BYTES) {
        throw new Error(`ファイルが大きすぎます。${MAX_FILE_BYTES / 1024 / 1024}MB までのファイルを選んでください。`);
      }
      setChecked(undefined);
      const result = await apiSend<ImportPreview>('POST', 'api/admin/transfer/import/preview', formOf(target));
      setChecked({ ...target, preview: result });
    });

  const apply = async (target: NonNullable<typeof checked>) => {
    const current = target.preview;
    const deleted = current.summary.reduce((sum, x) => sum + x.deleted, 0);
    const isOk = await feedback.confirm({
      title: '設定を置き換えますか？',
      body: `今の設定を、このファイルの内容に置き換えます。${deleted > 0 ? `削除 ${deleted} 件を含みます。` : ''}`
        + '置き換える前の設定は、データの場所の backups フォルダーにファイルで残します。そのファイルを取り込むと元に戻せます。',
      action: '置き換える',
      isDanger: true,
    });
    if (!isOk) {
      return;
    }
    await run(async () => {
      const send = (confirmed: boolean) =>
        apiSend<{ savedAs: string }>('POST', 'api/admin/transfer/import/apply', formOf(target, {
          baseRevision: String(current.baseRevision),
          ...(confirmed && { confirmed: 'true' }),
        }));
      let result: { savedAs: string };
      try {
        result = await send(false);
      } catch (e) {
        if (!(e instanceof ApiError) || e.code !== 'self_lockout') {
          if (e instanceof ApiError && e.code === 'settings_changed') {
            setChecked(undefined);
          }
          throw e;
        }
        const isConfirmed = await feedback.confirm({
          title: '設定画面に入れなくなります',
          body: e.message,
          action: 'それでも反映する',
          isDanger: true,
        });
        if (!isConfirmed) {
          return;
        }
        result = await send(true);
      }
      const needsPassword = current.notes.some((x) => x.message.includes('パスワード'));
      setChecked(undefined);
      setDone(
        `取り込みました。${needsPassword ? '接続のパスワードを入力し直してください。' : ''}`
          + `置き換える前の設定は backups フォルダーの ${result.savedAs} に残しました。`,
      );
      // ヘッダのシステム名やメニューも含め、すべて読み直す
      await queryClient.invalidateQueries();
    });
  };

  return (
    <section aria-labelledby="transfer-import">
      <h3 id="transfer-import" className="settings-subhead">
        取り込み
      </h3>
      <p className="settings-lead">
        書き出したファイルを取り込むと、今の設定はファイルの内容に置き換わります（ファイルにない設定は削除します）。認証の設定は変わりません。反映する前に、変わる内容を確かめられます。
      </p>
      <div className="field">
        <label className="field-label" htmlFor={formatId}>
          形式
        </label>
        <select
          id={formatId}
          className="input input-long"
          value={format}
          disabled={isBusy}
          onChange={(e) => {
            setFormat(e.target.value);
            setChecked(undefined);
          }}
        >
          {IMPORT_FORMATS.map((x) => (
            <option key={x.value} value={x.value} disabled={x.disabled}>
              {x.label}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field-label" htmlFor={fileId}>
          ファイル
        </label>
        <input
          id={fileId}
          type="file"
          accept={accept}
          disabled={isBusy}
          onChange={(e) => {
            setFile(e.target.files?.[0]);
            setChecked(undefined);
          }}
        />
      </div>
      <p>
        <button type="button" className="btn" disabled={!file || isBusy} onClick={() => file && void check({ file, format })}>
          {isBusy && !preview ? '確認中…' : '確認する'}
        </button>
      </p>
      {error && (
        <p ref={errorRef} tabIndex={-1} className="notice notice-error" role="alert">
          {error}
        </p>
      )}
      {done && (
        <p ref={doneRef} tabIndex={-1} role="status" className="notice notice-success">
          {done}
        </p>
      )}
      {preview && (
        <>
          <ImportResult preview={preview} />
          <p>
            <button
              type="button"
              className="btn btn-primary"
              disabled={!preview.canApply || isBusy}
              onClick={() => checked && void apply(checked)}
            >
              {isBusy ? '反映中…' : '反映する'}
            </button>
          </p>
        </>
      )}
    </section>
  );
}

const sizeOf = (bytes: number) =>
  bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;

const dateOf = (name: string) => `${name.slice(0, 4)}/${name.slice(4, 6)}/${name.slice(6, 8)}`;

function BackupSection() {
  return (
    <section aria-labelledby="transfer-backup">
      <h3 id="transfer-backup" className="settings-subhead">
        自動バックアップ
      </h3>
      <Loaded query={useAdminQuery<Backups>('transfer/backups')}>
        {(backups) => (
          <>
            {!backups.enabled ? (
              <p className="notice notice-warn">自動バックアップは無効です（サーバーの設定 Backup:Enabled）。</p>
            ) : backups.provider === 'sqlServer' ? (
              <p className="settings-lead">
                SQL Server の DB は、SQL Server のバックアップで守ってください。暗号化の鍵だけを毎日写し、{backups.generations} 世代残します。
              </p>
            ) : (
              <p className="settings-lead">
                毎日 1 回、DB と暗号化の鍵を写し、{backups.generations} 世代残します。場所は、データの置き場所の backups フォルダーです。戻し方は、配置の手順書（IIS・App Service）の「バックアップから戻す」を見てください。
              </p>
            )}
            {backups.items.length === 0 ? (
              <p>バックアップはまだありません。アプリの起動から 1 分後に、最初のバックアップを作ります。</p>
            ) : (
              <table className="table" aria-label="バックアップ">
                <thead>
                  <tr>
                    <th scope="col">日付</th>
                    <th scope="col">大きさ</th>
                  </tr>
                </thead>
                <tbody>
                  {backups.items.map((x) => (
                    <tr key={x.name}>
                      <td>{dateOf(x.name)}</td>
                      <td className="cell-number">{sizeOf(x.sizeBytes)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
            {backups.canResetAll && <ResetSection />}
          </>
        )}
      </Loaded>
    </section>
  );
}

/** 開発環境だけ。設定の確かめ用に、まっさらな状態へ戻す。 */
function ResetSection() {
  const feedback = useFeedback();
  const queryClient = useQueryClient();
  const [isSending, setIsSending] = useState(false);

  const reset = async () => {
    const isConfirmed = await feedback.confirm({
      title: 'すべての設定を消す',
      body: 'すべての設定を消します。消した後は管理者もいなくなり、最初に開いた人が管理者になれます。よろしいですか？',
      action: 'すべて消す',
      isDanger: true,
    });
    if (!isConfirmed) return;
    setIsSending(true);
    try {
      await apiSend('POST', 'api/admin/transfer/reset');
      // 管理者でなくなったので、セッションから読み直して「まだ管理者がいません」の画面に切り替える
      await queryClient.invalidateQueries();
    } catch {
      feedback.toast('消せませんでした。もう一度お試しください。');
    } finally {
      setIsSending(false);
    }
  };

  return (
    <section aria-labelledby="transfer-reset">
      <h3 id="transfer-reset" className="settings-subhead">
        すべての設定を消す（開発環境だけ）
      </h3>
      <p className="settings-lead">
        設定、アイコン、利用者が保存した条件、履歴と記録をすべて消して、まっさらな状態に戻します。元に戻せません。
      </p>
      <button type="button" className="btn btn-danger" disabled={isSending} onClick={() => void reset()}>
        すべての設定を消す
      </button>
    </section>
  );
}
