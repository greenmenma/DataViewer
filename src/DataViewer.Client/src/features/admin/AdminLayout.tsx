import type { ReactElement } from 'react';
import { Navigate, NavLink, Route, Routes, useLocation } from 'react-router';
import { Layout } from '../../app/Layout';
import '../../styles/admin.css';
import { ConnectionsPage } from './connections/ConnectionsPage';
import { MenusPage } from './menus/MenusPage';
import { SystemPage } from './system/SystemPage';

const SECTIONS: { path: string; name: string; element: ReactElement; hasItems?: boolean }[] = [
  { path: 'system', name: 'システム', element: <SystemPage /> },
  { path: 'connections', name: '接続', element: <ConnectionsPage />, hasItems: true },
  { path: 'menus', name: 'メニュー', element: <MenusPage />, hasItems: true },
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
