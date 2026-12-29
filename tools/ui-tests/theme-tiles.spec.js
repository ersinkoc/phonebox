// The Tiles theme: every colour comes from one accent. Contrast is measured on what the engine gives, for many accents.
const { test, expect } = require('@playwright/test');

async function show(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((display) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false },
      display: { idleReturnSec: 0, theme: 'tiles', ...display },
      pages: [{ id: 'a', title: 'A', widgets: [
        { id: 'gauge', type: 'gauge', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'volume', type: 'volume', x: 4, y: 0, w: 4, h: 3, options: {} },
        { id: 'mixer', type: 'audio-mixer', x: 8, y: 0, w: 4, h: 3, options: {} },
      ] }] }));
  }, display);
  await page.goto('/panel/');
  await expect(page.locator('.w-gauge')).toBeVisible();
}
const root = (page, name) => page.evaluate((name) => document.documentElement.style.getPropertyValue(name), name);

for (const light of [false, true]) test(`text stays readable whatever the accent: ${light ? 'light' : 'dark'}`, async ({ page }) => {
  await page.goto('/panel/style.css');
  const low = await page.evaluate(async (light) => {
    const { tilesPalette, contrast } = await import('/panel/theme-engine.js');
    const steps = ['00', '40', '80', 'c0', 'ff'], bad = [];
    for (const r of steps) for (const g of steps) for (const b of steps) {
      const p = tilesPalette('#' + r + g + b, light);
      const need = [['text', 'tile', 7], ['text', 'raise', 7], ['muted', 'tile', 4.5], ['muted', 'raise', 4.5], ['dim', 'tile', 4.5],
        ['accentHi', 'tile', 4.5], ['accentHi', 'raise', 4.5], ['onAccent', 'accent', 4.5], ['level', 'tile', 3]];
      for (const [a, on, least] of need) if (contrast(p[a], p[on]) < least) bad.push(`#${r}${g}${b} ${a} on ${on}: ${contrast(p[a], p[on]).toFixed(2)}`);
    }
    return bad;
  }, light);
  expect(low).toEqual([]);
});

test('a gauge and the page take the picked accent from the first drawing', async ({ page }) => {
  await show(page, { accent: '#2563eb' });
  const accent = await root(page, '--accent');
  const [r, , b] = accent.match(/\d+/g).map(Number);
  expect(b).toBeGreaterThan(r);
  expect(await page.locator('.w-gauge').evaluate((el) => el.style.getPropertyValue('--q'))).toBe(accent);
});

test('another theme gets its own colours back', async ({ page }) => {
  await show(page);
  expect(await root(page, '--bg')).toMatch(/^#/);
  await show(page, { theme: 'graphite' });
  for (const name of ['--bg', '--card-rgb', '--text', '--tl-accent']) expect(await root(page, name)).toBe('');
});

test('the sun decides from the place alone, in the polar summer and winter too', async ({ page }) => {
  await page.goto('/panel/style.css');
  const up = await page.evaluate(async () => {
    const { sunIsUp } = await import('/panel/theme-engine.js');
    const at = (iso, lat, lon) => sunIsUp(Date.parse(iso), lat, lon);
    return [
      // London, 21 March 2026: up 06:02, down 18:14 UTC
      at('2026-03-21T05:55Z', 51.5, -0.13), at('2026-03-21T06:10Z', 51.5, -0.13), at('2026-03-21T18:08Z', 51.5, -0.13), at('2026-03-21T18:22Z', 51.5, -0.13),
      // Sydney at its noon and its midnight, Tromso at midsummer midnight and midwinter noon
      at('2026-06-21T02:00Z', -33.87, 151.2), at('2026-06-21T14:00Z', -33.87, 151.2), at('2026-06-21T23:00Z', 69.65, 18.96), at('2026-12-21T11:00Z', 69.65, 18.96),
    ];
  });
  expect(up).toEqual([false, true, true, false, true, false, true, false]);
});

test('Settings offers light or dark for the Tiles theme only', async ({ page }) => {
  await page.goto('/settings/#general');
  const theme = page.locator('select[data-bind="display.theme"]'), side = page.locator('#themeModeField');
  await theme.selectOption('graphite');
  await expect(side).toHaveJSProperty('hidden', true);
  await theme.selectOption('tiles');
  await expect(side).toHaveJSProperty('hidden', false);
  await expect(side.locator('option')).toHaveCount(4);
});

test('the phone can switch sides while the page is open', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' });
  await show(page, { themeMode: 'system' });
  const body = page.locator('body'), gauge = page.locator('.w-gauge');
  await expect(body).toHaveAttribute('data-theme', 'white');
  const card = () => gauge.evaluate((el) => getComputedStyle(el).backgroundColor);
  const light = await card(), arc = await gauge.evaluate((el) => el.style.getPropertyValue('--q'));
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(body).toHaveAttribute('data-theme', 'tiles');
  expect(await card()).not.toBe(light);
  await expect.poll(() => gauge.evaluate((el) => el.style.getPropertyValue('--q'))).not.toBe(arc);
});

