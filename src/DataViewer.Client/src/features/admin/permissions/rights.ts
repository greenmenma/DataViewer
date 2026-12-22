export const RIGHTS = {
  view: '閲覧',
  edit: '編集',
  insert: '行の追加',
  delete: '行の削除',
  export: '出力',
  print: '印刷',
} as const;

export type Right = keyof typeof RIGHTS;
