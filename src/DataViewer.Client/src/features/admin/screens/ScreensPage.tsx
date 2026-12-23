import { useMemo, useState } from 'react';
import { Link, Navigate, useNavigate, useParams } from 'react-router';
import { apiSend } from '../../../api/client';
import type { FieldErrors } from '../../../ui/Field';
import { Loaded } from '../../../ui/Loaded';
import { Tabs } from '../../../ui/Tabs';
import { useAdminQuery } from '../shared/api';
import { EmptyItems, ItemList } from '../shared/ItemList';
import { SettingsForm } from '../shared/SettingsForm';
import { useRemove } from '../shared/useRemove';
import { useVersionedForm, type Versioned } from '../shared/useVersionedForm';
import { ColumnsTab } from './ColumnsTab';
import { EditTab } from './EditTab';
import { ListTab } from './ListTab';
import { RestrictionsTab } from './RestrictionsTab';
import { newScreen, SCREEN_DEFAULTS, type ScreenConfig, type ScreenDefaults, type ScreenItem } from './screenTypes';
import { SourceTab } from './SourceTab';

const BASE = '/admin/screens';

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
      return 'list';
    case 'restrictions':
      return 'restrictions';
    case 'edit':
      return 'edit';
    default:
      return undefined;
  }
}

export function ScreensPage() {
  const { id } = useParams();
  const isNew = id === 'new';
  // 新しい画面の既定は、システムの設定で決める（読めなければ元からの既定で始める）
  const system = useAdminQuery<Versioned<ScreenDefaults>>('settings/system', isNew);
  const isWaiting = isNew && system.isPending;
  const defaults = system.data?.value;
  const created = useMemo<ScreenItem>(
    () => ({ id: '', version: 0, value: newScreen({ ...SCREEN_DEFAULTS, ...defaults }) }),
    [defaults],
  );
  return (
    <Loaded query={useAdminQuery<ScreenItem[]>('screens')}>
      {(items) => {
        if (isWaiting) {
          return null;
        }
        const selected = isNew ? created : items.find((x) => x.id === id);
        if (!selected && items[0]) {
          return <Navigate to={`${BASE}/${items[0].id}`} replace />;
        }
        return (
          <div className="split-page">
            <ItemList
              label="検索画面の一覧"
              base={BASE}
              addLabel="検索画面を追加"
              items={items.map((x) => ({ id: x.id, name: x.value.name, note: x.value.path }))}
            />
            {selected ? (
              <Editor key={selected.id} item={selected} />
            ) : (
              <EmptyItems
                title="検索画面がまだありません"
                body="先に「接続」を追加してから、「検索画面を追加」で表やビューを選ぶか SQL を書くと、条件で探せる一覧の画面ができます。"
              />
            )}
          </div>
        );
      }}
    </Loaded>
  );
}

function Editor({ item }: { item: ScreenItem }) {
  const navigate = useNavigate();
  const remove = useRemove();
  const form = useVersionedForm<ScreenConfig>({
    source: item,
    isNew: !item.id,
    save: (value, version, isConfirmed) => {
      const query = isConfirmed ? '?unchecked=true' : '';
      return item.id
        ? apiSend<ScreenItem>('PUT', `api/admin/screens/${item.id}${query}`, { value, version })
        : apiSend<ScreenItem>('POST', `api/admin/screens${query}`, { value });
    },
    onSaved: ({ id }) => {
      if (!item.id) {
        void navigate(`${BASE}/${id}`);
      }
    },
  });
  const { value, change, errors } = form;
  const [tab, setTab] = useErrorTab(errors);

  return (
    <SettingsForm
      form={form}
      title={item.id ? item.value.name : '新しい検索画面'}
      actions={
        item.id && (
          <>
            <Link to={item.value.path} className="btn">
              画面を開く
            </Link>
            <Link to={`/admin/permissions/Screen:${item.id}`} className="btn">
              権限
            </Link>
            <button
              type="button"
              className="btn"
              onClick={() =>
                void remove({
                  path: `api/admin/screens/${item.id}?version=${item.version}`,
                  name: item.value.name,
                  note: <p>この検索画面の権限の設定も一緒に消えます。</p>,
                  onRemoved: () => void navigate(BASE),
                })
              }
            >
              削除
            </button>
          </>
        )
      }
    >
      <Tabs
        label="検索画面の設定"
        selected={tab}
        onSelect={setTab}
        items={[
          { key: 'source', name: '検索の定義', content: <SourceTab value={value} change={change} onError={form.fail} /> },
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
