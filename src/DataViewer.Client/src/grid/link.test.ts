import { hrefOf } from './link';

const row: Record<string, string | null> = { ID: 'A/1 &x', URL: 'https://example.co.jp/a?b=c', BAD: 'javascript:alert(1)', EMPTY: null };
const valueOf = (name: string) => row[name];

it('値を URL に使える形にして当てはめる', () => {
  expect(hrefOf('https://example.co.jp/items/{ID}?x={ID}', valueOf)).toBe('https://example.co.jp/items/A%2F1%20%26x?x=A%2F1%20%26x');
  expect(hrefOf('/sales/orders', valueOf)).toBe('/sales/orders');
});

it('値そのものが URL の列は、http と https だけを開く', () => {
  expect(hrefOf('{URL}', valueOf)).toBe('https://example.co.jp/a?b=c');
  expect(hrefOf('{BAD}', valueOf)).toBeUndefined();
});

it('値が空か、届いていなければリンクにしない', () => {
  expect(hrefOf('https://example.co.jp/{EMPTY}', valueOf)).toBeUndefined();
  expect(hrefOf('https://example.co.jp/{NONE}', valueOf)).toBeUndefined();
});
