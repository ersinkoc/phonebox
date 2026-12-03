// Holding a widget opens it enlarged (main.js openZoom): a stat or gauge tile, the AI quotas and the Bambu printer with
// a detailed view, the others scaled up as they are. A tap is still the widget's own, a held press does not end in one,
// and the enlarged widget closes like the other overlays.
const { test, expect } = require('@playwright/test');

const config = {
  night: { enabled: false }, rules: [], display: { language: 'en', idleReturnSec: 0 },
  shortcuts: [{ id: 'plain', label: 'Plain', icon: '🔘', color: '#6b7280', cmd: 'builtin:keys' }],
  pages: [
    { id: 'one', title: 'One', widgets: [
      { id: 'cpu', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'cpu' } },
      { id: 'gt', type: 'gauge', x: 3, y: 0, w: 3, h: 3, options: { metric: 'gputemp' } },
      { id: 'ch', type: 'chart', x: 6, y: 0, w: 6, h: 3, options: { metrics: ['gpu'] } },
      { id: 'bb', type: 'bambu', x: 0, y: 3, w: 6, h: 3, options: { printer: 'X2D' } },
      { id: 'key', type: 'button', x: 6, y: 3, w: 3, h: 3, options: { id: 'plain' } },
    ] },
    { id: 'ai', title: 'AI', widgets: [{ id: 'q', type: 'quotas', x: 0, y: 0, w: 12, h: 6, options: { providers: ['claude', 'codex'], pageSize: 1, rotate: true, rotateInterval: 300 } }] },
    { id: 'procs', title: 'Processes', widgets: [{ id: 'p', type: 'processes', x: 0, y: 0, w: 12, h: 6 }] },
  ],
};

async function open(page) {
  await page.addInitScript((c) => localStorage.setItem('pb-demo-config', c), JSON.stringify(config));
  await page.goto('/panel/');
  await expect(page.locator('[data-id="one"] .w-stat .t-val b')).not.toHaveText('—');
  await expect(page.locator('body')).not.toHaveClass(/night/);
}

/** A finger held on the locator for `ms`. */
async function press(page, locator, ms) {
  const box = await locator.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(ms);
  await page.mouse.up();
}

const zoom = (page) => page.locator('.zoom');
const shownPage = (page) => page.evaluate(() => Math.round(document.getElementById('pager').scrollLeft / document.getElementById('pager').clientWidth));

test('holding a stat tile enlarges it with its recent samples, without running its own tap', async ({ page }) => {
  await open(page);
  await press(page, page.locator('[data-id="one"] .w-stat'), 750);
  await expect(zoom(page)).toBeVisible();
  await expect(zoom(page)).toHaveAttribute('data-mode', 'detail');
  const big = zoom(page).locator('.w-stat.zoomed.mz');
  await expect(big.locator('.g-label')).toHaveText('CPU');
  await expect(big.locator('.g-val')).toHaveText(/^\d+%$/);
  await expect(big.locator('.mz-stats span')).toHaveCount(3);
  // the tile's tap goes to the Processes page: the lift that ends the hold must not
  await page.waitForTimeout(400);
  expect(await shownPage(page)).toBe(0);
  // it fills the screen, less a margin
  const r = await big.boundingBox();
  expect(r.width).toBeGreaterThan(700);
  expect(r.height).toBeGreaterThan(300);
  // a tap closes it, and that tap does not reach the page under it either
  await page.mouse.click(390, 180);
  await expect(zoom(page)).toHaveCount(0);
  await page.waitForTimeout(400);
  expect(await shownPage(page)).toBe(0);
});

test('a quick tap is still the widget\'s own, and a short press opens nothing', async ({ page }) => {
  await open(page);
  await press(page, page.locator('[data-id="one"] .w-gauge'), 200);
  await page.waitForTimeout(500);
  await expect(zoom(page)).toHaveCount(0);
  // the stat tile's own tap: the Processes page
  await page.locator('[data-id="one"] .w-stat').click();
  await expect.poll(() => shownPage(page)).toBe(2);
});

