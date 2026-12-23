import type { ReactElement } from 'react';
import { Navigate, NavLink, Route, Routes, useLocation } from 'react-router';
import { Layout } from '../../app/Layout';
import '../../styles/admin.css';
import { AccessPage } from './access/AccessPage';
import { AuthenticationPage } from './authentication/AuthenticationPage';
import { ConnectionsPage } from './connections/ConnectionsPage';
import { GroupsPage } from './groups/GroupsPage';
import { HistoryPage } from './history/HistoryPage';
import { MenusPage } from './menus/MenusPage';
import { PermissionCheckPage } from './permission-check/PermissionCheckPage';
import { PermissionsPage } from './permissions/PermissionsPage';
import { ScreensPage } from './screens/ScreensPage';
import { SystemPage } from './system/SystemPage';
import { TransferPage } from './transfer/TransferPage';
import { UserSourcePage } from './user-source/UserSourcePage';

const SECTIONS: { path: string; name: string; element: ReactElement; hasItems?: boolean }[] = [
  { path: 'system', name: 'システム', element: <SystemPage /> },
  { path: 'connections', name: '接続', element: <ConnectionsPage />, hasItems: true },
  { path: 'menus', name: 'メニュー', element: <MenusPage />, hasItems: true },
  { path: 'screens', name: '検索画面', element: <ScreensPage />, hasItems: true },
  { path: 'user-source', name: 'ユーザー情報', element: <UserSourcePage /> },
  { path: 'groups', name: 'グループ', element: <GroupsPage />, hasItems: true },
  { path: 'access', name: '利用許可', element: <AccessPage /> },
  { path: 'permissions', name: '権限の割り当て', element: <PermissionsPage />, hasItems: true },
  { path: 'permission-check', name: '権限の確認', element: <PermissionCheckPage /> },
  { path: 'authentication', name: '認証', element: <AuthenticationPage /> },
  { path: 'transfer', name: '移行・バックアップ', element: <TransferPage /> },
  { path: 'history', name: '履歴と記録', element: <HistoryPage /> },
];

/** 設定画面。左に項目の一覧、右に内容を置く。 */
export default function AdminLayout() {
  const section = SECTIONS.find((x) => x.path === useLocation().pathname.split('/')[2]) ?? SECTIONS[0]!;
  return (
    <Layout screenName={section.name} crumbs={[{ label: 'ホーム', to: '/' }, { label: '設定' }, { label: section.name }]}>
      <div className="admin">
        <nav aria-label="設定">
          <ul>
            {SECTIONS.map(({ path, name }) => (
              <li key={path}>
                <NavLink to={`/admin/${path}`}>{name}</NavLink>
              </li>
            ))}
          </ul>
        </nav>
        <div className="admin-body">
          <Routes>
            {SECTIONS.flatMap(({ path, element, hasItems }) => [
              <Route key={path} path={path} element={element} />,
              hasItems && <Route key={`${path}/item`} path={`${path}/:id`} element={element} />,
            ])}
            <Route path="*" element={<Navigate to="/admin/system" replace />} />
          </Routes>
        </div>
      </div>
    </Layout>
  );
}
