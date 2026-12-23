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
