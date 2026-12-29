// Metric tile: the GPU tile's second line for memory, off by default.
const { test, expect } = require('@playwright/test');

// the line colors a tile's canvas is drawn with
async function strokes(page, options) {
  await page.addInitScript(() => {
    window.__strokes = [];
    const stroke = CanvasRenderingContext2D.prototype.stroke;
    CanvasRenderingContext2D.prototype.stroke = function (...a) { if (this.canvas.closest?.('.w-stat')) window.__strokes.push(String(this.strokeStyle)); return stroke.apply(this, a); };
  });
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], rules: [],
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'g', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'gpu', ...options } }] }] }));
  }, options);
  await page.goto('/panel/');
  await expect.poll(() => page.evaluate(() => window.__strokes.length), { timeout: 10000 }).toBeGreaterThan(3);
  return page.evaluate(() => new Set(window.__strokes).size);
}

test('the GPU tile draws one line', async ({ page }) => { expect(await strokes(page, {})).toBe(1); });
test('with the option on it draws the memory as a second one', async ({ page }) => { expect(await strokes(page, { gpuMemGraph: true })).toBe(2); });
