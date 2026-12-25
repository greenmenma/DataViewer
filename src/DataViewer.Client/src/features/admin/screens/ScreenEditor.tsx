import { useMemo, useState, type ReactNode } from 'react';
import { Link, useNavigate } from 'react-router';
import { apiSend } from '../../../api/client';
import type { FieldErrors } from '../../../ui/Field';
import { Loading } from '../../../ui/Loading';
import { Tabs } from '../../../ui/Tabs';
import type { MenuItem } from '../menus/hierarchy';
import { nodePath } from '../menus/nodes';
import { useAdminQuery } from '../shared/api';
import { SettingsForm } from '../shared/SettingsForm';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';
import { ColumnsTab } from './ColumnsTab';
import { EditTab } from './EditTab';
import { ListTab } from './ListTab';
import { RestrictionsTab } from './RestrictionsTab';
import { newScreen, SCREEN_DEFAULTS, type ScreenConfig, type ScreenDefaults, type ScreenItem } from './screenTypes';
import { SourceTab } from './SourceTab';

const TABS = ['source', 'columns', 'list', 'restrictions', 'edit'] as const;
type Tab = (typeof TABS)[number];

/** その欄があるタブ。どのタブにもなければ undefined。 */
function tabOf(field: string): Tab | undefined {
  switch (/^\w*/.exec(field)![0]) {
    case 'name':
    case 'path':
    case 'connectionId':
    case 'source':
      return 'source';
    case 'columns':
      return 'columns';
    case 'initialSort':
    case 'paging':
    case 'gantt':
    case 'searchOnOpen':
      return 'list';
    case 'restrictions':
      return 'restrictions';
    case 'edit':
      return 'edit';
    default:
      return undefined;
  }
}

interface NewScreenEditorProps {
  /** 置くフォルダー。最上位なら undefined。 */
  parent: MenuItem | undefined;
}

/** 新しい検索画面。保存すると、メニューを開くボタンも一緒に作る。 */
export function NewScreenEditor({ parent }: NewScreenEditorProps) {
  // 新しい画面の既定は、システムの設定で決める（読めなければ元からの既定で始める）
  const system = useAdminQuery<Versioned<ScreenDefaults>>('settings/system');
  const defaults = system.data?.value;
  const parentPath = parent?.value.target ?? '';
  const created = useMemo<ScreenItem>(
    () => ({ id: '', version: 0, value: { ...newScreen({ ...SCREEN_DEFAULTS, ...defaults }), path: `${parentPath}/` } }),
    [defaults, parentPath],
  );
  return system.isPending ? <Loading /> : <ScreenEditor item={created} parentPath={parentPath} parent={parent} />;
}

interface ScreenEditorProps {
  item: ScreenItem;
  /** 親の URL。最上位か、メニューに置いていなければ空。 */
  parentPath: string;
  /** 新しく作るときの、置くフォルダー。 */
  parent?: MenuItem;
  actions?: ReactNode;
}

/** 検索画面の定義。 */
export function ScreenEditor({ item, parentPath, parent, actions }: ScreenEditorProps) {
  const navigate = useNavigate();
  const form = useVersionedForm<ScreenConfig>({
    source: item,
    isNew: !item.id,
    save: async (value, version, isConfirmed) => {
      if (item.id) {
        return apiSend<ScreenItem>('PUT', `api/admin/screens/${item.id}${isConfirmed ? '?unchecked=true' : ''}`, { value, version });
      }
      const query = new URLSearchParams({ place: 'true', ...(parent && { parentId: parent.id }), ...(isConfirmed && { unchecked: 'true' }) });
      const { menuId, ...saved } = await apiSend<ScreenItem & { menuId: string }>('POST', `api/admin/screens?${query}`, { value });
      // 続きは、メニューに置いたところで編集する
      return { ...saved, id: menuId };
    },
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(nodePath(id!));
      }
    },
  });
  const { value, change, errors } = form;
  const [tab, setTab] = useErrorTab(errors);

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : `新しい検索画面${parent ? `（「${parent.value.name}」の下）` : ''}`}
      actions={
        item.id && (
          <>
            {actions}
            <Link to={item.value.path} className="btn">
              画面を開く
            </Link>
          </>
        )
      }
    >
      <Tabs
        label="検索画面の設定"
        selected={tab}
        onSelect={setTab}
        items={[
          { key: 'source', name: '検索の定義', content: <SourceTab value={value} change={change} parentPath={parentPath} onError={form.fail} /> },
          { key: 'columns', name: '列', content: <ColumnsTab value={value} change={change} /> },
          { key: 'list', name: '一覧とガント', content: <ListTab value={value} change={change} /> },
          { key: 'restrictions', name: '列と行の制限', content: <RestrictionsTab value={value} change={change} /> },
          { key: 'edit', name: '編集', content: <EditTab value={value} change={change} onError={form.fail} /> },
        ].map((x) => ({ ...x, key: x.key as Tab, hasError: Object.keys(errors).some((name) => tabOf(name) === x.key) }))}
      />
    </SettingsForm>
  );
}

/** 開いているタブ。新しい誤りが届いたら、最初の誤りがあるタブへ移る。 */
function useErrorTab(errors: FieldErrors) {
  const [tab, setTab] = useState<Tab>('source');
  const [seen, setSeen] = useState(errors);
  if (errors !== seen) {
    setSeen(errors);
    // 直した誤りが消えただけなら、入力の途中なので動かさない
    const isNew = Object.keys(errors).some((x) => !(x in seen));
    const tabs = Object.keys(errors).map(tabOf);
    const first = TABS.find((x) => tabs.includes(x));
    if (isNew && first) {
      setTab(first);
    }
  }
  return [tab, setTab] as const;
}
