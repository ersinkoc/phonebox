// The Now playing widget's Look: the cover behind everything, or all in one row.
const { test, expect } = require('@playwright/test');

async function open(page, widgets, display = {}, dir = '') {
  await page.setViewportSize({ width: 900, height: 420 });
  await page.goto('/panel/style.css');
  await page.evaluate(([widgets, display]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [],
    display: { idleReturnSec: 0, ...display }, pages: [{ id: 'p', title: 'P', enabled: true, widgets }] })), [widgets, display]);
  await page.goto('/panel/');
  await expect(page.locator('[data-wid="w0"] .m-title')).toHaveText('Midnight Circuit');
  if (dir) await page.evaluate((d) => { document.documentElement.dir = d; }, dir);
}
const player = (look, w, h, more = {}) => ({ id: 'w0', type: 'media', x: 0, y: 0, w, h, options: { look, ...more } });

for (const look of ['cover', 'row']) for (const dir of ['ltr', 'rtl']) for (const [w, h] of [[4, 2], [6, 2], [5, 4], [12, 6]]) {
  test(`${look}, ${dir}, ${w} by ${h}: title and buttons are inside the card and apart`, async ({ page }) => {
    await open(page, [player(look, w, h)], {}, dir);
    const found = await page.locator('[data-wid="w0"]').evaluate((el) => {
      const room = el.getBoundingClientRect(), box = (s) => el.querySelector(s).getBoundingClientRect();
      const parts = ['.m-title', '.m-artist', '[data-media=playpause]', '[data-media=next]'];
      const out = parts.filter((s) => { const r = box(s); return !r.width || r.left < room.left - 1 || r.right > room.right + 1 || r.top < room.top - 1 || r.bottom > room.bottom + 1; });
      const range = document.createRange(); range.selectNodeContents(el.querySelector('.m-title'));
      const [a, clip, b] = [range.getBoundingClientRect(), box('.m-title'), box('[data-media=playpause]')];
      const left = Math.max(a.left, clip.left), right = Math.min(a.right, clip.right);
      return { out, over: left < b.right && right > b.left && clip.top < b.bottom && clip.bottom > b.top };
    });
    expect(found).toEqual({ out: [], over: false });
  });
}

test('cover: small text stays readable on a white cover, in a light theme too', async ({ page }) => {
  await open(page, [player('cover', 6, 4)], { theme: 'white' });
  const ratio = await page.locator('[data-wid="w0"]').evaluate((el) => {
    const lin = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
    const lum = (c) => { const [r, g, b] = c.match(/[\d.]+/g).map(Number); return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b); };
    const shade = Math.min(...[...getComputedStyle(el.querySelector('.art-wrap'), '::after').backgroundImage.matchAll(/rgba\(0, 0, 0, ([\d.]+)\)/g)].map((m) => +m[1]));
    const ground = lin(255 * (1 - shade));
    return Math.min(...['.m-app', '.m-title', '.m-artist', '.m-dur'].map((s) => (lum(getComputedStyle(el.querySelector(s)).color) + 0.05) / (ground + 0.05)));
  });
  expect(ratio).toBeGreaterThanOrEqual(4.5);
});

test('on an e-ink screen the cover is left out, also when that is switched on later', async ({ page }) => {
  await open(page, [player('cover', 6, 4)]);
  const cover = page.locator('[data-wid="w0"] .art-wrap'), ink = () => page.locator('[data-wid="w0"] .m-artist').evaluate((el) => getComputedStyle(el).color);
  await expect(cover).toBeVisible();
  const over = await ink();
  await page.evaluate(() => document.body.classList.add('e-ink'));
  await expect(cover).toBeHidden();
  expect(await ink()).not.toBe(over);
});
