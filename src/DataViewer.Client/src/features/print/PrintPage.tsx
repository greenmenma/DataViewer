import { useQuery } from '@tanstack/react-query';
import { useEffect, useMemo } from 'react';
import { useParams } from 'react-router';
import { apiGet, ApiError } from '../../api/client';
import { formatCell } from '../../grid/cells';
import type { GridColumn } from '../../grid/types';
import { Loading } from '../../ui/Loading';
import { layoutColumns, PAGE_MARGIN_MM, paperWidth, type ColumnGroup } from './layout';
import { PrintGanttCell, PrintGanttHead, printRangeOf, type PrintRange } from './PrintGantt';
import type { PrintColumn, PrintJob } from './types';
import './print.css';

/** ガントに取る幅の、用紙の幅に対する割合。 */
const GANTT_SHARE = 0.35;

const ORIENTATION_TEXT = { landscape: '横', portrait: '縦' } as const;

/** 印刷専用画面（U05）。検索画面で作った印刷の内容を、用紙に合わせた表にする。 */
export function PrintPage() {
  const { jobId = '' } = useParams();
  const query = useQuery({
    queryKey: ['print-job', jobId],
    queryFn: ({ signal }) => apiGet<PrintJob>(`api/print-jobs/${encodeURIComponent(jobId)}`, signal),
    staleTime: Infinity,
  });

  useEffect(() => {
    if (query.data) document.title = `${query.data.screenName} の印刷|${query.data.systemName}`;
    // 読み込めないときも、ほかのタブと見分けられる名前にする
    else if (query.error) document.title = '印刷できません';
  }, [query.data, query.error]);

  if (query.error) {
    return (
      <main className="print-page">
        <section role="alert" className="print-error">
          <h1>印刷できません</h1>
          <p>{query.error instanceof ApiError ? query.error.message : '印刷の内容を読み込めませんでした。'}</p>
        </section>
      </main>
    );
  }
  if (!query.data) return <Loading />;
  return <PrintDocument job={query.data} />;
}

function PrintDocument({ job }: { job: PrintJob }) {
  const paper = job.paper === 'a3' ? 'A3' : 'A4';
  const available = paperWidth(paper, job.orientation);
  const all = useMemo(() => [...job.columns, ...job.ganttColumns], [job]);
  const indexOf = useMemo(() => new Map(all.map((x, i) => [x.name, i])), [all]);
  const valueOfRows = useMemo(
    () => job.rows.map((row) => (name: string) => row[indexOf.get(name) ?? -1] ?? null),
    [job.rows, indexOf],
  );
  const range = useMemo(() => (job.gantt ? printRangeOf(job.gantt, valueOfRows) : null), [job.gantt, valueOfRows]);
  const reserved = range ? Math.round(available * GANTT_SHARE) : 0;
  const groups = useMemo(() => layoutColumns(job.columns, available, job.fitToPaper, reserved), [job, available, reserved]);

  return (
    <main className="print-page">
      {/* @page はこの画面にだけ効かせる（print.css に書くと、ほかの画面の印刷にも効いてしまう）。余白は layout.ts の PAGE_MARGIN_MM と同じ */}
      <style>{`@page { size: ${paper} ${job.orientation}; margin: ${PAGE_MARGIN_MM}mm; @bottom-center { content: counter(page) " / " counter(pages); font-size: 9pt; } }`}</style>
      <div className="print-toolbar">
        <button type="button" className="btn btn-primary" onClick={() => window.print()}>
          印刷
        </button>
        <span>{`${paper} ${ORIENTATION_TEXT[job.orientation]}`}</span>
        <span>{`${job.rows.length.toLocaleString()} 件`}</span>
        <small className="muted">ブラウザーの印刷画面で「PDF に保存」を選ぶと PDF にできます。</small>
      </div>
      {groups.map((group, i) => (
        <PrintTable
          key={i}
          job={job}
          group={group}
          available={available}
          gantt={i === groups.length - 1 && range ? { range, width: reserved } : null}
          valueOfRows={valueOfRows}
        />
      ))}
    </main>
  );
}

interface TableProps {
  job: PrintJob;
  group: ColumnGroup;
  available: number;
  gantt: { range: PrintRange; width: number } | null;
  valueOfRows: ((name: string) => string | null)[];
}

function PrintTable({ job, group, available, gantt, valueOfRows }: TableProps) {
  const byName = new Map(job.columns.map((x, i) => [x.name, { column: x, index: i }]));
  const columns = group.columns.map((x) => byName.get(x)!);
  const types = new Map([...job.columns, ...job.ganttColumns].map((x) => [x.name, x]));
  const width = columns.reduce((sum, x) => sum + Math.round(x.column.width * group.scale), 0) + (gantt?.width ?? 0);
  // 列が用紙より狭いときは、見出しを用紙の幅で出すため、余りを見えない詰め物の列に回す
  const hasFiller = width < available;
  const filler = hasFiller ? <td className="print-filler" aria-hidden="true" /> : null;
  const span = columns.length + (gantt ? 1 : 0) + (hasFiller ? 1 : 0);
  return (
    <table className="print-table" style={{ width: hasFiller ? available : width }}>
      <colgroup>
        {columns.map(({ column }) => (
          <col key={column.name} style={{ width: Math.round(column.width * group.scale) }} />
        ))}
        {gantt && <col style={{ width: gantt.width }} />}
        {hasFiller && <col />}
      </colgroup>
      <thead>
        <tr>
          <td colSpan={span} className="print-header">
            <div className="print-header-top">
              <strong>
                {job.systemName} - {job.screenName}
              </strong>
              {job.confidentialText && <span className="print-confidential">{job.confidentialText}</span>}
            </div>
            <div>条件：{job.condition}</div>
            <div>
              出力日時：{job.printedAt}　出力者：{job.printedBy}
            </div>
          </td>
        </tr>
        <tr>
          {columns.map(({ column }) => (
            <th key={column.name} scope="col">
              {column.label}
            </th>
          ))}
          {gantt && <PrintGanttHead range={gantt.range} />}
          {filler}
        </tr>
      </thead>
      <tbody>
        {job.rows.map((row, r) => (
          <tr key={r}>
            {columns.map(({ column, index }) => (
              <td key={column.name} className={column.type === 'number' ? 'print-number' : undefined}>
                {textOf(row[index] ?? null, column)}
              </td>
            ))}
            {gantt && job.gantt && (
              <PrintGanttCell
                gantt={job.gantt}
                range={gantt.range}
                valueOf={valueOfRows[r]!}
                isNumber={(name) => types.get(name)?.type === 'number'}
                labelOf={(name) => {
                  const column = types.get(name);
                  return column ? textOf(valueOfRows[r]!(name), column) : '';
                }}
              />
            )}
            {filler}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** 一覧と同じ書式。選択肢は表示名にする。 */
function textOf(value: string | null, column: PrintColumn): string {
  if (value === null) return '';
  // 数値の列は「1」と「1.00」を同じ値とみなす（サーバーの比べ方と同じ）
  const same = column.type === 'number'
    ? (x: string) => x === value || (Number.isFinite(Number(x)) && Number(x) === Number(value))
    : (x: string) => x === value;
  const option = column.options?.find((x) => same(x.value));
  return option ? option.label : formatCell(value, column as unknown as GridColumn);
}
