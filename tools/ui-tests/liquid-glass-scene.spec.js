// The Liquid Glass theme's backdrop (liquid-glass-scene.js)
const { test, expect } = require('@playwright/test');

async function show(page, display = {}, extra = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display, extra }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, display: { idleReturnSec: 0, theme: 'liquid-glass', artTint: false, ...display },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 5, h: 3 }] }], ...extra,
    }));
  }, { display, extra });
  await page.goto('/panel/');
  await expect(page.locator('.w').first()).toBeVisible();
}
const scene = (page) => page.locator('#lgScene');
const picture = (page) => scene(page).evaluate((c) => c.toDataURL());

test('the backdrop is there with the theme only', async ({ page }) => {
  await show(page);
  await expect(scene(page)).toHaveCount(1);
  expect(await page.evaluate(() => getComputedStyle(document.body, '::before').display)).toBe('none');
  await show(page, { theme: 'default' });
  await page.waitForTimeout(300);
  await expect(scene(page)).toHaveCount(0);
  expect(await page.evaluate(() => getComputedStyle(document.body, '::before').display)).not.toBe('none');
});

test('text without a card stays readable on the brightest spot, whatever the accent', async ({ page }) => {
  for (const accent of [undefined, '#ffffff', '#ffee00']) {
    await show(page, accent ? { accent } : {});
    await expect(scene(page)).toHaveCount(1);
    const contrast = await scene(page).evaluate((c) => {
      const lin = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
      const lum = (r, g, b) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
      const d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
      let top = 0;
      for (let i = 0; i < d.length; i += 4) top = Math.max(top, lum(d[i], d[i + 1], d[i + 2]));
      const probe = document.createElement('i'); probe.style.color = 'var(--dim)'; document.body.append(probe);
      const [r, g, b] = getComputedStyle(probe).color.match(/[\d.]+/g).map(Number);
      return (lum(r, g, b) + 0.05) / (top + 0.05);
    });
    expect(contrast, String(accent)).toBeGreaterThanOrEqual(4.5);
  }
});

test('it follows the ambient colour and the screen, and is left alone otherwise', async ({ page }) => {
  await show(page);
  await expect(scene(page)).toHaveCount(1);
  const first = await picture(page);
  await page.evaluate(() => { document.getElementById('lgScene').seen = true; document.documentElement.style.setProperty('--ambient', '20, 180, 90'); });
  await expect.poll(() => picture(page)).not.toBe(first);
  await page.setViewportSize({ width: 700, height: 340 });
  await expect.poll(() => scene(page).evaluate((c) => c.clientWidth)).toBe(700);
  await expect.poll(() => scene(page).evaluate((c) => Math.round(c.width / Math.min(devicePixelRatio, 1.5)))).toBe(700);
  await page.evaluate(() => { const c = document.getElementById('lgScene'); c.getContext('2d').clearRect(0, 0, c.width, c.height); });
  const cleared = await picture(page);
  await page.evaluate(() => { document.documentElement.style.setProperty('--other', '1'); document.body.classList.toggle('x'); });
  await page.waitForTimeout(300);
  expect(await picture(page)).toBe(cleared);
});

test('a wallpaper, album art colours, e-ink and safe graphics take its place', async ({ page }) => {
  await show(page);
  for (const [on, name] of [['body', 'has-wallpaper'], ['body', 'album-tint-on'], ['body', 'e-ink'], ['html', 'safe-gfx']]) {
    await expect(scene(page)).toHaveCount(1);
    await page.locator(on).evaluate((n, c) => n.classList.add(c), name);
    await expect(scene(page), name).toHaveCount(0);
    await page.locator(on).evaluate((n, c) => n.classList.remove(c), name);
  }
  await expect(scene(page)).toHaveCount(1);
});
