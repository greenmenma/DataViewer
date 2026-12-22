import { readFilterFile, writeFilterFile } from './filterFile';
import type { FilterGroup } from '../../ui/filter/types';

const COLUMNS = [{ name: 'NAME', label: '名前' }];
const filter: FilterGroup = {
  kind: 'group', op: 'or', items: [{ kind: 'condition', column: 'NAME', operator: 'in', values: ['a', 'b'] }],
};

it('書き出したファイルを取り込むと同じ条件になる', () => {
  expect(readFilterFile(writeFilterFile('受注', '今月', filter), COLUMNS)).toEqual({ filter, missing: [] });
});

const file = JSON.parse(writeFilterFile('受注', '今月', filter));
it.each([
  ['{', '読み取れません'],
  ['null', '検索条件のファイルではありません'],
  [JSON.stringify({ ...file, kind: 'layout' }), '検索条件のファイルではありません'],
  [JSON.stringify({ ...file, schemaVersion: 2 }), '新しい版'],
  [JSON.stringify({ ...file, filter: { kind: 'group', op: 'xor', items: [] } }), '条件が壊れています'],
  [JSON.stringify({ ...file, filter: { kind: 'group', op: 'and', items: [{ kind: 'condition', column: 1 }] } }), '条件が壊れています'],
])('形の違うファイル %s を断る', (text, message) => {
  expect(() => readFilterFile(text, COLUMNS)).toThrow(message);
});
