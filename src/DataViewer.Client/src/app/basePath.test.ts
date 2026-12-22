import { getBasePath } from './basePath';

it.each([
  ['http://h/DataViewer/', '/DataViewer'],
  ['http://h/', '/'],
  ['http://h/%E7%A4%BE%E5%86%85/', '/%E7%A4%BE%E5%86%85'],
])('%s のアプリの場所は %s', (baseUri, expected) => {
  expect(getBasePath(baseUri)).toBe(expected);
});
