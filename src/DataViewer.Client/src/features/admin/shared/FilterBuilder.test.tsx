import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { emptyGroup, FilterBuilder, TEXT_OPERATORS, type FilterGroup } from './FilterBuilder';

let latest: FilterGroup;

function Host({ initial = emptyGroup() }: { initial?: FilterGroup }) {
  const [value, setValue] = useState(initial);
  latest = value;
  return (
    <FilterBuilder
      value={value}
      onChange={setValue}
      columns={[{ name: 'department', label: '所属名' }, { name: 'position', label: '役職' }]}
      operators={TEXT_OPERATORS}
    />
  );
}

afterEach(cleanup);

it('条件を入れ子にでき、五段より深くはできない', async () => {
  render(<Host />);
  for (let level = 2; level <= 5; level++) {
    const groups = screen.getAllByRole('group');
    await userEvent.click(within(groups.at(-1)!).getByRole('button', { name: 'まとまりを追加' }));
    expect(screen.getAllByRole('group')).toHaveLength(level);
  }

  const deepest = within(screen.getAllByRole('group').at(-1)!);
  expect(deepest.queryByRole('button', { name: 'まとまりを追加' })).toBeNull();
  await userEvent.selectOptions(deepest.getByLabelText('つなぎ方'), 'どれかに当てはまる');
  await userEvent.click(deepest.getByRole('button', { name: '条件を追加' }));

  let node = latest;
  for (let i = 0; i < 4; i++) {
    node = node.items.find((x) => x.kind === 'group') as FilterGroup;
  }
  expect(node).toMatchObject({ op: 'or', items: [{ kind: 'condition' }, { kind: 'condition' }] });
});

it('値のいらない比較では、値の欄を出さず送らない', async () => {
  render(<Host />);
  await userEvent.type(screen.getByLabelText('値'), 'x');
  await userEvent.selectOptions(screen.getByLabelText('比較'), 'が空');

  expect(screen.queryByLabelText('値')).toBeNull();
  expect(latest.items).toEqual([{ kind: 'condition', column: 'department', operator: 'isNull', values: [] }]);
});

it('いずれかの比較では、複数の値を区切って入れられる', async () => {
  render(<Host />);
  await userEvent.selectOptions(screen.getByLabelText('比較'), 'のいずれか');
  await userEvent.type(screen.getByLabelText('値'), '営業部{Enter}生産部,');

  expect(latest.items).toMatchObject([{ operator: 'in', values: ['営業部', '生産部'] }]);
});

it('削除した条件だけがなくなる', async () => {
  render(<Host />);
  await userEvent.type(screen.getByLabelText('値'), 'a');
  await userEvent.click(screen.getByRole('button', { name: '条件を追加' }));
  await userEvent.type(screen.getAllByLabelText('値')[1]!, 'b');
  await userEvent.click(screen.getAllByRole('button', { name: 'この条件を削除' })[0]!);

  expect(latest.items).toMatchObject([{ values: ['b'] }]);
  expect(screen.getByLabelText('値')).toHaveValue('b');
});
