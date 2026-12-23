import { useId, useState } from 'react';
import type { OptionLabels } from '../../../grid/Grid';
import type { FilterGroup } from '../../../ui/filter/types';
import type { GridLayoutData, SearchScreen } from '../types';
import { ExportDialog, type ExportFormat } from './ExportDialog';
import { PrintDialog } from './PrintDialog';

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  filter: FilterGroup;
  total: number | undefined;
  hasUnsaved: boolean;
  optionLabels: OptionLabels;
}

/** ツールバーの「出力」と「印刷」。それぞれ権限があるときだけ出す。 */
export function OutputMenu({ screen, layout, filter, total, hasUnsaved, optionLabels }: Props) {
  const id = useId();
  const [format, setFormat] = useState<ExportFormat>();
  const [isPrinting, setIsPrinting] = useState(false);
  const canExport = screen.rights.includes('export');
  const canPrint = screen.rights.includes('print');
  if (!canExport && !canPrint) return null;

  const choose = (next: ExportFormat) => {
    document.getElementById(id)?.hidePopover?.();
    setFormat(next);
  };

  return (
    <>
      {canExport && (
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
        </>
      )}
      {canPrint && (
        <button type="button" className="btn" onClick={() => setIsPrinting(true)}>
          印刷
        </button>
      )}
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
      {isPrinting && (
        <PrintDialog
          screen={screen}
          layout={layout}
          filter={filter}
          total={total}
          hasUnsaved={hasUnsaved}
          optionLabels={optionLabels}
          onClose={() => setIsPrinting(false)}
        />
      )}
    </>
  );
}
