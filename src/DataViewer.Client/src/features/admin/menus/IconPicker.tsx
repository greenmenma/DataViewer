import { useQueryClient } from '@tanstack/react-query';
import { useContext, useId, type ReactNode } from 'react';
import { apiSend } from '../../../api/client';
import { FieldErrorsContext } from '../../../ui/Field';
import { BUILTIN_ICONS, MenuIcon } from '../../menu/icons';
import { useAdminQuery } from '../shared/api';
import { useRemove } from '../shared/useRemove';

interface IconPickerProps {
  value: string;
  onChange: (iconId: string) => void;
  onError: (error: unknown) => void;
  /** 「なし」を選べるようにするときの、その説明。選ぶと空になる。 */
  noneLabel?: string;
}

/** 組み込みのアイコンと、登録した画像から選ぶ。 */
export function IconPicker({ value, onChange, onError, noneLabel }: IconPickerProps) {
  const name = useId();
  const { errors } = useContext(FieldErrorsContext);
  const queryClient = useQueryClient();
  const remove = useRemove();
  const { data: assets = [] } = useAdminQuery<{ id: string; name: string }[]>('icons');
  const chosen = assets.find((x) => `asset:${x.id}` === value);

  const upload = async (input: HTMLInputElement) => {
    const file = input.files?.[0];
    if (!file) {
      return;
    }
    const body = new FormData();
    body.append('file', file);
    try {
      const { id } = await apiSend<{ id: string }>('POST', 'api/admin/icons', body);
      await queryClient.invalidateQueries({ queryKey: ['admin', 'icons'] });
      onChange(`asset:${id}`);
    } catch (error) {
      onError(error);
    } finally {
      // 同じファイルをもう一度選べるようにする
      input.value = '';
    }
  };

  const choice = (id: string, label: string, icon: ReactNode) => (
    <label key={id} className="icon-choice" title={label}>
      <input type="radio" name={name} aria-label={label} checked={value === id} onChange={() => onChange(id)} />
      {icon}
    </label>
  );

  return (
    <fieldset className="field" data-field="iconId">
      <legend className="visually-hidden">アイコン</legend>
      <div className="field-label" aria-hidden="true">
        アイコン
      </div>
      <div className="field-body">
        <div className="icon-choices">
          {noneLabel && choice('', noneLabel, <span className="icon-none">なし</span>)}
          {Object.entries(BUILTIN_ICONS).map(([key, { label }]) =>
            choice(`builtin:${key}`, label, <MenuIcon id={`builtin:${key}`} />),
          )}
          {assets.map((x) => choice(`asset:${x.id}`, x.name, <MenuIcon id={`asset:${x.id}`} />))}
        </div>
        {errors.iconId && <p className="field-error">{errors.iconId}</p>}
        <div className="field-inline">
          <label className="btn file-button">
            画像を登録
            <input type="file" accept=".png,.svg,image/png,image/svg+xml" onChange={(e) => void upload(e.target)} />
          </label>
          {chosen && (
            <button
              type="button"
              className="btn"
              onClick={() =>
                void remove({
                  path: `api/admin/icons/${chosen.id}`,
                  name: chosen.name,
                  note: <p>画像は元に戻せません。必要なときは、もう一度登録してください。</p>,
                  onRemoved: () => onChange(noneLabel ? '' : 'builtin:folder'),
                })
              }
            >
              この画像を削除
            </button>
          )}
          <span className="field-hint">PNG か SVG、256KB まで</span>
        </div>
      </div>
    </fieldset>
  );
}
