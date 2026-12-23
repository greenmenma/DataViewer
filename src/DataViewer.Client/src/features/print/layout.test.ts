import { layoutColumns, paperWidth } from './layout';

const col = (name: string, width: number, pinned = false) => ({ name, width, pinned });

it('用紙の幅を余白を除いて返す', () => {
  expect(paperWidth('A4', 'landscape')).toBe(1047);
  expect(paperWidth('A4', 'portrait')).toBe(718);
  expect(paperWidth('A3', 'landscape')).toBe(1512);
  expect(paperWidth('A3', 'portrait')).toBe(1047);
});

it('入る列はそのまま1つのまとまりにする', () => {
  expect(layoutColumns([col('A', 300), col('B', 300)], 1000, true, 0)).toEqual([{ columns: ['A', 'B'], scale: 1 }]);
});

it('入らなければ60%まで縮める', () => {
  expect(layoutColumns([col('A', 800), col('B', 800)], 1000, true, 0)).toEqual([{ columns: ['A', 'B'], scale: 0.625 }]);
});

it('60%でも入らなければ列を分け、固定した列を繰り返す', () => {
  const groups = layoutColumns([col('ID', 100, true), col('A', 800), col('B', 800), col('C', 800)], 1000, true, 0);

  // 60% にすると ID 60、A〜C は 480。1 ページに ID と 1 列ずつ
  expect(groups).toEqual([
    { columns: ['ID', 'A'], scale: 0.6 },
    { columns: ['ID', 'B'], scale: 0.6 },
    { columns: ['ID', 'C'], scale: 0.6 },
  ]);
});

it('そのままを選んだら縮めずに分ける', () => {
  expect(layoutColumns([col('A', 600), col('B', 600)], 1000, false, 0)).toEqual([
    { columns: ['A'], scale: 1 },
    { columns: ['B'], scale: 1 },
  ]);
});

it('ガントの幅を最後のまとまりに取る', () => {
  // 列だけなら入るが、ガントの 400 を足すと入らないため縮める
  expect(layoutColumns([col('A', 400), col('B', 400)], 1000, true, 400)).toEqual([{ columns: ['A', 'B'], scale: 0.75 }]);
  // 縮めても入らなければ、最後のまとまりから列を送る
  expect(layoutColumns([col('A', 600), col('B', 600)], 1000, false, 400)).toEqual([
    { columns: ['A'], scale: 1 },
    { columns: ['B'], scale: 1 },
  ]);
});

it('1列だけで用紙より広い列は、そのまとまりだけ用紙に合わせて縮め、右側が切れないようにする', () => {
  expect(layoutColumns([col('A', 3000)], 1000, false, 0)).toEqual([{ columns: ['A'], scale: 1000 / 3000 }]);
  expect(layoutColumns([col('A', 3000), col('B', 100)], 1000, true, 0)).toEqual([
    { columns: ['A'], scale: 1000 / 3000 },
    { columns: ['B'], scale: 0.6 },
  ]);
  // 固定した列も含めて用紙に収める
  expect(layoutColumns([col('ID', 200, true), col('A', 1800)], 1000, false, 0)).toEqual([{ columns: ['ID', 'A'], scale: 0.5 }]);
});
