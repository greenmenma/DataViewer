import { useId, useState } from 'react';
import type { FilterGroup } from '../../../ui/filter/types';
import type { GridLayoutData, SearchScreen } from '../types';
import { ExportDialog, type ExportFormat } from './ExportDialog';

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  filter: FilterGroup;
  total: number | undefined;
  hasUnsaved: boolean;
}

/** ツールバーの「出力」。権限があるときだけ出す。 */
export function OutputMenu({ screen, layout, filter, total, hasUnsaved }: Props) {
  const id = useId();
  const [format, setFormat] = useState<ExportFormat>();
  if (!screen.rights.includes('export')) return null;

  const choose = (next: ExportFormat) => {
    document.getElementById(id)?.hidePopover?.();
    setFormat(next);
  };

  return (
    <>
      <button type="button" className="btn output-button" popoverTarget={id} aria-haspopup="menu">
        出力
      </button>
      <div id={id} popover="auto" className="output-menu" role="menu" aria-label="出力の形式">
        <button type="button" role="menuitem" onClick={() => choose('xlsx')}>
          Excel で出力
        </button>
        <button type="button" role="menuitem" onClick={() => choose('csv')}>
          CSV で出力
        </button>
      </div>
      {format && (
        <ExportDialog
          screen={screen}
          layout={layout}
          filter={filter}
          total={total}
          hasUnsaved={hasUnsaved}
          format={format}
          onClose={() => setFormat(undefined)}
        />
      )}
    </>
  );
}
