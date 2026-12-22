import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Link, useLocation } from 'react-router';
import { ApiError, apiGet } from '../../api/client';
import { Layout } from '../../app/Layout';
import { MessagePage } from '../../app/MessagePage';
import { useSession } from '../../app/SessionProvider';
import { Loaded } from '../../ui/Loaded';
import { Loading } from '../../ui/Loading';
import { MenuButton, type MenuLook } from './MenuButton';

interface Page {
  type: 'menu';
  id: string;
  name: string;
  crumbs: { name: string; path: string }[];
}

type MenuItem = MenuLook & { id: string; target: string };

const ROOT: Page = { type: 'menu', id: 'root', name: 'メニュー', crumbs: [] };

/** 管理者が登録した URL の画面。何を表示するかは、サーバーに問い合わせて決める。 */
export function RegisteredPage() {
  const path = decodePath(useLocation().pathname);
  const isRoot = path === '/';
  const query = useQuery({
    queryKey: ['page', path],
    queryFn: ({ signal }) => apiGet<Page>(`api/routes/resolve?path=${encodeURIComponent(path)}`, signal),
    enabled: !isRoot,
    // 次の画面が決まるまで、今の画面を出しておく
    placeholderData: keepPreviousData,
  });

  if (isRoot) {
    return <MenuPage page={ROOT} />;
  }
  const status = query.error instanceof ApiError ? query.error.status : undefined;
  // 権限の変更や削除で見られなくなったら、前に読み込んだ内容も表示しない
  if (query.data && status !== 403 && status !== 404) {
    return <MenuPage page={query.data} />;
  }
  if (!query.error) {
    return <Loading />;
  }
  switch (status) {
    case 403:
      return <MessagePage kind="forbidden" name="権限がありません" />;
    case 404:
      return <MessagePage kind="notFound" name="ページが見つかりません" />;
    default:
      return (
        <Layout screenName="エラー" crumbs={[{ label: 'ホーム', to: '/' }]}>
          <Loaded query={query}>{() => null}</Loaded>
        </Layout>
      );
  }
}

/** 手で書き換えられた URL は、正しく読めないことがある。 */
function decodePath(pathname: string): string {
  try {
    return decodeURIComponent(pathname);
  } catch {
    return pathname;
  }
}

function MenuPage({ page }: { page: Page }) {
  const query = useQuery({
    queryKey: ['menu', page.id],
    queryFn: ({ signal }) => apiGet<{ items: MenuItem[] }>(`api/menus/${page.id}`, signal),
  });
  const crumbs =
    page === ROOT
      ? [{ label: 'ホーム' }]
      : [
          { label: 'ホーム', to: '/' },
          ...page.crumbs.map(({ name, path }, i) =>
            i === page.crumbs.length - 1 ? { label: name } : { label: name, to: path },
          ),
        ];
  return (
    <Layout screenName={page.name} crumbs={crumbs}>
      <Loaded query={query}>{({ items }) => <Menus items={items} isRoot={page === ROOT} />}</Loaded>
    </Layout>
  );
}

function Menus({ items, isRoot }: { items: MenuItem[]; isRoot: boolean }) {
  const isAdministrator = useSession().isAdministrator;
  const showsSettings = isRoot && isAdministrator;
  return (
    <>
      {items.length === 0 && (
        <section className="empty">
          <h2>表示できるメニューがありません</h2>
          {showsSettings ? (
            <p>
              <Link to="/admin/menus/new">メニューを登録する</Link>と、ここに並びます。
            </p>
          ) : (
            <p>必要なメニューがある場合は、システム管理者に依頼してください。</p>
          )}
        </section>
      )}
      {(items.length > 0 || showsSettings) && (
        <ul className="menus">
          {items.map(({ id, ...item }) => (
            <li key={id}>
              <MenuButton {...item} />
            </li>
          ))}
          {showsSettings && (
            <li>
              <MenuButton
                name="設定"
                description="管理者だけに表示"
                backColor="#17392b"
                foreColor="#ffffff"
                iconId="builtin:settings"
                linkType="page"
                target="/admin/system"
              />
            </li>
          )}
        </ul>
      )}
    </>
  );
}
