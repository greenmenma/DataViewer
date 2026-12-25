import { useCallback, useRef, useState, useSyncExternalStore } from 'react';
import { ApiError, apiSend } from '../../api/client';
import { EditBuffer, type RowEdit, type RowId } from '../../grid/edit/EditBuffer';
import type { RowSource } from '../../grid/RowSource';
import { useFeedback } from '../../ui/Feedback';
import { screenPath, type SearchScreen } from './types';
import { useLeaveGuard } from './useLeaveGuard';

export type SaveResult = 'saved' | 'conflict' | 'invalid' | 'failed';

export interface ConflictColumn {
  name: string;
  original: string | null;
  current: string | null;
  yours: string | null;
}

/** 保存の応答の 1 行。 */
export interface ChangeRowResult {
  clientId: string;
  outcome: 'saved' | 'conflict' | 'deleted' | 'outOfRange' | 'failed';
  message: string | null;
  conflicts: ConflictColumn[];
  /** 保存した後の、見える列の値。 */
  values: Record<string, string | null> | null;
  /** 版の列で競合したときの、新しい行の印。 */
  rowKey?: string | null;
}

interface ChangeError {
  clientId: string;
  column: string | null;
  message: string;
}

export interface EditTarget {
  id: RowId;
  column: string | null;
  serial: number;
}

export interface EditSession {
  isEditing: boolean;
  isSaving: boolean;
  buffer: EditBuffer;
  /** 保存していない行の数。 */
  size: number;
  /** 保存できなかった理由。 */
  error: string | null;
  /** ほかの人が先に変えていた行。選んでもらう間だけある。 */
  conflicts: ChangeRowResult[] | null;
  /** 一覧で選んで見せる行。 */
  target: EditTarget | undefined;
  /** 一覧で選んでいる行。 */
  selectedId: RowId | undefined;
  /** 行の位置がずれる保存（追加・削除）をした回数。変わったら一覧の選択を外す。 */
  rowsShifted: number;
  setSelectedId: (id: RowId | undefined) => void;
  start(): void;
  save(): Promise<SaveResult>;
  undo(): Promise<void>;
  /** 未保存があれば確かめ、やめたら false。 */
  finish(): Promise<boolean>;
  addRow(): void;
  /** 選んでいる行の、削除の印を付け外しする。 */
  toggleDelete(): void;
  /** 競合した行ごとに選んだ結果を当てはめ、残った変更を保存し直す。 */
  resolveConflicts(choices: Record<RowId, 'theirs' | 'mine'>): Promise<void>;
  closeConflicts(): void;
  /** 再検索の前に確かめる。進めてよければ控えを消して true。 */
  confirmDiscard(action: string): Promise<boolean>;
}

interface Options {
  screen: SearchScreen;
  source: RowSource | null;
  /** 同じ条件で読み直す（件数と合計も）。 */
  refresh: () => void;
  /** 合計だけを計算し直す。 */
  refetchTotals: () => void;
}

