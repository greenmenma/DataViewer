import { useState } from 'react';
import { apiSend, ApiError } from '../../../api/client';
import { useSession } from '../../../app/SessionProvider';
import type { OptionLabels } from '../../../grid/Grid';
import { Dialog } from '../../../ui/Dialog';
import { describeFilter } from '../../../ui/filter/describe';
import type { FilterColumn, FilterGroup } from '../../../ui/filter/types';
import { screenPath, type GridLayoutData, type SearchScreen } from '../types';
import { outputColumns } from './outputColumns';

type PaperChoice = 'a4-landscape' | 'a4-portrait' | 'a3-landscape' | 'a3-portrait';

const PAPERS: [PaperChoice, string][] = [
  ['a4-landscape', 'A4 横'],
  ['a4-portrait', 'A4 縦'],
  ['a3-landscape', 'A3 横'],
  ['a3-portrait', 'A3 縦'],
];

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  /** 一覧に出している検索の条件。 */
  filter: FilterGroup;
  total: number | undefined;
  hasUnsaved: boolean;
  optionLabels: OptionLabels;
  onClose: () => void;
}

/** 用紙・列幅・ガントを選び、印刷専用画面を新しいタブで開く。 */
export function PrintDialog({ screen, layout, filter, total, hasUnsaved, optionLabels, onClose }: Props) {
  const { printLimit } = useSession();
  const [paper, setPaper] = useState<PaperChoice>('a4-landscape');
  const [fitToPaper, setFitToPaper] = useState(true);
  const [withGantt, setWithGantt] = useState(false);
  const [isRunning, setIsRunning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const isOverLimit = total !== undefined && total > printLimit;

  const open = async () => {
    // 押した直後に開かないと、ブラウザーがポップアップとして止める
    const tab = window.open('', '_blank');
    if (!tab) {
      setError('ブラウザーが新しいタブを止めました。このサイトのポップアップを許可してください。');
      return;
    }
    tab.opener = null;
    setIsRunning(true);
    setError(null);
    try {
      const columns: FilterColumn[] = screen.columns.map((x) => ({
        name: x.name,
        label: x.label,
        type: x.type,
        options: Array.isArray(x.options) ? x.options : undefined,
      }));
      const [size, orientation] = paper.split('-');
      const body = {
        filter,
        sort: layout.sort,
        columns: outputColumns(screen, layout, 'visible'),
        condition: describeFilter(filter, columns, optionLabels),
        paper: size,
        orientation,
        fitToPaper,
        withGantt,
      };
      const { jobId } = await apiSend<{ jobId: string }>('POST', `${screenPath(screen.id)}/print-jobs`, body);
      tab.location.href = new URL(`print/${encodeURIComponent(jobId)}`, document.baseURI).href;
      onClose();
    } catch (e) {
      tab.close();
      setError(e instanceof ApiError ? e.message : '印刷の準備ができませんでした。');
      setIsRunning(false);
    }
  };

  return (
    <Dialog
      title="印刷設定"
      onClose={onClose}
      actions={
        <>
          <button type="button" className="btn" onClick={onClose}>
            閉じる
          </button>
          <button type="button" className="btn btn-primary" disabled={isOverLimit || isRunning} onClick={() => void open()}>
            印刷画面を開く
          </button>
        </>
      }
    >
      {isOverLimit ? (
        <p role="alert" className="field-error">
          印刷の上限（{printLimit.toLocaleString()} 行）を超えています。条件を絞ってください。
        </p>
      ) : (
        <p>{total === undefined ? '検索結果を印刷します。' : `検索結果（${total.toLocaleString()} 件）を印刷します。`}</p>
      )}
      {hasUnsaved && <p className="output-notice">保存していない変更は含みません。</p>}
      <fieldset className="output-choices" disabled={isRunning}>
        <legend>用紙</legend>
        {PAPERS.map(([value, label]) => (
          <label key={value} className="check">
            <input type="radio" name="paper" checked={paper === value} onChange={() => setPaper(value)} />
            {label}
          </label>
        ))}
      </fieldset>
      <fieldset className="output-choices" disabled={isRunning}>
        <legend>列幅</legend>
        <label className="check">
          <input type="radio" name="fit" checked={fitToPaper} onChange={() => setFitToPaper(true)} />
          用紙に合わせて縮める
        </label>
        <label className="check">
          <input type="radio" name="fit" checked={!fitToPaper} onChange={() => setFitToPaper(false)} />
          そのまま
        </label>
        <p className="field-hint">縮めても入らない列は、次のページに分けて印刷します。</p>
      </fieldset>
      {screen.gantt && (
        <fieldset className="output-choices" disabled={isRunning}>
          <legend>ガント</legend>
          <label className="check">
            <input type="checkbox" checked={withGantt} onChange={(e) => setWithGantt(e.target.checked)} />
            ガントも印刷する
          </label>
        </fieldset>
      )}
      {error && !isOverLimit && (
        <p role="alert" className="field-error">
          {error}
        </p>
      )}
    </Dialog>
  );
}
