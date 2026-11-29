const { test, expect } = require('@playwright/test');

// "Level meter: vertical, with peak hold" (#793 step 3): opt-in, the bar stays the default.
async function show(page, options) {
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'controls', title: 'Controls', widgets: [{ id: 'mixer', type: 'audio-mixer', x: 0, y: 0, w: 12, h: 6, options }] }] }));
  }, options);
  await page.goto('/panel/');
}

test('the peak mark holds, then falls, never below the level', async ({ page }) => {
  await show(page, {});
  const marks = await page.evaluate(async () => {
    const { peakHold } = await import('/panel/widgets/controls.js');
    const a = peakHold(null, 0.8, 0);                 // a peak: the mark is on it
    const b = peakHold(a, 0.2, 1000);                 // within 1.5 s: held
    const c = peakHold(a, 0.2, 2500);                 // 1 s after the hold: fallen half the scale... down to 0.3
    const d = peakHold(a, 0.5, 2500);                 // never below the level
    const e = peakHold(a, 0.9, 2600);                 // a louder peak takes over
    return [a.shown, b.shown, c.shown, d.shown, e.shown, e.at];
  });
  expect(marks[0]).toBe(0.8);
  expect(marks[1]).toBe(0.8);
  expect(marks[2]).toBeCloseTo(0.3, 10);
  expect(marks[3]).toBe(0.5);
  expect(marks.slice(4)).toEqual([0.9, 2600]);
});

test('the bar stays the default', async ({ page }) => {
  await show(page, {});
  const meterEl = page.locator('.deck-channel', { hasText: 'Spotify' }).locator('.deck-meter');
  await expect(meterEl).toBeVisible();
  await expect(meterEl).not.toHaveClass(/deck-meter-v/);
});

test('the vertical meter fills upwards and shows its peak mark', async ({ page }) => {
  await show(page, { meterStyle: 'vertical' });
  const channel = page.locator('.deck-channel', { hasText: 'Spotify' });
  await expect(channel).toHaveClass(/deck-vmeter/);
  const bar = channel.locator('.deck-meter-v i');
  await expect(bar).toBeVisible();
  // the demo's Spotify peaks at 0.55: about -5.2 dBFS, 91.3 % of the scale, filled from the bottom
  await expect.poll(() => bar.evaluate((e) => getComputedStyle(e).clipPath)).toMatch(/^inset\(\d+(\.\d+)?% 0px 0px\)$/);
  const top = await bar.evaluate((e) => parseFloat(getComputedStyle(e).clipPath.slice(6)));
  expect(top).toBeLessThan(20);
  const mark = channel.locator('.deck-meter-v b');
  await expect(mark).toBeVisible();
  expect(await mark.evaluate((e) => parseFloat(e.style.bottom))).toBeGreaterThan(75);
  const box = await channel.locator('.deck-meter-v').boundingBox();
  expect(box.height).toBeGreaterThan(box.width * 3); // a column, not a bar
});
