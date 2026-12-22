import { contrastRatio } from './contrast';

it.each([
  ['#000000', '#ffffff', 21],
  ['#ffffff', '#ffffff', 1],
  ['#767676', '#FFFFFF', 4.54],
])('%s と %s の対比は %d', (a, b, expected) => {
  expect(contrastRatio(a, b)).toBeCloseTo(expected, 1);
  expect(contrastRatio(b, a)).toBeCloseTo(expected, 1);
});
