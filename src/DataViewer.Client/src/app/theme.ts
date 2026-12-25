import { contrastRatio } from '../features/menu/contrast';

export const DEFAULT_BASE_COLOR = '#2f7d5b';

/** ボタンの白い文字を読める対比。 */
const MIN_CONTRAST = 4.5;

const DARKEN = 0.95;

/** 選んだ色を、白い文字を載せても読める濃さにする。もともと濃ければ変えない。 */
export function readableBase(color: string): string {
  let current = /^#[0-9a-f]{6}$/i.test(color) ? color : DEFAULT_BASE_COLOR;
  while (contrastRatio(current, '#ffffff') < MIN_CONTRAST) {
    const parts = [1, 3, 5].map((i) => Math.floor(parseInt(current.slice(i, i + 2), 16) * DARKEN));
    current = `#${parts.map((x) => x.toString(16).padStart(2, '0')).join('')}`;
  }
  return current;
}