test('a widget without a detailed view is scaled up whole, and its chart is drawn at the bigger size', async ({ page }) => {
  await open(page);
  const small = await page.locator('[data-id="one"] .w-chart').boundingBox();
  await press(page, page.locator('[data-id="one"] .w-chart'), 750);
  await expect(zoom(page)).toHaveAttribute('data-mode', 'scale');
  const big = zoom(page).locator('.w-chart.zoomed');
  await expect(big.locator('.s-label')).toHaveText('Graphics');
  const r = await big.boundingBox();
  // the same shape, as big as the screen allows
  expect(Math.abs(r.width / r.height - small.width / small.height)).toBeLessThan(0.05);
  expect(r.width).toBeGreaterThan(small.width * 1.8);
  const canvas = await big.locator('canvas').evaluate((c) => ({ backing: c.width, shown: c.getBoundingClientRect().width }));
  expect(canvas.backing).toBeGreaterThanOrEqual(Math.floor(canvas.shown));
});

test('Back, Escape and a page change close it', async ({ page }) => {
  await open(page);
  const target = page.locator('[data-id="one"] .w-gauge');
  await press(page, target, 750);
  await expect(zoom(page)).toBeVisible();
  await page.evaluate(() => window.onAndroidBack());
  await expect(zoom(page)).toHaveCount(0);
  expect(await shownPage(page)).toBe(0); // Back closed it, and only that
  await press(page, target, 750);
  await expect(zoom(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(zoom(page)).toHaveCount(0);
  await expect(page.locator('#overview')).toBeHidden();
  await press(page, target, 750);
  await expect(zoom(page)).toBeVisible();
  await page.evaluate(() => window.onAndroidKey('next'));
  await expect(zoom(page)).toHaveCount(0);
  // the enlarged copy leaves no widget behind: only the page's own are fed
  expect(await page.locator('.w.zoomed').count()).toBe(0);
});

test('a key is not enlarged: its press is its own', async ({ page }) => {
  await open(page);
  await press(page, page.locator('[data-id="one"] .w-button .key'), 750);
  await page.waitForTimeout(300);
  await expect(zoom(page)).toHaveCount(0);
});

test('the printer enlarged: progress ring, time left, layers and each temperature against its target', async ({ page }) => {
  await open(page);
  await press(page, page.locator('[data-id="one"] .w-bambu'), 750);
  const card = zoom(page).locator('.bbz-card');
  await expect(card).toHaveCount(1);
  await expect(card).toHaveClass(/printing/);
  await expect(card.locator('.bbz-name')).toHaveText('X2D');
  await expect(card.locator('.bbz-status')).toHaveText('Printing');
  await expect(card.locator('.bbz-pct')).toHaveText('42%');
  await expect(card.locator('.bbz-file')).toHaveText('Planetary gearbox v3');
  await expect(card.locator('.bbz-time b')).toHaveText(/^1 h 3[67] min left$/);
  await expect(card.locator('.bbz-layer span')).toHaveText('Layer 118/284');
  await expect(card.locator('.bbz-temp')).toHaveText([/Nozzle\s*220°\s*\/ 220°/, /Bed\s*60°\s*\/ 60°/, /Chamber\s*38°/]);
  // the fields the agent does not send yet draw nothing
  await expect(card.locator('.bbz-extra')).toHaveCount(0);
});

test('AI quotas enlarged: every provider at once, one line per limit, even on a page of its own', async ({ page }) => {
  await open(page);
  await page.evaluate(() => window.onAndroidKey('next'));
  const q = page.locator('[data-id="ai"] .w-quotas');
  await expect(q.locator('.q-card')).toHaveCount(1); // one provider per page on the widget itself
  await press(page, q, 750);
  await expect(zoom(page)).toHaveAttribute('data-mode', 'detail');
  const provs = zoom(page).locator('.qz-prov');
  await expect(provs).toHaveCount(2);
  await expect(provs.nth(0).locator('.q-name')).toHaveText('Claude');
  await expect(provs.nth(0).locator('.qz-label')).toHaveText(['5-hour session', 'Weekly', 'Weekly · Fable']);
  await expect(provs.nth(0).locator('.qz-pct').first()).toHaveText('34%');
  await expect(provs.nth(1).locator('.q-name')).toHaveText('Codex');
  // the widget did not turn its page on the lift that ended the hold
  await expect(q.locator('.q-card .q-name')).toHaveText('Claude');
});
