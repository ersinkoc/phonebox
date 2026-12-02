const { test, expect } = require('@playwright/test');

// The Swap metric (Linux and macOS agents report swapUsedGb / swapTotalGb): a metric tile, a gauge and a chart series
// read it like RAM. The demo reports 8 GB of swap.
async function show(page, widget) {
  await page.goto('/panel/style.css');
  await page.evaluate((widget) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'metrics', title: 'Metrics', widgets: [{ id: 'w', x: 0, y: 0, w: 6, h: 4, ...widget }] }] }));
  }, widget);
  await page.goto('/panel/');
}

test('the metric tile shows swap in use, as a percentage and as used of total', async ({ page }) => {
  await show(page, { type: 'stat', options: { metric: 'swap' } });
  await expect(page.locator('.t-label')).toHaveText(/^SWAP \(\d+%\)$/);
  await expect(page.getByText(/\/ 8(\.0)? GB/)).toBeVisible();
});

test('the gauge names the metric', async ({ page }) => {
  await show(page, { type: 'gauge', options: { metric: 'swap' } });
  await expect(page.locator('.g-label')).toHaveText('SWAP');
});

test('the chart offers swap as a series', async ({ page }) => {
  await page.goto('/panel/');
  const series = await page.evaluate(async () => {
    const { METRICS, hist } = await import('/panel/main.js');
    return { name: METRICS.swap?.name, label: METRICS.swap?.label, history: Array.isArray(hist.swap) };
  });
  expect(series).toEqual({ name: 'Swap', label: 'SWAP', history: true });
});