test('two accents that differ only in their readable shade repaint the gauge', async ({ page }) => {
  await show(page, { themeMode: 'light', accent: '#007878' });
  const [arc, accent] = await page.evaluate(async () => {
    const { cfg, buildLayout, applyDisplay } = await import('/panel/main.js');
    cfg.display.accent = '#008080';
    buildLayout(); applyDisplay();
    return [document.querySelector('.w-gauge').style.getPropertyValue('--q'), document.documentElement.style.getPropertyValue('--accent')];
  });
  expect(arc).toBe(accent);
});

test('by the sun: the place the phone reports comes before the saved city', async ({ page }) => {
  await page.addInitScript(() => {
    const noon = (12 - new Date().getUTCHours() - new Date().getUTCMinutes() / 60) * 15; // where the sun is highest now
    window.noon = noon;
    window.Android = { weatherLocation: () => JSON.stringify(window.nowhere ? null : { lat: 0, lon: noon > 180 ? noon - 360 : noon }) };
  });
  await show(page, { themeMode: 'sun' });
  const side = () => page.evaluate(async () => {
    const { cfg, buildLayout, applyDisplay } = await import('/panel/main.js');
    cfg.weather = { city: 'Elsewhere', lat: 0, lon: window.noon > 0 ? window.noon - 180 : window.noon + 180 }; // midnight there
    buildLayout(); applyDisplay();
    return document.body.dataset.theme;
  });
  expect(await side()).toBe('white');
  await page.evaluate(() => { window.nowhere = true; });
  expect(await side()).toBe('tiles');
});

for (const themeMode of ['dark', 'light']) test(`the start button of the timer and a ticked box are easy to see: ${themeMode}`, async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate((themeMode) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, display: { idleReturnSec: 0, theme: 'tiles', themeMode },
    pages: [{ id: 'a', title: 'A', widgets: [{ id: 'p', type: 'pomodoro', x: 0, y: 0, w: 4, h: 6, options: {} }, { id: 'c', type: 'checklist', x: 4, y: 0, w: 4, h: 6, options: { items: 'One\nTwo' } }] }] })); }, themeMode);
  await page.goto('/panel/');
  await page.locator('.w-checklist .cl-i').first().click();
  await expect(page.locator('.cl-i.done')).toHaveCount(1);
  for (const part of ['.w-pomodoro .pb.main', '.cl-i.done .cl-box']) {
    const ratio = await page.locator(part).evaluate(async (el) => {
      const { contrast } = await import('/panel/theme-engine.js');
      const hex = (c) => '#' + c.match(/\d+/g).slice(0, 3).map((v) => Number(v).toString(16).padStart(2, '0')).join('');
      return contrast(hex(getComputedStyle(el).color), hex(getComputedStyle(el).backgroundColor));
    });
    expect(ratio, part).toBeGreaterThanOrEqual(4.5);
  }
});

test('Settings shows Dark while the settings file has no side yet', async ({ page }) => {
  await page.goto('/settings/#general');
  await page.locator('select[data-bind="display.theme"]').selectOption('tiles');
  await expect(page.locator('#themeMode')).toHaveValue('dark');
});
