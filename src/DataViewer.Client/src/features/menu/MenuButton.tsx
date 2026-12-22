import type { CSSProperties } from 'react';
import { Link } from 'react-router';
import { MenuIcon } from './icons';

export interface MenuLook {
  name: string;
  description: string;
  backColor: string;
  foreColor: string;
  iconId: string;
  /** page は下位メニューのページ、screen は検索画面、url は外部の URL。 */
  linkType: 'page' | 'screen' | 'url';
}

const styleOf = ({ backColor, foreColor }: MenuLook): CSSProperties => ({ backgroundColor: backColor, color: foreColor });

/** @param id 検索画面へ進むときに、どのメニューからかをパンくずに使う。 */
export function MenuButton({ target, id, ...look }: MenuLook & { target: string; id?: string }) {
  const props = { className: 'menu-button', style: styleOf(look) };
  return look.linkType === 'url' ? (
    <a href={target} target="_blank" rel="noopener noreferrer" {...props}>
      <Face {...look} />
    </a>
  ) : (
    <Link to={target} state={look.linkType === 'screen' ? { menu: id } : undefined} {...props}>
      <Face {...look} />
    </Link>
  );
}

/** 設定画面で使う、押せない見本。 */
export function MenuSample(look: MenuLook) {
  return (
    <div className="menu-button" style={styleOf(look)}>
      <Face {...look} />
    </div>
  );
}

function Face({ name, description, iconId, linkType }: MenuLook) {
  return (
    <>
      <MenuIcon id={iconId} />
      <span className="menu-text">
        <b title={name}>{name}</b>
        {description && <small title={description}>{description}</small>}
      </span>
      {linkType === 'url' && (
        <>
          <svg className="menu-external" viewBox="0 0 24 24" aria-hidden="true">
            <path d="M14 4h6v6M20 4l-9 9M18 14v6H4V6h6" />
          </svg>
          <span className="visually-hidden">（別のタブで開きます）</span>
        </>
      )}
    </>
  );
}
