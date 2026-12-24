import { useLayoutEffect } from 'react';
import { BUILTIN_ICONS } from '../features/menu/icons';
import { readableBase } from './theme';

const DEFAULT_ICON = './favicon.svg';

/** ウインドウ（ブラウザーのタブ）に出すアイコンの場所。 @param iconId 選んでいなければ空 */
export function faviconOf(iconId: string, baseColor: string): string {
  if (iconId.startsWith('asset:')) {
    return `api/icons/${iconId.slice('asset:'.length)}`;
  }
  const path = BUILTIN_ICONS[iconId.replace(/^builtin:/, '')]?.path;
  if (!path) {
    return DEFAULT_ICON;
  }
  // 明るいタブでも暗いタブでも見えるように、ベースの色の上に白い線で描く
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="6" fill="${readableBase(baseColor)}"/><path transform="translate(4 4)" d="${path}" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
  return `data:image/svg+xml,${encodeURIComponent(svg)}`;
}

/** 「設定」で決めたアイコンとベースの色を、ウインドウと画面全体に反映する。 */
export function useBranding(branding: { iconId: string; baseColor: string } | undefined) {
  const { iconId, baseColor } = branding ?? {};
  useLayoutEffect(() => {
    if (iconId === undefined || baseColor === undefined) {
      return;
    }
    document.documentElement.style.setProperty('--base', readableBase(baseColor));
    let link = document.querySelector<HTMLLinkElement>('link[rel="icon"]');
    if (!link) {
      link = document.createElement('link');
      link.rel = 'icon';
      document.head.append(link);
    }
    link.setAttribute('href', faviconOf(iconId, baseColor));
  }, [iconId, baseColor]);
}
