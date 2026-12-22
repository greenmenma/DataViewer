import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { FilterBuilder } from './FilterBuilder';
import { emptyGroup, type FilterGroup } from './types';

let latest: FilterGroup;

function Host({ initial = emptyGroup() }: { initial?: FilterGroup }) {
  const [value, setValue] = useState(initial);
  latest = value;
  return (
    <FilterBuilder
      value={value}
      onChange={setValue}
      columns={[{ name: 'department', label: '所属名' }, { name: 'position', label: '役職' }]}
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

it('型ごとの比較と入力欄が出る', async () => {
  function Typed() {
    const [value, setValue] = useState(emptyGroup());
    latest = value;
    return (
      <FilterBuilder
        value={value}
        onChange={setValue}
        columns={[
          { name: 'NAME', label: '名前' },
          { name: 'PRICE', label: '金額', type: 'number' },
          { name: 'DAY', label: '受注日', type: 'date' },
          { name: 'AT', label: '更新', type: 'dateTime' },
          { name: 'DONE', label: '完了', type: 'boolean' },
          { name: 'AREA', label: '地域', options: [{ value: '1', label: '東京' }, { value: '2', label: '大阪' }] },
        ]}
      />
    );
  }
  render(<Typed />);
  const choose = (label: string, value: string) => userEvent.selectOptions(screen.getByLabelText(label), value);
  await userEvent.type(screen.getByLabelText('値'), 'a');

  await choose('項目', '金額');
  expect(screen.getByLabelText('値')).toHaveAttribute('inputmode', 'decimal');
  expect(screen.getByLabelText('値')).toHaveValue('');
  await choose('比較', 'の範囲');
  await userEvent.type(screen.getByLabelText('値（から）'), '1');
  await userEvent.type(screen.getByLabelText('値（まで）'), '9');
  expect(latest.items).toMatchObject([{ operator: 'between', values: ['1', '9'] }]);

  await choose('項目', '受注日');
  expect(screen.getByLabelText('値（から）')).toHaveAttribute('type', 'date');
  await choose('比較', 'が直近の日数（今日を含む）');
  expect(screen.getByLabelText('日数')).toHaveAttribute('inputmode', 'numeric');
  await choose('項目', '更新');
  await choose('比較', '以降');
  expect(screen.getByLabelText('値')).toHaveAttribute('type', 'datetime-local');

  await choose('項目', '完了');
  await choose('値', 'はい');
  expect(latest.items).toMatchObject([{ operator: 'eq', values: ['true'] }]);

  await choose('項目', '地域');
  await choose('値', '大阪');
  expect(latest.items).toMatchObject([{ operator: 'eq', values: ['2'] }]);
  await choose('比較', 'のいずれか');
  await userEvent.click(screen.getByRole('checkbox', { name: '東京' }));
  expect(latest.items).toMatchObject([{ operator: 'in', values: ['2', '1'] }]);
});
