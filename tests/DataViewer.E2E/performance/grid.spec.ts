import { expect, test } from '@playwright/test';

/** 測定用の画面が、データを返すまでの遅れ。 */
const DELAY_MS = 50;

for (const [rows, isEditing, hasGantt] of [[100_000, false, false], [300_000, false, false], [300_000, true, false], [300_000, true, true]] as const) {
  test(`${rows.toLocaleString('ja-JP')} 行${isEditing ? 'の編集中' : ''}${hasGantt ? '・ガント表示' : ''}で基準を満たす`, async ({ page }) => {
    const cdp = await page.context().newCDPSession(page);
    await page.goto(`http://localhost:5190/?rows=${rows}${isEditing ? '&edit=1' : ''}${hasGantt ? '&gantt=1' : ''}`);
    await expect(page.getByRole('gridcell', { name: '架空の値 0-0', exact: true })).toBeVisible();
    if (hasGantt) await expect(page.locator('.gantt-bar').first()).toBeVisible();
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 });

    const scroll = await page.evaluate(async () => {
      const grid = document.querySelector<HTMLElement>('.grid')!;
      const tasks: number[] = [];
      new PerformanceObserver((list) => tasks.push(...list.getEntries().map((x) => x.duration))).observe({ type: 'longtask' });
      const intervals: number[] = [];
      let cells = 0;
      let blank = 0;
      let last = await new Promise<number>(requestAnimationFrame);
      const end = last + 10_000;
      // 横にも動かし、列の入れ替わりも含める
      for (let i = 0; last < end; i++) {
        grid.scrollTop += 45;
        grid.scrollLeft = 900 + 900 * Math.sin(i / 60);
        const now = await new Promise<number>(requestAnimationFrame);
        intervals.push(now - last);
        last = now;
        if (i % 30 === 0) {
          cells = Math.max(cells, grid.querySelectorAll('.grid-cell').length);
          blank += grid.querySelectorAll('.grid-loading').length > 20 ? 1 : 0;
        }
      }
      intervals.sort((a, b) => a - b);
      return {
        p95: intervals[Math.floor(intervals.length * 0.95)]!,
        longest: Math.max(0, ...tasks),
        cells,
        blank,
        moved: grid.scrollTop,
      };
    });

    const jump = await page.evaluate(async (lastRow) => {
      const grid = document.querySelector<HTMLElement>('.grid')!;
      const start = performance.now();
      grid.scrollTop = grid.scrollHeight;
      while (!grid.querySelector(`[aria-rowindex="${lastRow + 1}"] .grid-cell`)) await new Promise(requestAnimationFrame);
      return performance.now() - start;
    }, rows);

    const heap = async () => {
      await cdp.send('HeapProfiler.collectGarbage');
      return (await cdp.send('Runtime.getHeapUsage')).usedSize / 1e6;
    };
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: 1 });
    const before = await heap();
    await page.evaluate(async () => {
      const grid = document.querySelector<HTMLElement>('.grid')!;
      const steps = 7;
      for (let trip = 0; trip < 20; trip++) {
        for (let i = 0; i <= steps; i++) {
          const at = trip % 2 ? steps - i : i;
          grid.scrollTop = (grid.scrollHeight * at) / steps;
          await new Promise((resolve) => setTimeout(resolve, 150));
        }
      }
    });
    const grown = (await heap()) - before;

    const result = { rows, isEditing, hasGantt, ...scroll, jump: jump - DELAY_MS, grown };
    console.log(JSON.stringify(result, (_, x) => (typeof x === 'number' ? Math.round(x * 10) / 10 : x)));
    expect(result.moved).toBeGreaterThan(10_000);
    expect(result.p95).toBeLessThanOrEqual(33.5);
    expect(result.longest).toBeLessThanOrEqual(100);
    expect(result.cells).toBeLessThanOrEqual(2_000);
    expect(result.jump).toBeLessThanOrEqual(300);
    expect(result.grown).toBeLessThanOrEqual(30);
  });
}
