/** 組み込みのアイコン。24×24 の線画。名前はサーバーの BuiltinIcons と同じにする。 */
export const BUILTIN_ICONS: Record<string, { label: string; path: string }> = {
  folder: { label: 'フォルダー', path: 'M3 6a1 1 0 0 1 1-1h5l2 3h9a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z' },
  list: { label: '一覧', path: 'M9 6h12M9 12h12M9 18h12M4 6h.01M4 12h.01M4 18h.01' },
  cart: { label: 'カート', path: 'M2 4h3l2.6 11.5h10.8L21 8H6M9 20h.01M17 20h.01' },
  truck: { label: 'トラック', path: 'M2 6h12v10H2zM14 10h4l4 3.5V16h-8M6 16a2 2 0 1 0 0 4 2 2 0 0 0 0-4M18 16a2 2 0 1 0 0 4 2 2 0 0 0 0-4' },
  factory: { label: '工場', path: 'M3 21V10l6 4v-4l6 4V4h5v17zM8 17.5h.01M12 17.5h.01M16 17.5h.01' },
  box: { label: '箱', path: 'M12 3l8.5 4.5v9L12 21l-8.5-4.5v-9zM3.5 7.5L12 12l8.5-4.5M12 12v9' },
  users: { label: '複数の人', path: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7M2.5 20a6.5 6.5 0 0 1 13 0M16 4.3a3.5 3.5 0 0 1 0 6.4M18 14.3a6.5 6.5 0 0 1 3.5 5.7' },
  user: { label: '人', path: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8M4.5 21a7.5 7.5 0 0 1 15 0' },
  building: { label: '建物', path: 'M5 21V3h14v18M3 21h18M9 7h.01M12 7h.01M15 7h.01M9 11h.01M12 11h.01M15 11h.01M10 21v-5h4v5' },
  calendar: { label: 'カレンダー', path: 'M4 5h16v16H4zM4 10h16M8 3v4M16 3v4M8 14h.01M12 14h.01M16 14h.01M8 17.5h.01M12 17.5h.01' },
  clock: { label: '時計', path: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18M12 7v5l3.5 2' },
  chart: { label: 'グラフ', path: 'M4 3v18h17M8 17v-5M12.5 17V7M17 17v-8' },
  table: { label: '表', path: 'M3 4h18v16H3zM3 9.5h18M3 14.7h18M9 9.5V20' },
  document: { label: '文書', path: 'M6 3h8l5 5v13H6zM14 3v5h5M9 13h7M9 17h7' },
  clipboard: { label: '記録票', path: 'M8 5H5v16h14V5h-3M8 3h8v4H8zM8.5 14l2.5 2.5 4.5-5' },
  yen: { label: '円', path: 'M5 3l7 9 7-9M12 12v9M7 13h10M7 17h10' },
  tag: { label: '札', path: 'M3 3h8.5l9.5 9.5-8.5 8.5L3 11.5zM7.5 7.5h.01' },
  search: { label: '虫めがね', path: 'M10.5 17a6.5 6.5 0 1 0 0-13 6.5 6.5 0 0 0 0 13M15.3 15.3L21 21' },
  settings: { label: '調整', path: 'M4 7h9M19 7h1M4 17h1M11 17h9M16 4.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5M8 14.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5' },
  mail: { label: '封筒', path: 'M3 5h18v14H3zM3 6.5l9 7 9-7' },
  globe: { label: '地球', path: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18M3 12h18M12 3c3 2.6 4 5.6 4 9s-1 6.4-4 9c-3-2.6-4-5.6-4-9s1-6.4 4-9' },
  link: { label: 'つなぐ', path: 'M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1 1M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1-1' },
  wrench: { label: '工具', path: 'M20.5 6.5l-3.5 3-2.5-2.5 3-3.5a5.5 5.5 0 0 0-7.3 6.8L3.5 17a2.5 2.5 0 0 0 3.5 3.5l6.7-6.7a5.5 5.5 0 0 0 6.8-7.3' },
  star: { label: '星', path: 'M12 3l2.8 5.8 6.2.9-4.5 4.4 1.1 6.3L12 17.4l-5.6 3 1.1-6.3L3 9.7l6.2-.9z' },
};

/** @param id "builtin:folder" か "asset:…" */
export function MenuIcon({ id }: { id: string }) {
  if (id.startsWith('asset:')) {
    return <img className="menu-icon" src={`api/icons/${id.slice('asset:'.length)}`} alt="" />;
  }
  const name = id.replace(/^builtin:/, '');
  return (
    <svg className="menu-icon" data-icon={name} viewBox="0 0 24 24" aria-hidden="true">
      <path d={(BUILTIN_ICONS[name] ?? BUILTIN_ICONS.folder!).path} />
    </svg>
  );
}
