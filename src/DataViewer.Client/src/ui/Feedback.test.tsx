import { act, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { FeedbackProvider, useFeedback } from './Feedback';

it('確認を出している間に次の確認を出したら、先の確認は「やめる」で終える', async () => {
  let feedback: ReturnType<typeof useFeedback> | undefined;
  function Probe() {
    feedback = useFeedback();
    return null;
  }
  render(
    <FeedbackProvider>
      <Probe />
    </FeedbackProvider>,
  );

  let first: Promise<boolean> | undefined;
  let second: Promise<boolean> | undefined;
  act(() => {
    first = feedback!.confirm({ title: '先の確認', body: '先', action: '進める' });
  });
  act(() => {
    second = feedback!.confirm({ title: '次の確認', body: '次', action: '進める' });
  });

  // 先の確認の答えを待っている処理が、ずっと止まらないようにする
  await expect(first).resolves.toBe(false);
  await userEvent.click(within(await screen.findByRole('dialog', { name: '次の確認' })).getByRole('button', { name: '進める' }));
  await expect(second).resolves.toBe(true);
});
