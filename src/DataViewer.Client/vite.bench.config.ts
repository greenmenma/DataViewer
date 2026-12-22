import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// 一覧グリッドの性能測定用。発行物（dist）とは別の場所に作る
export default defineConfig({
  root: 'bench',
  base: './',
  plugins: [react()],
  build: { outDir: '../node_modules/.bench', emptyOutDir: true },
  preview: { port: 5190, strictPort: true },
});
