import { useNavigate } from 'react-router';
import { apiSend } from '../../../api/client';
import { Field } from '../../../ui/Field';
import { contrastRatio } from '../../menu/contrast';
import { MenuSample } from '../../menu/MenuButton';
import type { ScreenItem } from '../screens/screenTypes';
import { useAdminQuery } from '../shared/api';
import { PathInput } from '../shared/PathInput';
import { SettingsForm } from '../shared/SettingsForm';
import { useVersionedForm } from '../shared/useVersionedForm';
import { IconPicker } from './IconPicker';
import type { MenuConfig, MenuItem } from './hierarchy';
import { nodePath } from './nodes';

const MIN_CONTRAST = 4.5;

const NEW_TITLES: Record<MenuConfig['linkType'], string> = {
  page: '新しいフォルダー',
  screen: '既存の検索画面を開くボタン',
  url: '新しい外部の URL',
};

interface MenuEditorProps {
  item: MenuItem;
  /** 親の URL。最上位なら空。 */
  parentPath: string;
  /** 新しく作るときの、親の名前。 */
  parentName?: string;
  hasChildren?: boolean;
}

/** フォルダー、外部の URL、検索画面を開くボタンの設定。 */
export function MenuEditor({ item, parentPath, parentName, hasChildren = false }: MenuEditorProps) {
  const navigate = useNavigate();
  const form = useVersionedForm<MenuConfig>({
    source: item,
    isNew: !item.id,
    save: (value, version) =>
      item.id
        ? apiSend<MenuItem>('PUT', `api/admin/menus/${item.id}`, { value, version })
        : apiSend<MenuItem>('POST', 'api/admin/menus', { value }),
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(nodePath(id!));
      }
    },
  });
  const { value, change } = form;
  const { data: screens = [] } = useAdminQuery<ScreenItem[]>('screens');

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : `${NEW_TITLES[value.linkType]}${parentName ? `（「${parentName}」の下）` : ''}`}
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
      {value.linkType === 'screen' && !item.id && (
        <Field name="target" label="検索画面" required hint={screens.length === 0 ? '検索画面がまだありません。先に「＋ 検索画面」で追加してください。' : undefined}>
          <select
            className="input"
            value={value.target}
            onChange={(e) => {
              const target = e.target.value;
              // 名前を入れていなければ、検索画面の名前を使う
              const nameOf = (id: string) => screens.find((x) => x.id === id)?.value.name ?? '';
              change({ target, ...((!value.name || value.name === nameOf(value.target)) && { name: nameOf(target) }) });
            }}
          >
            <option value="">選んでください</option>
            {screens.map((x) => (
              <option key={x.id} value={x.id}>
                {x.value.name}
              </option>
            ))}
          </select>
        </Field>
      )}
      {value.linkType === 'page' && (
        <Field
          name="target"
          label="URL"
          required
          hint={`${parentPath ? '親の部分は、親のフォルダーで変えます。' : ''}日本語も使えます。${hasChildren ? '変えると、下にあるフォルダーと検索画面の URL も一緒に変わります。' : ''}`}
        >
          <PathInput value={value.target} parentPath={parentPath} onChange={(target) => change({ target })} />
        </Field>
      )}
      {value.linkType === 'url' && (
        <Field name="target" label="URL" required hint="別のタブで開きます。">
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
