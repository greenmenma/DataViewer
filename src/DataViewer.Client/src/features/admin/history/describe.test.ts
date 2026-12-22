import { diffRows } from './describe';

const names = (id: string) => ({ g9: '本社', c1: '人事DB' })[id];

it('内部の用語と ID を、画面の言葉に直す', () => {
  const after = {
    name: 'group',
    rules: [
      { kind: 'sqlList', connectionId: 'c1', sql: 'SELECT 1' },
      {
        kind: 'attribute',
        condition: { kind: 'group', op: 'or', items: [{ kind: 'condition', column: 'department', operator: 'isNull', values: [] }] },
      },
      { kind: 'groups', groupIds: ['g9'] },
    ],
  };

  expect(diffRows(null, after, names).map((x) => [x.path, x.after])).toEqual([
    // 利用者が付けた名前は、内部の用語と同じでも書き換えない
    ['名前', 'group'],
    ['決め方 1・種類', 'SQL（一覧）'],
    ['決め方 1・接続', '人事DB'],
    ['決め方 1・SQL', 'SELECT 1'],
    ['決め方 2・種類', '属性の条件'],
    ['決め方 2・条件・つなぎ方', 'どれかに当てはまる'],
    ['決め方 2・条件・内訳 1・項目', '所属名'],
    ['決め方 2・条件・内訳 1・比較', 'が空'],
    ['決め方 3・種類', '他のグループ'],
    ['決め方 3・グループ 1', '本社'],
  ]);
});

it('権限の設定を読める言葉にする', () => {
  const before = { entries: [{ subject: { type: 'group', id: 'g9' }, right: 'view', effect: 'allow' }] };
  const after = { entries: [{ subject: { type: 'group', id: 'g9' }, right: 'view', effect: 'deny' }] };

  expect(diffRows(before, after, names).filter((x) => x.before !== x.after)).toEqual([
    { path: '権限 1・結果', before: '許可', after: '拒否' },
  ]);
});
