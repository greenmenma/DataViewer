import { useState } from 'react';
import { FilterBuilder } from '../../ui/filter/FilterBuilder';
import { checkFilter, prepareFilter } from '../../ui/filter/prepare';
import { emptyGroup, type FilterColumn, type FilterGroup } from '../../ui/filter/types';
import { LoadFilterDialog, SaveFilterDialog } from './FilterDialogs';

interface Props {
  screen: { id: string; name: string };
  columns: FilterColumn[];
  value: FilterGroup;
  onChange: (value: FilterGroup) => void;
  /** 最後に検索した条件。 */
  searched: FilterGroup;
  /** まだ一度も検索していない。 */
  isIdle: boolean;
  /** 確かめて整えた条件を渡す。 */
  onSearch: (filter: FilterGroup) => void;
  isOpen: boolean;
  onToggle: () => void;
}

const countOf = (group: FilterGroup): number =>
  group.items.reduce((sum, x) => sum + (x.kind === 'group' ? countOf(x) : 1), 0);

export function FilterPane({ screen, columns, value, onChange, searched, isIdle, onSearch, isOpen, onToggle }: Props) {
  const [dialog, setDialog] = useState<'save' | 'load'>();
  const [error, setError] = useState<string | null>(null);
  const prepared = prepareFilter(value, columns);
  const count = countOf(prepared);
  const isChanged = JSON.stringify(prepared) !== JSON.stringify(searched);

  /** 誤りがなければ、整えた条件で続ける。 */
  const withValid = (next: (filter: FilterGroup) => void) => {
    const problem = checkFilter(prepared, columns);
    setError(problem);
    if (!problem) next(prepared);
  };

  return (
    <>
      {/* Enter での検索はフォームの機能に任せる。日本語の変換を確定する Enter では送信されない */}
      <form
        className="search-filter"
        aria-label="検索条件"
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          withValid(onSearch);
        }}
      >
        <div className="search-bar">
          <h2>検索条件</h2>
          <button type="submit" className="btn btn-primary">
            検索
          </button>
          <button
            type="button"
            className="btn"
            onClick={() => {
              setError(null);
              onChange(emptyGroup());
            }}
          >
            クリア
          </button>
          <span className="search-divider" />
          <button type="button" className="btn" disabled={count === 0} onClick={() => withValid(() => setDialog('save'))}>
            条件を保存
          </button>
          <button type="button" className="btn" onClick={() => setDialog('load')}>
            条件を呼び出す
          </button>
          {error ? (
            <p className="field-error" role="alert">
              {error}
            </p>
          ) : (
            isChanged && !isIdle && <p className="search-pending">変更した条件は、まだ検索していません</p>
          )}
          <button type="button" className="btn btn-quiet search-toggle" aria-expanded={isOpen} onClick={onToggle}>
            {isOpen ? '条件を閉じる' : `条件を開く（${count} 個）`}
          </button>
        </div>
        {isOpen && (
          <div className="search-conditions">
            {columns.length === 0 ? (
              <p className="muted">この画面には、条件に使える項目がありません。</p>
            ) : (
              <FilterBuilder value={value} onChange={onChange} columns={columns} defaultTextOperator="contains" />
            )}
          </div>
        )}
      </form>
      {/* ダイアログにもフォームがあるため、入れ子にならないようフォームの外に置く */}
      {dialog === 'save' && <SaveFilterDialog screen={screen} filter={prepared} onClose={() => setDialog(undefined)} />}
      {dialog === 'load' && (
        <LoadFilterDialog
          screen={screen}
          columns={columns}
          onClose={() => setDialog(undefined)}
          onLoad={(filter) => {
            setError(null);
            onChange(filter);
            onSearch(filter);
          }}
        />
      )}
    </>
  );
}