export function useEditSession({ screen, source, refresh, refetchTotals }: Options): EditSession {
  const { toast, confirm } = useFeedback();
  const [buffer] = useState(() => new EditBuffer());
  useSyncExternalStore(buffer.subscribe, buffer.getVersion);
  const size = buffer.size;
  const [isEditing, setIsEditing] = useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [conflicts, setConflicts] = useState<ChangeRowResult[] | null>(null);
  const [target, setTarget] = useState<EditTarget>();
  const [selectedId, setSelectedId] = useState<RowId>();
  const [rowsShifted, setRowsShifted] = useState(0);
  const isBusy = useRef(false);
  /** 前の保存が確定したか分からない。そのまま送り直すと、追加した行が二重に入ることがある。 */
  const isUncertain = useRef(false);
  const { confirmLeave } = useLeaveGuard(isEditing && size > 0, async () => (await save()) === 'saved');
  const path = `${screenPath(screen.id)}/changes`;
  const isSql = screen.edit?.mode === 'sql';

  /** 問題の行と列を、利用者に分かる言葉にする。例：「番号 N2・名前」 */
  const placeOf = (id: RowId, column: string | null) => {
    const first = screen.columns[0];
    const snapshot = buffer.rowOf(id)?.row;
    const row = id.startsWith('new:') ? '追加した行' : first && snapshot ? `${first.label} ${snapshot[first.name] ?? ''}` : '';
    const label = column && (screen.columns.find((x) => x.name === column)?.label ?? column);
    return [row, label].filter(Boolean).join('・');
  };
  /** 最初の問題を、帯に出す文に加える。 */
  const describeFirst = (message: string, problems: { id: RowId; column: string | null; message: string }[]) => {
    const [first] = problems;
    if (!first) return message;
    const place = placeOf(first.id, first.column);
    const rest = problems.length > 1 ? ` ほか ${(problems.length - 1).toLocaleString()} 件` : '';
    return `${message} ${place ? `${place}：` : ''}${first.message}${rest}`;
  };

  const moveTo = (id: RowId, column: string | null) => setTarget((x) => ({ id, column, serial: (x?.serial ?? 0) + 1 }));

  /** 控えから、送る内容を作る。 */
  const bodyOf = (edits: RowEdit[]) => {
    const values = (x: RowEdit) => Object.fromEntries(Object.entries(x.cells).map(([name, cell]) => [name, cell.value]));
    const original = (x: RowEdit) =>
      // SQL で更新する画面は、変えていない列の値も「:old_列名」で使う
      isSql && x.row ? { ...x.row } : Object.fromEntries(Object.entries(x.cells).map(([name, cell]) => [name, cell.original]));
    // 表を更新する画面の削除は、ほかの人が変えた行を消さないよう、変更できる列の元の値で確かめる
    const deleted = (x: RowEdit) =>
      !isSql && x.row ? Object.fromEntries((screen.edit?.editableColumns ?? []).map((name) => [name, x.row![name] ?? null])) : {};
    return {
      inserts: edits.filter((x) => x.kind === 'insert').map((x) => ({ clientId: x.id, values: values(x), original: {} })),
      updates: edits.filter((x) => x.kind === 'update').map((x) => ({ clientId: x.id, rowKey: x.key ?? x.id, values: values(x), original: original(x) })),
      deletes: edits.filter((x) => x.kind === 'delete').map((x) => ({ clientId: x.id, rowKey: x.key ?? x.id, values: {}, original: deleted(x) })),
    };
  };

  /** 読み込んだ行の値と行の印を書き換える。行の番号と行の印は列の値の後ろにある。 */
  const patchRows = (values: Map<RowId, Record<string, string | null>>, keys = new Map<RowId, string>()) => {
    if (!source || (values.size === 0 && keys.size === 0)) return;
    const { fields } = source;
    source.updateRows((row) => {
      const id = row[fields.length] as RowId;
      if (!values.has(id) && !keys.has(id)) return undefined;
      const next = values.get(id) ?? {};
      return [...fields.map((x, i) => (x in next ? next[x]! : row[i]!)), id, keys.get(id) ?? row[fields.length + 1] ?? null];
    });
  };

  /** 選んでいる行の、行の印と値。読み込み済みの行から探す。 */
  const loadedRow = (id: RowId) => {
    if (!source) return undefined;
    const { fields } = source;
    const row = source.findRow((x) => x[fields.length] === id);
    return row && { key: (row[fields.length + 1] ?? undefined) as string | undefined, values: Object.fromEntries(fields.map((x, i) => [x, row[i] ?? null])) };
  };

  /** @param isAcknowledged 二重になるおそれを、この保存ですでに承知した（ログインし直した後の送り直し）。 */
  const save = async (isAcknowledged = false): Promise<SaveResult> => {
    if (buffer.size === 0) return 'saved';
    if (isBusy.current) return 'failed';
    isBusy.current = true;
    setIsSaving(true);
    setError(null);
    const edits = buffer.edits();
    const body = bodyOf(edits);
    try {
      if (isUncertain.current && body.inserts.length > 0 && !isAcknowledged) {
        const isAccepted = await confirm({
          title: '前の保存が確定しているかもしれません',
          body: (
            <p>
              前の保存は、確定したかどうか分かりません。確定していた場合、もう一度保存すると、追加した行が二重に入ります。
              一覧を読み込み直して確かめてから保存することをお勧めします。
            </p>
          ),
          action: 'それでも保存する',
          cancel: 'やめる',
          isDanger: true,
        });
        if (!isAccepted) return 'failed';
        isAcknowledged = true;
      }
      const result = await apiSend<{ rows: ChangeRowResult[]; reload: boolean }>('POST', path, body);
      buffer.remove(edits.map((x) => x.id));
      isUncertain.current = false;
      if (body.inserts.length > 0 || body.deletes.length > 0) setRowsShifted((x) => x + 1);
      patchRows(new Map(result.rows.flatMap((x) => (x.values && !x.clientId.startsWith('new:') ? [[x.clientId, x.values]] : []))));
      toast(`保存しました（${edits.length.toLocaleString()} 行）`);
      // 見せる文字は行と一緒にしか届かないため、置き換えて見せている列を変えたときも読み直す
      const isLabelChanged = body.updates.some((x) => Object.keys(x.values).some((name) => source?.labels[name]));
      // 行が増えたり減ったりしたとき、版の列が変わったときは、同じ条件で読み直す
      if (result.reload || body.deletes.length > 0 || isLabelChanged) refresh();
      else refetchTotals();
      return 'saved';
    } catch (caught) {
      return await recover(caught, isAcknowledged);
    } finally {
      isBusy.current = false;
      setIsSaving(false);
    }
  };

  /** 送った後に結果が分からなくなる失敗。DB で確定しているかもしれない。 */
  const isUnknownResult = (caught: unknown) =>
    !(caught instanceof ApiError) // 応答が途中で切れて読めない
    || caught.code === 'commit_unknown'
    || caught.status === 0 // 通信が切れた
    // 途中の機器（負荷分散装置など）が返した時間切れ。サーバーは保存を続けているかもしれない
    || (!caught.code && [502, 503, 504].includes(caught.status));

  const recover = async (caught: unknown, isAcknowledged: boolean): Promise<SaveResult> => {
    if (isUnknownResult(caught)) {
      return await recoverUnknown(caught);
    }
    if (!(caught instanceof ApiError)) return 'failed';
    if (caught.status === 401) {
      const canRetry = await confirm({
        title: 'ログインの有効期限が切れました',
        body: (
          <p>
            入力した内容は残っています。
            <a href={document.baseURI} target="_blank" rel="noreferrer">
              別のタブでログインし直す
            </a>
            と、この画面から保存できます。
          </p>
        ),
        action: 'もう一度保存',
        cancel: '閉じる',
      });
      if (!canRetry) return 'failed';
      isBusy.current = false;
      return save(isAcknowledged);
    }
    setError(caught.message);
    if (caught.status === 422 && caught.code === 'validation_failed') {
      const errors = (caught.details.errors ?? []) as ChangeError[];
      const problems = errors.map((x) => ({ id: x.clientId, column: x.column, message: x.message }));
      setError(describeFirst(caught.message, problems));
      buffer.markErrors(problems);
      if (errors[0]) moveTo(errors[0].clientId, errors[0].column);
      return 'invalid';
    }
    if (caught.status === 409 && caught.code === 'conflict') {
      const rows = (caught.details.rows ?? []) as ChangeRowResult[];
      // 版の列で競合した行は、新しい印に差し替える（読み込んだ行も）
      const keys = new Map(rows.flatMap((x) => (x.rowKey ? [[x.clientId, x.rowKey] as const] : [])));
      keys.forEach((key, id) => buffer.setKey(id, key));
      patchRows(new Map(), keys);
      const problems = rows.map((x) => ({ id: x.clientId, column: null, message: x.message ?? '保存できませんでした。' }));
      setError(describeFirst(caught.message, problems));
      buffer.markErrors(problems);
      const conflicted = rows.filter((x) => x.outcome === 'conflict' && x.conflicts.length > 0);
      if (conflicted.length > 0) {
        setConflicts(conflicted);
        return 'conflict';
      }
      if (rows[0]) moveTo(rows[0].clientId, null);
    }
    return 'failed';
  };

  const recoverUnknown = async (caught: unknown): Promise<SaveResult> => {
    const message = caught instanceof ApiError && caught.code === 'commit_unknown'
      ? caught.message
      : '保存の途中でサーバーとの通信が切れたため、保存できたかどうか分かりません。一覧を読み込み直して確かめてください。';
    setError(message);
    isUncertain.current = true;
    const isReload = await confirm({
      title: '保存できたかどうか分かりません',
      body: (
        <p>
          {message}
          読み込み直すと、保存していない変更は消えます。変更を残す場合、追加した行は、確定していれば二重に入ることがあります。
        </p>
      ),
      action: '読み込み直して確かめる',
      cancel: '変更を残す',
    });
    if (isReload) {
      discard();
      refresh();
    }
    return 'failed';
  };

  const resolveConflicts = async (choices: Record<RowId, 'theirs' | 'mine'>) => {
    const theirs = new Map<RowId, Record<string, string | null>>();
    for (const row of conflicts ?? []) {
      const choice = choices[row.clientId];
      if (!choice) continue;
      if (buffer.rowOf(row.clientId)?.kind === 'delete' && choice === 'theirs') {
        // 削除をやめる
        buffer.restoreRow(row.clientId);
        theirs.set(row.clientId, Object.fromEntries(row.conflicts.map((x) => [x.name, x.current])));
        continue;
      }
      for (const { name, current } of row.conflicts) {
        // 上書きする行は、相手の値を新しい元の値にする
        buffer.rebase(row.clientId, name, current, choice === 'theirs' ? current : undefined);
      }
      theirs.set(row.clientId, Object.fromEntries(row.conflicts.map((x) => [x.name, x.current])));
    }
    patchRows(theirs);
    setConflicts(null);
    setError(null);
    if (buffer.size > 0) await save();
  };

  const discard = () => {
    buffer.undoAll();
    isUncertain.current = false;
    setError(null);
    setConflicts(null);
  };

  return {
    isEditing,
    isSaving,
    buffer,
    size,
    error,
    conflicts,
    target,
    selectedId,
    rowsShifted,
    setSelectedId: useCallback((id: RowId | undefined) => setSelectedId(id), []),
    start: () => setIsEditing(true),
    // 引数（承知の印）を外から渡させない（クリックのイベントを渡されても、承知したことにしない）
    save: () => save(),
    undo: async () => {
      if (buffer.size === 0) return;
      const isAccepted = await confirm({
        title: '変更をすべて元に戻しますか',
        body: <p>保存していない {buffer.size.toLocaleString()} 行の変更が消えます。</p>,
        action: '元に戻す',
        cancel: 'やめる',
        isDanger: true,
      });
      if (isAccepted) discard();
    },
    finish: async () => {
      if (buffer.size > 0 && !(await confirmLeave('終了'))) return false;
      discard();
      setIsEditing(false);
      return true;
    },
    addRow: () => moveTo(buffer.addRow(), null),
    toggleDelete: () => {
      if (selectedId === undefined) return;
      if (buffer.rowOf(selectedId)?.kind === 'delete') {
        buffer.restoreRow(selectedId);
        return;
      }
      const loaded = loadedRow(selectedId);
      buffer.deleteRow(selectedId, loaded?.key, loaded?.values);
    },
    resolveConflicts,
    closeConflicts: () => setConflicts(null),
    confirmDiscard: async (action: string) => {
      if (!isEditing || buffer.size === 0) return true;
      if (!(await confirmLeave(action))) return false;
      discard();
      return true;
    },
  };
}
