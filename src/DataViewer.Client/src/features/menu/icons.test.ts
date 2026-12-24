import source from '../../../../DataViewer.Core/Menus/BuiltinIcons.cs?raw';
import { BUILTIN_ICONS } from './icons';

it('組み込みのアイコンの名前は、サーバーの一覧と同じ', () => {
  const block = /HashSet<string>\s*\{([^}]*)\}/.exec(source)![1]!;
  expect(Object.keys(BUILTIN_ICONS).toSorted()).toEqual([...block.matchAll(/"([a-z]+)"/g)].map((x) => x[1]).toSorted());
});
