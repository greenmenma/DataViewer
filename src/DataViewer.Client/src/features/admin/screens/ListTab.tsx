import { useState } from 'react';
import { Check, Field } from '../../../ui/Field';
import { GanttSettings } from './GanttSettings';
import type { SortKey } from './screenTypes';
import { NumberInput, type ScreenTabProps } from './SourceTab';

const MAX_SORT_KEYS = 5;

/** 一覧の並び順と、続きの行の出し方。 */
export function ListTab({ value, change }: ScreenTabProps) {
  const { columns, initialSort, paging } = value;
  const [added, setAdded] = useState('');
  const rest = columns.filter((x) => x.sortable && !initialSort.some((s) => s.column === x.name));
  const labelOf = (name: string) => columns.find((x) => x.name === name)?.label || name;
  const setSort = (next: SortKey[]) => change({ initialSort: next });
  const hasAggregate = columns.some((x) => x.aggregate);

  return (
    <>
      <div className="field" data-field="searchOnOpen">
        <span className="field-label">最初の検索</span>
        <div className="field-body">
          <Check
            label="開いたときに検索する"
            checked={value.searchOnOpen ?? false}
            onChange={(searchOnOpen) => change({ searchOnOpen })}
          />
          <p className="field-hint">外すと、「検索」を押すまで DB に問い合わせません。行の多い表では、外すことをお勧めします。</p>
        </div>
      </div>
      <Field
        name="initialSort"
        label="初期の並び順"
        hint={`上にある列から順に並べます。${MAX_SORT_KEYS} 列まで選べます。指定がなければ、行を一意にする列の順になります。`}
      >
        <SortKeys>
          {initialSort.map((x, i) => (
            <li key={x.column}>
              <span>{labelOf(x.column)}</span>
              <select
                className="input"
                aria-label={`${labelOf(x.column)}の向き`}
                value={x.direction}
                onChange={(e) => setSort(initialSort.with(i, { ...x, direction: e.target.value as SortKey['direction'] }))}
              >
                <option value="asc">昇順</option>
                <option value="desc">降順</option>
              </select>
              <button
                type="button"
                className="btn btn-quiet"
                aria-label={`${labelOf(x.column)}を先にする`}
                disabled={i === 0}
                onClick={() => setSort(initialSort.toSpliced(i, 1).toSpliced(i - 1, 0, x))}
              >
                ↑
              </button>
              <button
                type="button"
                className="btn btn-quiet"
                aria-label={`${labelOf(x.column)}を並び順から外す`}
                onClick={() => setSort(initialSort.toSpliced(i, 1))}
              >
                外す
              </button>
            </li>
          ))}
          {initialSort.length < MAX_SORT_KEYS && (
            <li>
              <select
                className="input"
                aria-label="並び順に加える列"
                value={added}
                disabled={rest.length === 0}
                onChange={(e) => setAdded(e.target.value)}
              >
                <option value="">{rest.length === 0 ? '加えられる列なし' : '列を選ぶ…'}</option>
                {rest.map((x) => (
                  <option key={x.name} value={x.name}>
                    {x.label || x.name}
                  </option>
                ))}
              </select>
              <button
                type="button"
                className="btn"
                disabled={!added}
                onClick={() => {
                  setSort([...initialSort, { column: added, direction: 'asc' }]);
                  setAdded('');
                }}
              >
                並び順に追加
              </button>
            </li>
          )}
        </SortKeys>
      </Field>
      <fieldset className="field">
        <legend className="visually-hidden">続きの表示</legend>
        <span className="field-label" aria-hidden="true">
          続きの表示
        </span>
        <div className="checks">
          {(
            [
              ['infinite', 'スクロールで続きを読む'],
              ['page', 'ページを切り替える'],
            ] as const
          ).map(([mode, label]) => (
            <label key={mode} className="check">
              <input
                type="radio"
                name="paging-mode"
                checked={paging.mode === mode}
                onChange={() => change({ paging: { ...paging, mode } })}
              />
              {label}
            </label>
          ))}
        </div>
      </fieldset>
      {paging.mode === 'page' && (
        <Field name="paging.pageSize" label="1 ページの行数" hint="10〜500 行。">
          <NumberInput value={paging.pageSize} onChange={(pageSize) => change({ paging: { ...paging, pageSize } })} />
        </Field>
      )}
      <div className="field">
        <span className="field-label">合計</span>
        <div className="field-body">
          <Check label="合計の行を表示する" checked={value.showTotals} onChange={(showTotals) => change({ showTotals })} />
          <p className="field-hint">
            {hasAggregate
              ? '条件に当てはまるすべての行から計算します。'
              : '「列」の「詳細」で、合計の行に出す集計を選んでください。'}
          </p>
        </div>
      </div>
      <GanttSettings value={value} change={change} />
    </>
  );
}

function SortKeys({ children, id, ...rest }: { children: React.ReactNode; id?: string; [attribute: string]: unknown }) {
  return (
    <ul id={id} className="sort-keys" {...rest}>
      {children}
    </ul>
  );
}
