import { useQueryClient } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { Navigate, NavLink, useNavigate, useParams, useSearchParams } from 'react-router';
import { DEFAULT_BASE_COLOR } from '../../../app/theme';
import { useSession } from '../../../app/SessionProvider';
import { ApiError, apiSend } from '../../../api/client';
import { useFeedback } from '../../../ui/Feedback';
import { Loaded } from '../../../ui/Loaded';
import { OverallEditor } from '../permissions/OverallEditor';
import { PermissionEditor } from '../permissions/PermissionEditor';
import { NewScreenEditor, ScreenEditor } from '../screens/ScreenEditor';
import type { ScreenItem } from '../screens/screenTypes';
import { useAdminQuery } from '../shared/api';
import { DirtyContext } from '../shared/useVersionedForm';
import { MenuEditor } from './MenuEditor';
import { MenuTree } from './MenuTree';
import { flatten, type MenuConfig, type MenuItem, type MenuPosition } from './hierarchy';
import { findNode, NEW_KINDS, nodePath, OVERALL, pathOfParent, placeOf, unplacedId, type NewKind, type TreeNode } from './nodes';

const ICONS: Record<NewKind, string> = { page: 'builtin:folder', screen: 'builtin:table', url: 'builtin:link', link: 'builtin:table' };

function createMenu(kind: NewKind, parent: MenuItem | undefined, baseColor: string): MenuItem {
  return {
    id: '',
    version: 0,
    value: {
      parentId: parent?.id ?? null,
      sortOrder: 0,
      name: '',
      description: '',
      backColor: parent?.value.backColor ?? baseColor,
      foreColor: parent?.value.foreColor ?? '#ffffff',
      iconId: ICONS[kind],
      linkType: kind === 'link' ? 'screen' : (kind as MenuConfig['linkType']),
      target: kind === 'page' ? `${parent?.value.target ?? ''}/` : kind === 'url' ? 'https://' : '',
    },
  };
}

/** メニューのツリー。フォルダー、検索画面、権限を、ここでまとめて設定する。 */
export function MenusPage() {
  const menus = useAdminQuery<MenuItem[]>('menus');
  const screens = useAdminQuery<ScreenItem[]>('screens');
  return (
    <Loaded query={menus}>
      {/* 検索画面を読めないまま出すと、一緒に消える定義を知らせずに削除できてしまう */}
      {(items) => <Loaded query={screens}>{(list) => <Content items={items} screens={list} />}</Loaded>}
    </Loaded>
  );
}

interface ContentProps {
  items: MenuItem[];
  screens: ScreenItem[];
}

function Content({ items, screens }: ContentProps) {
  const { id, section } = useParams();
  const [search] = useSearchParams();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { confirm } = useFeedback();
  const { baseColor = DEFAULT_BASE_COLOR } = useSession();
  const { data: configured = [] } = useAdminQuery<string[]>('permissions');
  const [isDirty, setIsDirty] = useState(false);
  const [isMoving, setIsMoving] = useState(false);

  const isNew = id === 'new';
  const node = isNew ? undefined : findNode(items, screens, id);
  if (!isNew && !node) {
    const first = flatten(items)[0]?.id ?? (screens[0] && unplacedId(screens[0].id)) ?? OVERALL;
    return <Navigate to={nodePath(first)} replace />;
  }
  // 置いてある検索画面は、ツリーの中の場所を開く
  if (node?.kind === 'menu' && node.item.id !== id) {
    return <Navigate to={nodePath(node.item.id, section)} replace />;
  }

  const parent = items.find((x) => x.id === search.get('parent') && x.value.linkType === 'page');
  const kind = NEW_KINDS.find((x) => x.kind === search.get('kind'))?.kind ?? 'page';

  const move = async (item: MenuItem, position: MenuPosition) => {
    setIsMoving(true);
    try {
      await apiSend('PUT', `api/admin/menus/${item.id}/position`, { ...position, version: item.version });
    } catch (error) {
      await confirm({
        title: '移動できませんでした',
        body: <p>{error instanceof Error ? error.message : ''} 最新の内容を読み込みます。</p>,
      });
    } finally {
      await queryClient.invalidateQueries();
      setIsMoving(false);
    }
  };

  return (
    <div className="split-page menu-page">
      <MenuTree
        items={items}
        screens={screens}
        // 追加している間も、どこに加わるかを示す
        selected={node ?? (parent && { kind: 'menu', item: parent })}
        configured={configured}
        canChange={!isDirty && !isMoving && !isNew}
        onMove={(item, position) => void move(item, position)}
        onRemoved={(parentId) => void navigate(nodePath(parentId ?? OVERALL))}
      />
      <DirtyContext value={setIsDirty}>
        {node ? (
          <NodeDetail key={id} node={node} items={items} section={section} />
        ) : kind === 'screen' ? (
          <NewScreenEditor key={`screen:${parent?.id}`} parent={parent} />
        ) : (
          <MenuEditor
            key={`${kind}:${parent?.id}`}
            item={createMenu(kind, parent, baseColor)}
            parentPath={parent?.value.target ?? ''}
            parentName={parent?.value.name}
          />
        )}
      </DirtyContext>
    </div>
  );
}

