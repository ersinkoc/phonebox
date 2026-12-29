const { test, expect } = require('@playwright/test');

// The Touch Bar: one slim strip — transport, position, volume — with no tile chrome around it.
async function show(page) {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en' },
      pages: [{ id: 's', title: 'Touch', widgets: [{ id: 'tb', type: 'touchbar', x: 0, y: 0, w: 12, h: 1, options: {} }] }] }));
  });
  await page.goto('/panel/');
}

test('the strip holds transport, position and volume in one row', async ({ page }) => {
  await show(page);
  const row = page.locator('.tb-row');
  await expect(row).toBeVisible();
  await expect(row.locator('button')).toHaveCount(3);
  await expect(row.locator('input[type=range]')).toHaveCount(2);
  // the position reads as time even before anything plays
  await expect(row.locator('output')).toHaveText(/^\d+:\d{2} \/ \d+:\d{2}$/);
  // one row, no title, no tile list around it
  await expect(page.locator('.w-title')).toHaveCount(0);
});

test('the strip stays slim in a one-unit tile', async ({ page }) => {
  await show(page);
  const box = page.locator('.touchbar');
  const height = await box.evaluate((el) => el.clientHeight);
  expect(height).toBeLessThan(96); // a tile of several rows would be far taller
});