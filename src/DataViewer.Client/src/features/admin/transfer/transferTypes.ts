import type { FieldError } from '../../../api/client';

export interface ImportSummary {
  type: string;
  added: number;
  changed: number;
  deleted: number;
  unchanged: number;
}

export interface ImportNote {
  /** review：手直しが必要、unsupported：移行できない */
  level: 'review' | 'unsupported';
  target: string;
  message: string;
}

/** 取り込みの確認の結果。 */
export interface ImportPreview {
  /** 確認したときの設定の番号。反映のときに送り返す。 */
  baseRevision: number;
  summary: ImportSummary[];
  icons: number;
  /** ファイルに含まれていなければ null（今のものを変えない）。 */
  userViews: number | null;
  notes: ImportNote[];
  errors: FieldError[];
  canApply: boolean;
}

export interface BackupEntry {
  name: string;
  createdAt: string;
  sizeBytes: number;
}

export interface Backups {
  /** 開発環境だけ、すべての設定を消せる。 */
  canResetAll: boolean;
  enabled: boolean;
  generations: number;
  provider: 'sqlite' | 'sqlServer';
  items: BackupEntry[];
}

export const IMPORT_FORMATS = [
  { value: 'json', label: 'このシステムの設定（JSON）', accept: '.json', disabled: false },
  // 変換は旧システムの XML の実物を確かめてから作る
  { value: 'xml', label: '旧システムの設定（XML・準備中）', accept: '.xml', disabled: true },
] as const;
