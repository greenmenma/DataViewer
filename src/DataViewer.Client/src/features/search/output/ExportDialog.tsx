import { useEffect, useRef, useState } from 'react';
import { apiSend, ApiError } from '../../../api/client';
import { Dialog } from '../../../ui/Dialog';
import { useFeedback } from '../../../ui/Feedback';
import type { FilterGroup } from '../../../ui/filter/types';
import { screenPath, type GridLayoutData, type SearchScreen } from '../types';
import { outputColumns } from './outputColumns';

export type ExportFormat = 'xlsx' | 'csv';
type CsvEncoding = 'utf8Bom' | 'shiftJis';

/** Excel の 1 シートに入る行数（見出しを除く）。 */
export const EXCEL_MAX_ROWS = 1_048_575;

interface ExportResponse {
  exportId: string;
  rows: number;
  fileName: string;
}

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  /** 一覧に出している検索の条件（入力中で、まだ検索していない条件は使わない）。 */
  filter: FilterGroup;
  total: number | undefined;
  hasUnsaved: boolean;
  format: ExportFormat;
  onClose: () => void;
}

/** 出力の形式・文字コード・対象の列を選び、全件をファイルにする。 */
export function ExportDialog({ screen, layout, filter, total, hasUnsaved, format: initial, onClose }: Props) {
  const { toast } = useFeedback();
  const isTooManyForExcel = total !== undefined && total > EXCEL_MAX_ROWS;
  const [format, setFormat] = useState<ExportFormat>(isTooManyForExcel ? 'csv' : initial);
  const [encoding, setEncoding] = useState<CsvEncoding>('utf8Bom');
  const [scope, setScope] = useState<'visible' | 'all'>('visible');
  const [isRunning, setIsRunning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const abort = useRef<AbortController | null>(null);
  // 出力中に画面を離れたら、サーバーの書き出しと DB の問い合わせも止める
  useEffect(() => () => abort.current?.abort(), []);

  const start = async () => {
    const controller = new AbortController();
    abort.current = controller;
    setIsRunning(true);
    setError(null);
    try {
      const body = { filter, sort: layout.sort, columns: outputColumns(screen, layout, scope), format, encoding };
      const result = await apiSend<ExportResponse>('POST', `${screenPath(screen.id)}/exports`, body, { signal: controller.signal });
      download(`api/exports/${encodeURIComponent(result.exportId)}`, result.fileName);
      // 受け取りはブラウザーのダウンロードに任せるため、失敗しても画面からは分からない。「始めた」と言う
      toast(`${result.rows.toLocaleString()} 件のファイルのダウンロードを始めました。届かないときは、もう一度出力してください。`);
      onClose();
    } catch (e) {
      if (controller.signal.aborted) return;
      setError(e instanceof ApiError ? e.message : '出力できませんでした。');
      setIsRunning(false);
    }
  };

  const cancel = () => {
    abort.current?.abort();
    setIsRunning(false);
  };

  return (
    <Dialog
      title="出力"
      onClose={isRunning ? cancel : onClose}
      actions={
        isRunning ? (
          <button type="button" className="btn" onClick={cancel}>
            取り消し
          </button>
        ) : (
          <>
            <button type="button" className="btn" onClick={onClose}>
              閉じる
            </button>
            <button type="button" className="btn btn-primary" onClick={() => void start()}>
              出力
            </button>
          </>
        )
      }
    >
      <p>{total === undefined ? '検索結果の全件を出力します。' : `検索結果の全件（${total.toLocaleString()} 件）を出力します。`}</p>
      {hasUnsaved && <p className="output-notice">保存していない変更は含みません。</p>}
      <fieldset className="output-choices" disabled={isRunning}>
        <legend>形式</legend>
        <Radio name="format" label="Excel" checked={format === 'xlsx'} disabled={isTooManyForExcel} onChange={() => setFormat('xlsx')} />
        <Radio name="format" label="CSV" checked={format === 'csv'} onChange={() => setFormat('csv')} />
        {isTooManyForExcel && (
          <p className="field-hint">Excel の 1 シートに入る {EXCEL_MAX_ROWS.toLocaleString()} 行を超えるため、CSV で出力します。</p>
        )}
        {format === 'xlsx' && (
          <p className="field-hint">
            Excel の 1 つのセルには 32,767 文字までしか入らないため、それより長い値は切れます。切りたくないときは CSV で出力してください。
          </p>
        )}
      </fieldset>
      {format === 'csv' && (
        <fieldset className="output-choices" disabled={isRunning}>
          <legend>CSV の文字コード</legend>
          <Radio name="encoding" label="UTF-8（BOM 付き）" checked={encoding === 'utf8Bom'} onChange={() => setEncoding('utf8Bom')} />
          <Radio name="encoding" label="Shift_JIS" checked={encoding === 'shiftJis'} onChange={() => setEncoding('shiftJis')} />
          {encoding === 'shiftJis' && <p className="field-hint">Shift_JIS で表せない文字は「?」になります。</p>}
        </fieldset>
      )}
      <fieldset className="output-choices" disabled={isRunning}>
        <legend>対象の列</legend>
        <Radio name="scope" label="表示中の列" checked={scope === 'visible'} onChange={() => setScope('visible')} />
        <Radio name="scope" label="すべての列" checked={scope === 'all'} onChange={() => setScope('all')} />
      </fieldset>
      {isRunning && (
        <p role="status" className="output-running">
          出力しています…
        </p>
      )}
      {error && (
        <p role="alert" className="field-error">
          {error}
        </p>
      )}
    </Dialog>
  );
}

function Radio(props: { name: string; label: string; checked: boolean; disabled?: boolean; onChange: () => void }) {
  return (
    <label className="check">
      <input type="radio" name={props.name} checked={props.checked} disabled={props.disabled} onChange={props.onChange} />
      {props.label}
    </label>
  );
}

/** ブラウザーに直接保存させる（画面のメモリにファイルを読み込まない）。 */
function download(path: string, fileName: string) {
  const link = document.createElement('a');
  link.href = new URL(path, document.baseURI).href;
  link.download = fileName;
  document.body.append(link);
  link.click();
  link.remove();
}