interface Section {
  key: string;
  name: string;
  content: ReactNode;
}

/** 選んだ項目の設定。区分ごとに保存する。 */
function NodeDetail({ node, items, section }: { node: TreeNode; items: MenuItem[]; section?: string }) {
  if (node.kind === 'overall') {
    return <OverallEditor />;
  }
  const { id, sections } = node.kind === 'menu' ? sectionsOf(node.item, node.screen, items) : unplacedSectionsOf(node.screen);
  const selected = sections.find((x) => x.key === section) ?? sections[0]!;
  if (section && section !== selected.key) {
    return <Navigate to={nodePath(id)} replace />;
  }
  return (
    <div className="menu-detail">
      <nav className="tabs tab-list" aria-label="設定の区分">
        {sections.map((x, i) => (
          <NavLink key={x.key} end to={nodePath(id, i === 0 ? undefined : x.key)}>
            {x.name}
          </NavLink>
        ))}
      </nav>
      {selected.content}
    </div>
  );
}

function sectionsOf(item: MenuItem, screen: ScreenItem | undefined, items: MenuItem[]): { id: string; sections: Section[] } {
  const { name, linkType, parentId } = item.value;
  const editor = <MenuEditor key={item.id} item={item} parentPath={pathOfParent(items, parentId)} hasChildren={flatten(items, item.id).length > 0} />;
  if (linkType !== 'screen') {
    return {
      id: item.id,
      sections: [
        { key: 'settings', name: linkType === 'page' ? 'フォルダー' : '外部の URL', content: editor },
        {
          key: 'permissions',
          name: '権限',
          content: <PermissionEditor key={item.id} resource={`Menu:${item.id}`} name={name} isLink={linkType === 'url'} />,
        },
      ],
    };
  }
  const button = { key: 'button', name: 'ボタンの見た目', content: editor };
  if (!screen) {
    return { id: item.id, sections: [button] };
  }
  // 何か所からも開ける画面の URL は、最初に置いた場所で決まる
  const place = placeOf(items, screen.id);
  return {
    id: item.id,
    sections: [
      {
        key: 'screen',
        name: '検索画面',
        content: <ScreenEditor key={screen.id} item={screen} parentPath={pathOfParent(items, place?.value.parentId)} />,
      },
      button,
      { key: 'permissions', name: '権限', content: <PermissionEditor key={screen.id} resource={`Screen:${screen.id}`} name={screen.value.name} /> },
    ],
  };
}

function unplacedSectionsOf(screen: ScreenItem): { id: string; sections: Section[] } {
  return {
    id: unplacedId(screen.id),
    sections: [
      {
        key: 'screen',
        name: '検索画面',
        content: <ScreenEditor key={screen.id} item={screen} parentPath="" actions={<PlaceButton screen={screen} />} />,
      },
      { key: 'permissions', name: '権限', content: <PermissionEditor key={screen.id} resource={`Screen:${screen.id}`} name={screen.value.name} /> },
    ],
  };
}

/** メニューにない検索画面を、最上位に置く。フォルダーへは、置いた後にツリーで動かす。 */
function PlaceButton({ screen }: { screen: ScreenItem }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { toast, confirm } = useFeedback();
  const { baseColor = DEFAULT_BASE_COLOR } = useSession();
  const [isPlacing, setIsPlacing] = useState(false);
  const place = async () => {
    setIsPlacing(true);
    try {
      const { value } = createMenu('link', undefined, baseColor);
      const { id } = await apiSend<MenuItem>('POST', 'api/admin/menus', { value: { ...value, name: screen.value.name, target: screen.id } });
      await queryClient.invalidateQueries();
      toast('メニューの最上位に置きました');
      void navigate(nodePath(id));
    } catch (error) {
      if (!(error instanceof ApiError)) throw error;
      await confirm({ title: 'メニューに置けませんでした', body: <p>{error.errors[0]?.message ?? error.message}</p> });
    } finally {
      setIsPlacing(false);
    }
  };
  return (
    <button type="button" className="btn" disabled={isPlacing} onClick={() => void place()}>
      メニューに置く
    </button>
  );
}
