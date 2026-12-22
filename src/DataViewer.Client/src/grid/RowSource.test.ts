import { RowSource, type LoadBlock, type RowBlock } from './RowSource';

interface Call {
  offset: number;
  after: string | null;
  signal: AbortSignal;
  resolve: (block: RowBlock) => void;
  reject: (error: unknown) => void;
}

const SIZE = 200;

function setup({ total = 100_000, maxRows = 300_000, auto = true } = {}) {
  const calls: Call[] = [];
  const answer = (offset: number): RowBlock => {
    const count = Math.max(0, Math.min(SIZE, total - offset));
    return {
      rows: Array.from({ length: count }, (_, i) => [String(offset + i)]),
      nextAfter: offset + count < total ? `after:${offset + count}` : null,
      hasMore: offset + count < total,
    };
  };
  const load: LoadBlock = ({ offset, after }, signal) =>
    new Promise((resolve, reject) => {
      calls.push({ offset, after, signal, resolve, reject });
      if (auto) resolve(answer(offset));
    });
  const source = new RowSource({ fields: ['ID'], load, blockSize: SIZE, maxRows });
  return { source, calls, answer, offsets: () => calls.map((x) => x.offset) };
}

beforeEach(() => void vi.useFakeTimers());
afterEach(() => void vi.useRealTimers());

const settle = (ms = 0) => vi.advanceTimersByTimeAsync(ms);

it('見えている範囲の単位だけを取りに行く', async () => {
  const { source, offsets } = setup();

  source.setRange(0, 30);
  await settle(200);

  expect(offsets()).toEqual([0]);
  expect(source.getRow(30)).toEqual(['30']);
  expect(source.getRow(200)).toBeUndefined();
});

it('続きは待たずに、保存した位置から取りに行く', async () => {
  const { source, calls } = setup();
  source.setRange(0, 30);
  await settle();

  source.setRange(180, 210);
  await settle();

  expect(calls[1]).toMatchObject({ offset: 200, after: 'after:200' });
});

it('スクロールが止まってから80ミリ秒後に取りに行く', async () => {
  const { source, offsets } = setup();
  source.setRange(0, 30);
  await settle();

  source.setRange(5_000, 5_030);
  await settle(50);
  source.setRange(9_000, 9_030);
  await settle(79);
  expect(offsets()).toEqual([0]);
  await settle(1);

  expect(offsets()).toEqual([0, 9_000]);
});

it('離れた位置へ移ったときだけoffsetを使う', async () => {
  const { source, calls } = setup();
  source.setRange(0, 30);
  await settle();

  source.setRange(9_000, 9_030);
  await settle(80);

  expect(calls[1]).toMatchObject({ offset: 9_000, after: null });
});

it('前後5単位を残して捨て、戻ったときは保存した位置から取り直す', async () => {
  const { source, calls } = setup();
  for (let first = 0; first <= 1_400; first += 200) {
    source.setRange(first, first + 30);
    await settle(80);
  }

  expect(source.getRow(200)).toBeUndefined();
  expect(source.getRow(400)).toEqual(['400']);
  source.setRange(200, 230);
  await settle(80);

  expect(calls.at(-1)).toMatchObject({ offset: 200, after: 'after:200' });
});

it('同じ単位を同時に2回取りに行かない', async () => {
  const { source, offsets } = setup({ auto: false });

  source.setRange(0, 30);
  source.setRange(1, 31);
  await settle(100);

  expect(offsets()).toEqual([0]);
});

it('2つの単位にまたがるときは、前の単位の続きの位置を待って使う', async () => {
  const { source, calls, answer } = setup({ auto: false });
  source.setRange(9_190, 9_220);
  await settle(80);
  expect(calls.map((x) => x.offset)).toEqual([9_000]);

  calls[0]!.resolve(answer(9_000));
  await settle();

  expect(calls[1]).toMatchObject({ offset: 9_200, after: 'after:9200' });
});

it('遠くへ移ったら、見えなくなった単位の取得を取り消す', async () => {
  const { source, calls } = setup({ auto: false });
  source.setRange(0, 30);

  source.setRange(50_000, 50_030);
  await settle(80);

  expect(calls[0]!.signal.aborted).toBe(true);
  expect(source.error).toBeNull();
});

it('破棄した後に届いた結果は無視する', async () => {
  const { source, calls, answer } = setup({ auto: false });
  const listener = vi.fn();
  source.subscribe(listener);
  source.setRange(0, 30);

  source.dispose();
  calls[0]!.resolve(answer(0));
  await settle(100);

  expect(calls[0]!.signal.aborted).toBe(true);
  expect(source.getRow(0)).toBeUndefined();
  expect(listener).not.toHaveBeenCalled();
});

it('件数が届く前は、続きがある分だけ1単位多く数える', async () => {
  const { source } = setup();
  source.setRange(0, 30);
  await settle();

  expect(source.rowCount).toBe(400);
  source.setTotal(100_000);
  expect(source.rowCount).toBe(100_000);
});

it('最後の単位が届いたら、件数より実際の行数を信じる', async () => {
  const { source } = setup({ total: 250 });
  source.setTotal(999);
  source.setRange(0, 30);
  await settle();
  source.setRange(200, 230);
  await settle();

  expect(source.rowCount).toBe(250);
});

it('30万行を超える分は行数に含めない', async () => {
  const { source, offsets } = setup({ total: 1_000_000 });
  source.setTotal(1_000_000);
  source.setRange(299_990, 300_020);
  await settle(80);

  expect(source.rowCount).toBe(300_000);
  expect(offsets()).toEqual([299_800]);
});

it('取得に失敗すると理由を持ち、再試行で続きから取る', async () => {
  const { source, calls, answer } = setup({ auto: false });
  source.setRange(0, 30);
  calls[0]!.reject(new Error('時間切れ'));
  await settle();

  expect(source.error).toEqual(new Error('時間切れ'));
  source.setRange(1, 31);
  await settle(100);
  expect(calls).toHaveLength(1);

  source.retry();
  await settle();
  expect(source.error).toBeNull();
  calls[1]!.resolve(answer(0));
  await settle();
  expect(source.getRow(0)).toEqual(['0']);
});

it('見えている2つの単位がどちらも失敗しても、取り直しを繰り返さない', async () => {
  const { source, calls } = setup({ auto: false });
  source.setTotal(1000);
  source.setRange(190, 220);
  await settle(100);
  calls.forEach((x) => x.reject(new Error('1')));
  await settle(100);
  calls.slice(1).forEach((x) => x.reject(new Error('2')));
  await settle(100);

  expect(calls).toHaveLength(2);
  expect(source.failures).toEqual([{ offset: 0, limit: 200, error: new Error('1') }, { offset: 200, limit: 200, error: new Error('2') }]);

  source.retry();
  expect(source.failures).toEqual([]);
  await settle(100);
  expect(calls.length).toBeGreaterThan(2);
});
