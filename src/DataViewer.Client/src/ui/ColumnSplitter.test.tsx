import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ColumnSplitter } from './Splitter';

beforeAll(() => {
  HTMLElement.prototype.setPointerCapture = () => {};
});

it('左右の矢印とドラッグで右側の幅を変える', async () => {
  const onChange = vi.fn();
  render(<ColumnSplitter label="一覧とガントの境界" value={400} min={240} max={600} onChange={onChange} />);
  const separator = screen.getByRole('separator', { name: '一覧とガントの境界' });
  expect(separator).toHaveAttribute('aria-orientation', 'vertical');
  expect(separator).toHaveAttribute('aria-valuenow', '400');

  separator.focus();
  await userEvent.keyboard('{ArrowLeft}');
  expect(onChange).toHaveBeenLastCalledWith(420);
  await userEvent.keyboard('{ArrowRight}');
  expect(onChange).toHaveBeenLastCalledWith(380);
  await userEvent.keyboard('{End}');
  expect(onChange).toHaveBeenLastCalledWith(240);

  // 境界を左へ動かすと、右側が広がる。上限を超えない
  fireEvent.pointerDown(separator, { button: 0, clientX: 500, pointerId: 1 });
  fireEvent.pointerMove(separator, { clientX: 450, pointerId: 1 });
  expect(onChange).toHaveBeenLastCalledWith(450);
  fireEvent.pointerMove(separator, { clientX: 100, pointerId: 1 });
  expect(onChange).toHaveBeenLastCalledWith(600);
  fireEvent.pointerUp(separator, { pointerId: 1 });
});
