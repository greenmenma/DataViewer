import '@testing-library/jest-dom/vitest';
import { createElement } from 'react';

// jsdom には、ダイアログを開く機能がない
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
};

// SQL の入力欄は実際のブラウザーでしか動かないため、同じ受け渡しの単純な入力欄に替える
vi.mock('../ui/SqlEditorView', () => ({
  default: ({ value, onChange, ...rest }: { value: string; onChange: (value: string) => void }) =>
    createElement('textarea', {
      ...rest,
      value,
      onChange: (e: { target: { value: string } }) => onChange(e.target.value),
    }),
}));
