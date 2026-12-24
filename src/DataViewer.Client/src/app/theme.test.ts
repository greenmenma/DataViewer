import { contrastRatio } from '../features/menu/contrast';
import { readableBase } from './theme';
import { faviconOf } from './useBranding';

it('濃い色はそのまま使い、明るい色は白い文字が読める濃さにする', () => {
  expect(readableBase('#2f7d5b')).toBe('#2f7d5b');
  for (const color of ['#ffff00', '#ffffff', '#ff8800', '#7fd4ff']) {
    expect(contrastRatio(readableBase(color), '#ffffff')).toBeGreaterThanOrEqual(4.5);
  }
  expect(readableBase('red;}')).toBe('#2f7d5b');
});

it('組み込みのアイコンは、ベースの色の絵にしてウインドウに出す', () => {
  expect(decodeURIComponent(faviconOf('builtin:home', '#1f4e8c'))).toContain('fill="#1f4e8c"');
  expect(faviconOf('asset:i1', '#1f4e8c')).toBe('api/icons/i1');
  expect(faviconOf('', '#1f4e8c')).toBe('./favicon.svg');
});
