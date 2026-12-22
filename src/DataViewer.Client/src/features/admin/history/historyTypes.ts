export interface HistoryEntry {
  id: string;
  type: string;
  name: string;
  version: number;
  action: string;
  changedBy: string;
  changedAt: string;
}

export const TYPES: Record<string, string> = {
  appSetting: 'システム',
  connection: '接続',
  menu: 'メニュー',
  screen: '検索画面',
  userSource: 'ユーザー情報',
  group: 'グループ',
  accessRules: '利用許可',
  permissions: '権限',
};

export const actionOf = ({ action, version }: HistoryEntry) =>
  action === 'delete' ? '削除' : version === 1 ? '追加' : '変更';

const FORMAT = new Intl.DateTimeFormat('ja-JP', { dateStyle: 'medium', timeStyle: 'short' });

export const formatTime = (value: string) => FORMAT.format(new Date(value));
