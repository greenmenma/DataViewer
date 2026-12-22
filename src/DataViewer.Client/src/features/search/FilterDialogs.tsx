import { useState } from 'react';
import { useFeedback } from '../../ui/Feedback';
import type { FilterColumn, FilterCondition, FilterGroup } from '../../ui/filter/types';
import { splitFilter } from '../../ui/filter/prepare';
import { MAX_FILE_SIZE, readFilterFile, writeFilterFile } from './filterFile';
import { LoadDialog, SaveDialog } from './SavedDialogs';
import { screenPath, type SavedFilter } from './types';

const itemsOf = (response: unknown) => response as SavedFilter[];

interface Props {
  screen: { id: string; name: string };
  onClose: () => void;
}

export function SaveFilterDialog({ screen, filter, onClose }: Props & { filter: FilterGroup }) {
  const download = (name: string) => {
    const url = URL.createObjectURL(new Blob([writeFilterFile(screen.name, name, filter)], { type: 'application/json' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = `${screen.name}_${name || '検索条件'}.json`.replace(/[\\/:*?"<>|]/g, '_');
    link.click();
    // すぐに消すと、ダウンロードが始まらないブラウザーがある
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  };
  return (
    <SaveDialog
      title="検索条件を保存"
      path={`${screenPath(screen.id)}/filters`}
      body={{ filter }}
      itemsOf={itemsOf}
      onClose={onClose}
      extra={(name) => (
        <div className="dialog-extra">
          <p>ほかの人に渡すときは、ファイルに書き出します。</p>
          <button type="button" className="btn" onClick={() => download(name)}>
            ファイルに書き出す
          </button>
        </div>
      )}
    />
  );
}

export function LoadFilterDialog({
  screen,
  columns,
  onLoad,
  onClose,
}: Props & { columns: FilterColumn[]; onLoad: (filter: FilterGroup) => void }) {
  const { confirm } = useFeedback();
  const [error, setError] = useState<string>();

  const load = async ({ filter, missing }: { filter: FilterGroup; missing: FilterCondition[] }) => {
    if (missing.length > 0) {
      const names = [...new Set(missing.map((x) => columns.find((c) => c.name === x.column)?.label ?? x.column))];
      const isAccepted = await confirm({
        title: '今は使えない条件が含まれています',
        body: (
          <>
            <p>次の項目の条件は、この画面では使えません。</p>
            <ul className="bullets">
              {names.map((x) => (
                <li key={x}>{x}</li>
              ))}
            </ul>
          </>
        ),
        action: '除いて読み込む',
        cancel: 'やめる',
      });
      if (!isAccepted) return;
    }
    onLoad(filter);
    onClose();
  };

  const read = async (file: File) => {
    setError(undefined);
    try {
      if (file.size > MAX_FILE_SIZE) throw new Error('ファイルが大きすぎます。1MB までのファイルを選んでください。');
      await load(readFilterFile(await file.text(), columns));
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'ファイルを読み取れません。');
    }
  };

  return (
    <LoadDialog
      title="検索条件を呼び出す"
      path={`${screenPath(screen.id)}/filters`}
      itemsOf={itemsOf}
      onSelect={(item) => void load(splitFilter(item.filter, columns))}
      onClose={onClose}
      extra={
        <div className="dialog-extra">
          <label className="stacked">
            ファイルから取り込む
            <input
              type="file"
              accept=".json,application/json"
              onChange={(e) => {
                const file = e.target.files?.[0];
                // 直した同じファイルを、もう一度選べるようにする
                e.target.value = '';
                if (file) void read(file);
              }}
            />
          </label>
          {error && (
            <p className="field-error" role="alert">
              {error}
            </p>
          )}
        </div>
      }
    />
  );
}
