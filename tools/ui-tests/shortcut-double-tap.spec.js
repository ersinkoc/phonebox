// A key can have a double tap: one tap runs the key, two quick ones run another shortcut (its "double tap" in the settings).
const { test, expect } = require('@playwright/test');

const key = (id, more) => ({ id, label: id, icon: '\u25cf', color: '#6b7280', toggle: true, cmd: 'builtin:keys', ...more });
const SHORTCUTS = [key('tap', { doubleTap: 'other', longPress: 'held' }), key('other'), key('held'), key('plain'),
  key('sub', { doubleTap: 'other', subPage: 'chat' }), key('box', { folder: ['tap', 'plain'] }),
  key('round', { toggle: false, cmd: 'builtin:cycle', cycle: ['held', 'plain'], doubleTap: 'other' })];
const widget = (s, i) => ({ id: 'b' + i, type: 'button', x: (i % 4) * 3, y: Math.floor(i / 4) * 5, w: 3, h: 5, options: { id: s.id } });

const runs = (page) => page.evaluate(() => window.__runs);
const on = (page, id) => page.locator(`[data-id="keys"] .key[data-id="${id}"]`);

async function open(page) {
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], display: { idleReturnSec: 0 }, shortcuts: SHORTCUTS,
    pages: [{ id: 'keys', title: 'Keys', widgets: SHORTCUTS.map(widget) }, { id: 'chat', title: 'Chat', subPage: true, widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 6 }] }],
  }));
  await page.goto('/panel/');
  await expect(on(page, 'tap')).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/night/);
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.includes('/api/run/')) window.__runs.push(decodeURIComponent(u.pathname.split('/').pop()) + u.search); return original(input, init); };
  });
}

test('one tap runs the key once, after a moment', async ({ page }) => {
  await open(page);
  await on(page, 'tap').click();
  await expect.poll(() => runs(page)).toEqual(['tap']);
  await page.waitForTimeout(400);
  expect(await runs(page)).toEqual(['tap']);
});

test('two quick taps run only the double tap', async ({ page }) => {
  await open(page);
  await on(page, 'tap').dblclick();
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true']);
  await page.waitForTimeout(400);
  expect(await runs(page)).toEqual(['tap?twice=true']);
  await expect(on(page, 'other')).toHaveClass(/\bon\b/); // the demo's agent ran the other key
  await expect(on(page, 'tap')).not.toHaveClass(/\bon\b/);
});

test('a second tap that starts in time may end later', async ({ page }) => {
  await open(page);
  await on(page, 'tap').click();
  await page.waitForTimeout(80);
  await on(page, 'tap').click({ delay: 300 });
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true']);
});

test('a tap and then a long press run both', async ({ page }) => {
  await open(page);
  await on(page, 'tap').click();
  await on(page, 'tap').click({ delay: 700 });
  await expect.poll(() => runs(page)).toEqual(['tap', 'tap?hold=true']);
});

test('the browser keeps its own double tap (zoom) off the keys', async ({ page }) => {
  await open(page);
  // with it, a phone sends no click at all for two quick taps
  await expect(on(page, 'tap')).toHaveCSS('touch-action', 'manipulation');
});

test('Enter pressed twice runs the double tap, and once the key', async ({ page }) => {
  await open(page);
  await on(page, 'tap').focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Enter');
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true']);
  await page.keyboard.press('Enter');
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true', 'tap']);
  for (let i = 0; i < 4; i++) await page.keyboard.down('Enter'); // held down: the later ones are repeats
  await page.keyboard.up('Enter');
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true', 'tap', 'tap']);
});

test('a cycle key goes one step on a tap and none on a double tap', async ({ page }) => {
  await open(page);
  await on(page, 'round').dblclick();
  await expect.poll(() => runs(page)).toEqual(['round?twice=true']);
  await expect(on(page, 'other')).toHaveClass(/\bon\b/);
  await expect(on(page, 'round').locator('.k-label')).toHaveText('round'); // no step: still its own face
  await on(page, 'round').click();
  await expect(on(page, 'round').locator('.k-label')).toHaveText('held');
});

test('two slow taps run the key twice', async ({ page }) => {
  await open(page);
  await on(page, 'tap').click();
  await page.waitForTimeout(450);
  await on(page, 'tap').click();
  await expect.poll(() => runs(page)).toEqual(['tap', 'tap']);
});

test('the long press still works, and a key without a double tap runs at once', async ({ page }) => {
  await open(page);
  await on(page, 'tap').click({ delay: 700 });
  await expect.poll(() => runs(page)).toEqual(['tap?hold=true']);
  // no waiting: both runs are there as soon as the clicks are
  expect(await on(page, 'plain').evaluate((b) => { b.click(); b.click(); return window.__runs.slice(1); })).toEqual(['plain', 'plain']);
});

test('two quick taps on a key with a sub page do not open the page, one tap does', async ({ page }) => {
  await open(page);
  await on(page, 'sub').dblclick();
  await expect.poll(() => runs(page)).toEqual(['sub?twice=true']);
  await expect(on(page, 'sub')).toBeInViewport();
  await on(page, 'sub').click();
  await expect(page.locator('[data-id="chat"]')).toBeInViewport();
});

test('a folder stays open until it is known if a second tap comes, then closes', async ({ page }) => {
  await open(page);
  const inside = page.locator('.folder-panel .key[data-id="tap"]');
  await on(page, 'box').click();
  await inside.dblclick();
  await expect(page.locator('.folder-panel')).toHaveCount(0);
  await on(page, 'box').click();
  await inside.click();
  await expect(page.locator('.folder-panel')).toHaveCount(0);
  await expect.poll(() => runs(page)).toEqual(['tap?twice=true', 'tap']);
});

test('the key editor saves the double tap, offers no folder and not the key itself', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 860 });
  await page.addInitScript((config) => { if (!localStorage.getItem('pb-demo-config')) localStorage.setItem('pb-demo-config', config); }, JSON.stringify({
    rules: [], shortcuts: [key('one'), key('two'), key('box', { folder: ['two'] })], pages: [{ id: 'keys', title: 'Keys', widgets: [] }] }));
  await page.goto('/settings/#shortcuts');
  await page.locator('#deck .key:not(.add)').first().click();
  const select = page.locator('#keyDoubleTap');
  await expect(select.locator('option')).toHaveText(['Nothing (two taps run the key twice)', 'two']);
  await select.selectOption('two');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).shortcuts[0].doubleTap)).toBe('two');
});
