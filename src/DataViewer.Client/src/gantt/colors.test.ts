import { colorOf } from './colors';

it('色の決まりは上から調べ、合わなければ既定の色', () => {
  const values: Record<string, string | null> = { PR: '100', STAFF: null };
  const valueOf = (column: string) => values[column] ?? null;

  expect(colorOf('green', [], valueOf)).toBe('green');
  expect(
    colorOf('green', [
      { column: 'PR', value: '50', color: 'red' },
      { column: 'PR', value: '100', color: 'gray' },
      { column: 'STAFF', value: null, color: 'purple' },
    ], valueOf),
  ).toBe('gray');
  // null の決まりは、値がない行に合う
  expect(colorOf('green', [{ column: 'STAFF', value: null, color: 'purple' }], valueOf)).toBe('purple');
  expect(colorOf('green', [{ column: 'PR', value: '1', color: 'red' }], valueOf)).toBe('green');
});

it('数として比べるのは数の列だけで、空の決まりは空文字の行にも合う', () => {
  const values: Record<string, string | null> = { PR: '100.00', CODE: '007', NOTE: '' };
  const valueOf = (column: string) => values[column] ?? null;
  const isNumber = (column: string) => column === 'PR';

  expect(colorOf('green', [{ column: 'PR', value: '100', color: 'gray' }], valueOf, isNumber)).toBe('gray');
  // 文字の列のコードは、書いたとおりに比べる
  expect(colorOf('green', [{ column: 'CODE', value: '7', color: 'red' }], valueOf, isNumber)).toBe('green');
  expect(colorOf('green', [{ column: 'CODE', value: '007', color: 'red' }], valueOf, isNumber)).toBe('red');
  // 検索条件の「空」と同じく、空文字も値がないとみなす
  expect(colorOf('green', [{ column: 'NOTE', value: null, color: 'purple' }], valueOf, isNumber)).toBe('purple');
});
