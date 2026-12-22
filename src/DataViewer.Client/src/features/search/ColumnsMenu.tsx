import { useId, useState } from 'react';
import { moveColumn } from './mergeLayout';
import { LoadDialog, SaveDialog } from './SavedDialogs';
import { screenPath, type GridLayoutData, type SavedLayouts, type SearchScreen } from './types';

interface Props {
  screen: SearchScreen;
  layout: GridLayoutData;
  onChange: (layout: GridLayoutData) => void;
  onReset: () => void;
}

const itemsOf = (response: unknown) => (response as SavedLayouts).saved;

/** 列の表示と並び、表示設定の保存と呼び出し。 */
export function ColumnsMenu({ screen, layout, onChange, onReset }: Props) {
  const id = useId();
  const [dialog, setDialog] = useState<'save' | 'load'>();
  const byName = new Map(screen.columns.map((x) => [x.name, x]));
  const visibleCount = layout.columns.filter((x) => x.visible).length;
  const path = `${screenPath(screen.id)}/layouts`;

  return (
    <>
      <button type="button" className="btn columns-button" popoverTarget={id}>
        列
      </button>
      <div id={id} popover="auto" className="columns-menu" role="dialog" aria-label="列の表示設定">
        <ul aria-label="列の並び">
          {layout.columns.map((x, i) => {
            const { label, pinned } = byName.get(x.name)!;
            // 固定した列とそうでない列の間は越えられない
            const canSwap = (other: number) => {
              const target = layout.columns[other];
              return target !== undefined && byName.get(target.name)!.pinned === pinned;
            };
            return (
              <li key={x.name}>
                <label className="check">
                  <input
                    type="checkbox"
                    checked={x.visible}
                    disabled={x.visible && visibleCount === 1}
                    onChange={(e) =>
                      onChange({
                        ...layout,
                        columns: layout.columns.map((c) => (c === x ? { ...c, visible: e.target.checked } : c)),
                      })
                    }
                  />
                  {label}
                </label>
                {pinned && <small className="muted">固定</small>}
                <button
                  type="button"
                  className="icon-button"
                  aria-label={`「${label}」を上へ`}
                  disabled={!canSwap(i - 1)}
                  onClick={() => onChange(moveColumn(layout, x.name, layout.columns[i - 1]!.name))}
                >
                  ↑
                </button>
                <button
                  type="button"
                  className="icon-button"
                  aria-label={`「${label}」を下へ`}
                  disabled={!canSwap(i + 1)}
                  onClick={() => onChange(moveColumn(layout, x.name, layout.columns[i + 2]?.name ?? null))}
                >
                  ↓
                </button>
              </li>
            );
          })}
        </ul>
        <div className="columns-actions">
          <button type="button" className="btn" onClick={() => setDialog('save')}>
            表示設定を保存
          </button>
          <button type="button" className="btn" onClick={() => setDialog('load')}>
            表示設定を呼び出す
          </button>
          <button type="button" className="btn btn-quiet" onClick={onReset}>
            初期状態に戻す
          </button>
        </div>
      </div>
      {dialog === 'save' && (
        <SaveDialog title="表示設定を保存" path={path} body={{ layout }} itemsOf={itemsOf} onClose={() => setDialog(undefined)} />
      )}
      {dialog === 'load' && (
        <LoadDialog
          title="表示設定を呼び出す"
          path={path}
          itemsOf={itemsOf}
          onClose={() => setDialog(undefined)}
          onSelect={(item) => {
            onChange(item.layout);
            setDialog(undefined);
          }}
        />
      )}
    </>
  );
}
