// The Tape Deck theme: brushed metal behind the pages, dark units on it, chunky keys that turn orange while on.
const { test, expect } = require('@playwright/test');
const { open, lowContrast, templatePagesStayReadable } = require('./theme-contrast');

const KEYS = [{ id: 'mute', label: 'Mute', icon: '🔇', color: '#f59e0b', toggle: true, cmd: 'builtin:keys' }];
const key = (id, x, more) => ({ id, type: 'button', x, y: 0, w: 3, h: 3, options: { id: 'mute' }, ...more });
const show = (page, widgets, more = {}) => open(page, 'tape-deck', { pages: [{ id: 'a', title: 'A', widgets }], shortcuts: KEYS, ...more });
const css = (locator, name) => locator.evaluate((el, name) => getComputedStyle(el)[name], name);
const wid = (page, id) => page.locator(`[data-wid="${id}"]`);

templatePagesStayReadable(test, expect, 'tape-deck', 4.5);

test('the metal is behind the pages, and a wallpaper takes its place', async ({ page }) => {
  await show(page, [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 3, options: {} }]);
  const plate = () => page.evaluate(() => getComputedStyle(document.body).backgroundImage);
  expect(await plate()).toContain('repeating-linear-gradient');
  await page.evaluate(() => document.body.classList.add('has-wallpaper'));
  expect(await plate()).toBe('none');
});

test('a clock, a word clock and a label get a unit of their own on the metal', async ({ page }) => {
  await show(page, ['clock', 'wordclock', 'analog', 'label', 'pagebuttons'].map((type, i) => ({ id: type, type, x: i % 4 * 3, y: i < 4 ? 0 : 3, w: 3, h: 3, options: { text: 'Desk' } })));
  for (const type of ['clock', 'wordclock', 'analog', 'label']) expect(await css(wid(page, type), 'backgroundColor'), type).toBe('rgb(34, 36, 40)');
  expect(await lowContrast(page, 0, 4.5)).toEqual([]);
});

test('a key that is on turns orange, with a dark name on it', async ({ page }) => {
  await show(page, [key('k', 0)]);
  const k = wid(page, 'k').locator('.key'), off = await css(k, 'backgroundImage');
  await k.click();
  await expect(k).toHaveClass(/\bon\b/);
  expect(await css(k, 'backgroundImage')).not.toBe(off);
  expect(await css(k.locator('.k-label'), 'color')).toBe('rgb(20, 21, 24)');
});

test('what somebody picked for a widget wins: surface, corners, shadow, colours and font', async ({ page }) => {
  const stat = (id, x, y, appearance) => ({ id, type: 'stat', x, y, w: 3, h: 2, options: { metric: 'cpu' }, appearance });
  await show(page, [
    stat('glass', 0, 0, { style: 'glass' }), stat('round', 3, 0, { radius: 24, shadow: false }), stat('ink', 6, 0, { textColor: '#00ff00', font: 'serif' }),
    stat('see-through', 9, 0, { useGlobalFill: false, widgetFill: 40 }),
    { id: 'note', type: 'note', x: 0, y: 2, w: 3, h: 2, options: { text: 'Note', color: '#22c55e' } },
    key('glass-key', 3, { y: 2, h: 2, appearance: { style: 'glass' } }), key('colour-key', 6, { y: 2, h: 2, appearance: { controlColor: '#2563eb', controlFill: 100 } }),
  ]);
  expect(await css(wid(page, 'glass'), 'backgroundImage')).toContain('linear-gradient(145deg');
  expect(await css(wid(page, 'glass'), 'boxShadow')).toContain('30px');
  expect(await css(wid(page, 'round'), 'borderRadius')).toBe('24px');
  expect(await css(wid(page, 'round'), 'boxShadow')).toBe('none');
  expect(await css(wid(page, 'ink').locator('.t-val b'), 'webkitTextFillColor')).toBe('rgb(0, 255, 0)');
  expect(await css(wid(page, 'ink').locator('.t-val b'), 'fontFamily')).toContain('serif');
  expect(await css(wid(page, 'see-through'), 'backgroundColor')).toBe('rgba(34, 36, 40, 0.4)');
  const note = wid(page, 'note');
  expect(await css(note, 'backgroundImage') + await css(note, 'backgroundColor')).not.toContain('34, 36, 40');
  expect(await css(wid(page, 'glass-key').locator('.key'), 'backgroundImage')).toContain('linear-gradient(150deg');
  expect(await css(wid(page, 'colour-key').locator('.key'), 'backgroundColor')).toBe('rgb(37, 99, 235)');
  expect(await css(wid(page, 'colour-key').locator('.key'), 'backgroundImage')).toBe('none');
});

test('a borderless widget is printed on the metal in dark ink, and stays light on a picture', async ({ page }) => {
  await show(page, [{ id: 'free', type: 'label', x: 0, y: 0, w: 4, h: 2, options: { text: 'Desk' }, appearance: { style: 'borderless' } },
    { id: 'cpu', type: 'stat', x: 4, y: 0, w: 4, h: 2, options: { metric: 'cpu' }, appearance: { style: 'borderless' } }]);
  expect(await css(wid(page, 'free'), 'backgroundColor')).toBe('rgba(0, 0, 0, 0)');
  const ink = () => css(wid(page, 'free'), 'color');
  expect(await ink()).toBe('rgb(20, 21, 24)');
  expect(await css(wid(page, 'cpu').locator('.t-label'), 'color')).toBe('rgb(20, 21, 24)');
  await page.evaluate(() => { const bg = document.createElement('div'); bg.className = 'page-bg'; document.querySelector('.page').prepend(bg); });
  expect(await ink()).toBe('rgb(241, 238, 228)');
});
