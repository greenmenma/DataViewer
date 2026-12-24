import type { ReactElement } from 'react';
import { Navigate, NavLink, Route, Routes, useLocation, useParams } from 'react-router';
import { Layout } from '../../app/Layout';
import '../../styles/admin.css';
import { AuthenticationPage } from './authentication/AuthenticationPage';
import { ConnectionsPage } from './connections/ConnectionsPage';
import { GroupsPage } from './groups/GroupsPage';
import { HistoryPage } from './history/HistoryPage';
import { MenusPage } from './menus/MenusPage';
import { nodePath, OVERALL, unplacedId } from './menus/nodes';
import { PermissionCheckPage } from './permission-check/PermissionCheckPage';
import { useAdminQuery } from './shared/api';
import type { Versioned } from './shared/useVersionedForm';
import { SystemPage } from './system/SystemPage';
import { TransferPage } from './transfer/TransferPage';
import { UserSourcePage } from './user-source/UserSourcePage';

const SECTIONS: { path: string; name: string; element: ReactElement; items?: string[] }[] = [
  { path: 'system', name: 'システム', element: <SystemPage /> },
  { path: 'connections', name: '接続', element: <ConnectionsPage />, items: [':id'] },
  { path: 'menus', name: 'メニュー', element: <MenusPage />, items: [':id', ':id/:section'] },
  { path: 'groups', name: 'グループ', element: <GroupsPage />, items: [':id'] },
  { path: 'permission-check', name: '権限の確認', element: <PermissionCheckPage /> },
  { path: 'authentication', name: '認証', element: <AuthenticationPage /> },
  { path: 'transfer', name: '移行・バックアップ', element: <TransferPage /> },
  { path: 'history', name: '履歴と記録', element: <HistoryPage /> },
];

/** 氏名と所属は Active Directory から取るため、前の版で設定した取得元が残っているときだけ出す。 */
const USER_SOURCE = { path: 'user-source', name: 'ユーザー情報', element: <UserSourcePage /> };

/** 設定画面。左に項目の一覧、右に内容を置く。 */
export default function AdminLayout() {
  const { pathname } = useLocation();
  const userSource = useAdminQuery<Versioned<{ items: unknown[] }>>('user-source').data;
  const all = [...SECTIONS, USER_SOURCE];
  const section = all.find((x) => x.path === pathname.split('/')[2]) ?? SECTIONS[0]!;
  const shown = all.filter((x) => x !== USER_SOURCE || x === section || !!userSource?.value.items.length);
  return (
    <Layout screenName={section.name} crumbs={[{ label: 'ホーム', to: '/' }, { label: '設定' }, { label: section.name }]}>
      <div className="admin">
        <nav aria-label="設定">
          <ul>
            {shown.map(({ path, name }) => (
              <li key={path}>
                <NavLink to={`/admin/${path}`}>{name}</NavLink>
              </li>
            ))}
          </ul>
        </nav>
        <div className="admin-body">
          <Routes>
            {SECTIONS.flatMap(({ path, element, items = [] }) =>
              ['', ...items].map((x) => <Route key={`${path}/${x}`} path={`${path}/${x}`} element={element} />),
            )}
            <Route path={USER_SOURCE.path} element={USER_SOURCE.element} />
            {/* 「メニュー」にまとめる前の URL */}
            <Route path="screens" element={<Navigate to="/admin/menus" replace />} />
            <Route path="screens/:id" element={<OldScreen />} />
            <Route path="access" element={<Navigate to={nodePath(OVERALL)} replace />} />
            <Route path="permissions" element={<Navigate to={nodePath(OVERALL)} replace />} />
            <Route path="permissions/:id" element={<OldPermission />} />
            <Route path="*" element={<Navigate to="/admin/system" replace />} />
          </Routes>
        </div>
      </div>
    </Layout>
  );
}

function OldScreen() {
  const { id = '' } = useParams();
  return <Navigate to={id === 'new' ? '/admin/menus/new?kind=screen' : nodePath(unplacedId(id))} replace />;
}

function OldPermission() {
  const [type, id = '*'] = (useParams().id ?? '').split(':');
  const node = type === 'Screen' ? unplacedId(id) : id;
  return <Navigate to={id === '*' ? nodePath(OVERALL) : nodePath(node, 'permissions')} replace />;
}
