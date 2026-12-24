import { useEffect, type ReactNode } from 'react';
import { Link } from 'react-router';
import { MenuIcon } from '../features/menu/icons';
import { useSession } from './SessionProvider';

export interface Crumb {
  label: string;
  /** 省略すると、リンクにせず現在の画面として表示する。 */
  to?: string;
}

interface LayoutProps {
  screenName: string;
  crumbs: Crumb[];
  children: ReactNode;
}

/** 全画面に共通の枠。ヘッダ、パンくず、フッタは固定し、メインだけが伸縮する。 */
export function Layout({ screenName, crumbs, children }: LayoutProps) {
  const session = useSession();

  useEffect(() => {
    document.title = `${screenName}|${session.systemName}`;
  }, [screenName, session.systemName]);

  return (
    <div className="app">
      <header className="app-header">
        {session.iconId && <MenuIcon id={session.iconId} />}
        <h1>
          {session.systemName} - {screenName}
        </h1>
        {session.showConfidential && <strong className="confidential">{session.confidentialText}</strong>}
      </header>
      <nav className="crumbs" aria-label="現在の場所">
        <ol>
          {crumbs.map(({ label, to }, index) => (
            <li key={index}>{to ? <Link to={to}>{label}</Link> : <span aria-current="page">{label}</span>}</li>
          ))}
        </ol>
      </nav>
      <main className="app-main">{children}</main>
      <footer className="app-footer">
        <dl>
          <UserInfo label="ユーザー ID" value={session.userId} />
          <UserInfo label="表示名" value={session.displayName} />
          <UserInfo label="所属名" value={session.department || '未設定'} />
        </dl>
      </footer>
    </div>
  );
}

function UserInfo({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd title={value}>{value}</dd>
    </div>
  );
}
