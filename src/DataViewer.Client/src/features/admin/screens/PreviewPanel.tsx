import { useState } from 'react';
import { ApiError, apiSend } from '../../../api/client';
import { diffColumns, mergeColumns } from './mergeColumns';
import { TYPE_NAMES, type ScreenConfig, type ScreenPreview } from './screenTypes';
import type { ScreenTabProps } from './SourceTab';

/** 結果に関わる項目だけを比べる。キーは警告にしか関わらない。 */
const definitionOf = ({ connectionId, source: { keyColumns: _, ...source } }: ScreenConfig) =>
  JSON.stringify([connectionId, source]);

interface Result {
  preview: ScreenPreview;
  definition: string;
}

/** 保存する前の定義を実行し、見つかった列を取り込む。 */
export function PreviewPanel({ value, change, onError }: ScreenTabProps & { onError: (error: unknown) => void }) {
  const [isRunning, setIsRunning] = useState(false);
  const [result, setResult] = useState<Result>();
  const [error, setError] = useState('');

  const run = async () => {
    setIsRunning(true);
    setResult(undefined);
    setError('');
    try {
      const definition = definitionOf(value);
      setResult({ preview: await apiSend<ScreenPreview>('POST', 'api/admin/screens/preview', value), definition });
    } catch (e) {
      if (e instanceof ApiError && e.errors.length > 0) {
        setError('実行できませんでした。赤い欄を確かめてください。');
        onError(e);
      } else {
        setError(e instanceof Error ? e.message : '実行できませんでした。');
      }
    } finally {
      setIsRunning(false);
    }
  };

  return (
    <section className="tryout" aria-label="試し実行">
      <h3>試し実行</h3>
      <p className="settings-lead">
        保存する前に、先頭の 50 行を取り出して確かめます。あなたの情報で実行し、「列と行の制限」の行の条件は使いません。
      </p>
      <button type="button" className="btn" disabled={isRunning} onClick={() => void run()}>
        {isRunning ? '実行中…' : '試し実行'}
      </button>
      <div role="status">{error && <p className="field-error">{error}</p>}</div>
      {result && (
        <PreviewResult
          preview={result.preview}
          isOutdated={result.definition !== definitionOf(value)}
          value={value}
          change={change}
        />
      )}
    </section>
  );
}

interface PreviewResultProps extends ScreenTabProps {
  preview: ScreenPreview;
  isOutdated: boolean;
}

function PreviewResult({ preview, isOutdated, value, change }: PreviewResultProps) {
  const { added, removed, changed, labeled, unsupported } = diffColumns(value.columns, preview);
  const suggested = value.source.keyColumns.length === 0 ? preview.suggestedKeyColumns : [];
  const hasDiff = added.length + removed.length + changed.length + labeled.length + suggested.length > 0;

  return (
    <>
      {preview.warnings.map((x) => (
        <p key={x} className="notice notice-warn">
          {x}
        </p>
      ))}
      <div className="column-diff">
        {hasDiff ? (
          <ul>
            {added.length > 0 && <li>増える列：{added.join('、')}</li>}
            {removed.length > 0 && <li>なくなる列：{removed.join('、')}（並び順や制限からも外れます）</li>}
            {changed.map((x) => (
              <li key={x.name}>
                型が変わる列：{x.name}（{TYPE_NAMES[x.before]}から{TYPE_NAMES[x.after]}へ）
              </li>
            ))}
            {labeled.length > 0 && (
              <li>表示名を DB のコメントにする列：{labeled.map((x) => `${x.name}（${x.label}）`).join('、')}</li>
            )}
            {suggested.length > 0 && <li>行を一意にする列の候補：{suggested.join('、')}</li>}
          </ul>
        ) : (
          <p>列に変わりはありません。</p>
        )}
        {unsupported.length > 0 && <p className="field-hint">表示できない型のため使わない列：{unsupported.join('、')}</p>}
        <button
          type="button"
          className="btn"
          disabled={!hasDiff || isOutdated}
          onClick={() => change(mergeColumns(value, preview))}
        >
          列に反映
        </button>
        {isOutdated && <p className="field-error">定義が変わりました。もう一度、試し実行をしてください。</p>}
      </div>
      <div className="table-scroll preview-table" tabIndex={0} role="region" aria-label="試し実行の結果">
        <table className="table">
          <thead>
            <tr>
              {preview.columns.map((x, i) => (
                <th key={i}>
                  {x.name}
                  <small>{x.dbType}</small>
                  {x.comment && <small>{x.comment}</small>}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {preview.rows.map((row, i) => (
              <tr key={i}>
                {row.map((cell, j) => (
                  <td key={j} className={preview.columns[j]?.type === 'number' ? 'cell-number' : undefined}>
                    {cell}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
        {preview.rows.length === 0 && <p>当てはまる行がありません。列は取り込めます。</p>}
      </div>
      <details className="preview-sql">
        <summary>
          {preview.rows.length} 行を {preview.elapsedMilliseconds.toLocaleString('ja-JP')} ミリ秒で取得。実行した SQL を見る
        </summary>
        <pre>{preview.sql}</pre>
      </details>
    </>
  );
}
