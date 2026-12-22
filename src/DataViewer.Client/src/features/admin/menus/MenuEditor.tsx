import { useEffect } from 'react';
import { Link, useNavigate } from 'react-router';
import { apiSend } from '../../../api/client';
import { Field } from '../../../ui/Field';
import { contrastRatio } from '../../menu/contrast';
import { MenuSample } from '../../menu/MenuButton';
import type { ScreenItem } from '../screens/screenTypes';
import { useAdminQuery } from '../shared/api';
import { SettingsForm } from '../shared/SettingsForm';
import { useRemove } from '../shared/useRemove';
import { useVersionedForm } from '../shared/useVersionedForm';
import { IconPicker } from './IconPicker';
import { MENUS, type MenuConfig, type MenuItem } from './hierarchy';

const MIN_CONTRAST = 4.5;

/** 開くものを変えたときの、最初の値。 */
const NEW_TARGETS: Record<MenuConfig['linkType'], string> = { page: '/', screen: '', url: 'https://' };

interface MenuEditorProps {
  item: MenuItem;
  parentName?: string;
  /** 下にあるメニューの数。 */
  descendantCount: number;
  onDirtyChange: (isDirty: boolean) => void;
}

export function MenuEditor({ item, parentName, descendantCount, onDirtyChange }: MenuEditorProps) {
  const navigate = useNavigate();
  const remove = useRemove();
  const form = useVersionedForm<MenuConfig>({
    source: item,
    isNew: !item.id,
    save: (value, version) =>
      item.id
        ? apiSend<MenuItem>('PUT', `api/admin/menus/${item.id}`, { value, version })
        : apiSend<MenuItem>('POST', 'api/admin/menus', { value }),
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(`${MENUS}/${id}`);
      }
    },
  });
  const { value, change, isDirty } = form;
  const { data: screens = [] } = useAdminQuery<ScreenItem[]>('screens');

  useEffect(() => {
    onDirtyChange(isDirty);
    return () => onDirtyChange(false);
  }, [isDirty, onDirtyChange]);

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : parentName ? `「${parentName}」の下に追加` : '新しいメニュー'}
      actions={
        item.id && (
          <>
            {item.value.linkType === 'page' && (
              <Link to={`${MENUS}/new?parent=${item.id}`} className="btn">
                下位に追加
              </Link>
            )}
            <button
              type="button"
              className="btn"
              onClick={() =>
                void remove({
                  path: `api/admin/menus/${item.id}?version=${item.version}`,
                  name: item.value.name,
                  note:
                    descendantCount > 0 ? (
                      <p>
                        下位のメニュー {descendantCount} 個も一緒に消えます。それぞれの権限の設定も消えます。
                      </p>
                    ) : (
                      <p>このメニューの権限の設定も一緒に消えます。</p>
                    ),
                  onRemoved: () => void navigate(MENUS),
                })
              }
            >
              削除
            </button>
          </>
        )
      }
    >
      <figure className="menu-sample" aria-label="見本">
        <MenuSample {...value} name={value.name || '名前'} />
        {contrastRatio(value.backColor, value.foreColor) < MIN_CONTRAST && (
          <p className="notice notice-warn">文字が読みにくい色の組み合わせです。背景色と文字色の明るさの差を広げてください。</p>
        )}
      </figure>
      <Field name="name" label="名前" required>
        <input className="input" maxLength={100} value={value.name} onChange={(e) => change({ name: e.target.value })} />
      </Field>
      <Field name="description" label="説明">
        <input
          className="input input-long"
          maxLength={200}
          value={value.description}
          onChange={(e) => change({ description: e.target.value })}
        />
      </Field>
      <Field name="linkType" label="開くもの">
        <select
          className="input"
          value={value.linkType}
          onChange={(e) => {
            const linkType = e.target.value as MenuConfig['linkType'];
            // 種類が違うと URL の形も違うため、元に戻したときだけ前の URL を使う
            const target = linkType === item.value.linkType ? item.value.target : NEW_TARGETS[linkType];
            change({ linkType, target });
          }}
        >
          <option value="page">下位メニューのページ</option>
          <option value="screen">検索画面</option>
          <option value="url">外部の URL（別のタブで開く）</option>
        </select>
      </Field>
      {value.linkType === 'screen' ? (
        <Field name="target" label="検索画面" required hint={screens.length === 0 ? '先に「検索画面」の設定で画面を追加してください。' : undefined}>
          <select className="input" value={value.target} onChange={(e) => change({ target: e.target.value })}>
            <option value="">選んでください</option>
            {screens.map((x) => (
              <option key={x.id} value={x.id}>
                {x.value.name}
              </option>
            ))}
          </select>
        </Field>
      ) : (
        <Field
          name="target"
          label="URL"
          required
          hint={value.linkType === 'page' ? '「/sales/orders」のように入力します。日本語も使えます。' : undefined}
        >
          <input
            className="input input-long"
            autoComplete="off"
            spellCheck={false}
            value={value.target}
            onChange={(e) => change({ target: e.target.value })}
          />
        </Field>
      )}
      <Field name="backColor" label="背景色">
        <input
          className="input input-color"
          type="color"
          value={value.backColor}
          onChange={(e) => change({ backColor: e.target.value })}
        />
      </Field>
      <Field name="foreColor" label="文字色">
        <input
          className="input input-color"
          type="color"
          value={value.foreColor}
          onChange={(e) => change({ foreColor: e.target.value })}
        />
      </Field>
      <IconPicker value={value.iconId} onChange={(iconId) => change({ iconId })} onError={form.fail} />
    </SettingsForm>
  );
}
