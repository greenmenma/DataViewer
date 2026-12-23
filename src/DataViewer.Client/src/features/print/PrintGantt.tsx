import { colorOf } from '../../gantt/colors';
import { textOfDay, type Day } from '../../gantt/dates';
import { daysOf, itemCountOf } from '../../gantt/items';
import type { GanttInfo } from '../search/types';

/** 印刷用のガントの期間。値がひとつもなければ null。 */
export interface PrintRange {
  start: Day;
  /** 終わりの日（含む）。 */
  end: Day;
}

type ValueOf = (name: string) => string | null;

/** 印刷する行の日付の最小〜最大に、前後 1 日を加える。 */
export function printRangeOf(gantt: GanttInfo, valueOfRows: ValueOf[]): PrintRange | null {
  let min = Infinity;
  let max = -Infinity;
  for (const valueOf of valueOfRows) {
    for (let i = 0; i < itemCountOf(gantt); i++) {
      const days = daysOf(gantt, i, valueOf);
      if (!days) continue;
      min = Math.min(min, days.start, days.end);
      max = Math.max(max, days.start, days.end);
    }
  }
  return min === Infinity ? null : { start: min - 1, end: max + 1 };
}

/** 月の目盛りの文字の数の上限。用紙の幅の 35% に収まる数。 */
const MAX_MONTH_LABELS = 12;
const MONTH_STEPS = [1, 2, 3, 6, 12];

const slash = (day: Day) => textOfDay(day).replaceAll('-', '/');
const percent = (value: number) => `${(value * 100).toFixed(3)}%`;

/** 見出しの月の目盛り。 */
export function PrintGanttHead({ range }: { range: PrintRange }) {
  const span = range.end - range.start + 1;
  const months: { day: Day; label: string; month: number }[] = [];
  const first = new Date(range.start * 86_400_000);
  for (let y = first.getUTCFullYear(), m = first.getUTCMonth(); ; m++) {
    const day = Math.max(range.start, Date.UTC(y, m, 1) / 86_400_000);
    if (day > range.end) break;
    const date = new Date(Date.UTC(y, m, 1));
    months.push({ day, label: `${date.getUTCFullYear()}年${date.getUTCMonth() + 1}月`, month: date.getUTCMonth() });
  }
  // 期間が長いときは、文字が重ならないよう 2・3・6・12 か月おきにする（1 月にそろえる）
  const step = MONTH_STEPS.find((x) => months.length / x <= MAX_MONTH_LABELS) ?? 12;
  const shown = step === 1 ? months : months.filter((x) => x.month % step === 0);
  return (
    <th className="print-gantt-head" scope="col">
      <span className="print-gantt-months">
        {shown.map((x) => (
          <span key={x.day} style={{ left: percent((x.day - range.start) / span) }}>
            {x.label}
          </span>
        ))}
      </span>
    </th>
  );
}

interface CellProps {
  gantt: GanttInfo;
  range: PrintRange;
  valueOf: ValueOf;
  isNumber: (name: string) => boolean;
  labelOf: (name: string) => string;
}

/** 1 行分の線とマイルストーン。色の決まりは画面のガントと同じ関数を使う。 */
export function PrintGanttCell({ gantt, range, valueOf, isNumber, labelOf }: CellProps) {
  const span = range.end - range.start + 1;
  return (
    <td className="print-gantt-cell">
      <span className="print-gantt-row">
        {Array.from({ length: itemCountOf(gantt) }, (_, i) => {
          const days = daysOf(gantt, i, valueOf);
          if (!days) return null;
          const bar = gantt.bars[i];
          if (bar) {
            const [start, end] = days.end < days.start ? [days.start, days.start] : [days.start, days.end];
            const color = colorOf(bar.color, bar.colorRules, valueOf, isNumber);
            const label = bar.label ? labelOf(bar.label) : '';
            return (
              <span
                key={i}
                data-testid="print-gantt-bar"
                role="img"
                aria-label={`${label ? `${label} ` : ''}${slash(days.start)}〜${slash(days.end)}`}
                className="print-gantt-bar"
                style={{
                  left: percent((start - range.start) / span),
                  width: percent((end - start + 1) / span),
                  background: `var(--gantt-${color})`,
                }}
              />
            );
          }
          const milestone = gantt.milestones[i - gantt.bars.length]!;
          const color = colorOf(milestone.color, milestone.colorRules, valueOf, isNumber);
          return (
            <span
              key={i}
              data-testid="print-gantt-milestone"
              role="img"
              aria-label={slash(days.start)}
              className={`print-gantt-milestone print-gantt-${milestone.shape}`}
              style={{ left: percent((days.start - range.start + 0.5) / span), background: `var(--gantt-${color})` }}
            />
          );
        })}
      </span>
    </td>
  );
}

