const { test, expect } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

// The custom font (Appearance › Font), against the demo (which passes a config's customFont through; the file is
// mocked with a font the panel ships).
const FONT = fs.readFileSync(path.resolve(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'assets', 'www', 'fonts', 'JetBrainsMono.ttf'));
const loaded = (page) => page.evaluate(() => [...document.fonts].some((f) => f.family.replace(/"/g, '') === 'PB Custom' && f.status === 'loaded'));

async function show(page, config = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((config) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: [
        { id: 'note', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Font sample' } },
        { id: 'plain', type: 'note', x: 6, y: 0, w: 6, h: 6, options: { text: 'Original' }, appearance: { font: 'default' } }] }],
      ...config, display: { idleReturnSec: 0, ...(config.display || {}) } }));
  }, config);
  await page.goto('/panel/');
  await expect(page.locator('.w-note').first()).toBeVisible();
}

test('without an uploaded font, Custom font keeps the original font and asks for nothing', async ({ page }) => {
  const asked = [];
  await page.route('**/agent/api/font*', (route) => { asked.push(route.request().url()); route.fulfill({ status: 404 }); });
  await show(page, { display: { appearance: { font: 'custom' } } });
  const note = page.locator('.w-note').first();
  await expect(note).toHaveClass(/has-widget-font/);
  // the family is named, with the original stack behind it
  expect(await note.evaluate((el) => getComputedStyle(el).fontFamily)).toMatch(/^"?PB Custom"?, Roboto/);
  expect(await loaded(page)).toBe(false);
  expect(asked).toEqual([]);
});

test('an uploaded font is fetched with its revision and the panel header, and used where Font is Custom', async ({ page }) => {
  const asked = [];
  await page.route('**/agent/api/font*', (route) => { asked.push(route.request()); route.fulfill({ body: FONT, contentType: 'font/ttf' }); });
  // a revision past 2^53, and negative: it is text, as a JavaScript number its last digits would be lost
  await show(page, { customFont: { rev: '-9019088123725100162', variable: true }, display: { appearance: { font: 'custom' } } });
  await expect.poll(() => loaded(page)).toBe(true);
  expect(asked).toHaveLength(1);
  expect(asked[0].url()).toContain('/agent/api/font?v=-9019088123725100162');
  expect(asked[0].headers()['x-phonebox-panel']).toBe('1');
  // a variable font covers every weight, so bold is not drawn from the regular one
  expect(await page.evaluate(() => [...document.fonts].find((f) => f.family.replace(/"/g, '') === 'PB Custom').weight)).toBe('1 1000');
  expect(await page.locator('.w-note').first().evaluate((el) => getComputedStyle(el).fontFamily)).toMatch(/^"?PB Custom"?,/);
  // a widget with a font of its own keeps it
  await expect(page.locator('.w-note').nth(1)).not.toHaveClass(/has-widget-font/);
});

test('a font that is not variable is registered as one regular weight', async ({ page }) => {
  await page.route('**/agent/api/font*', (route) => route.fulfill({ body: FONT, contentType: 'font/ttf' }));
  await show(page, { customFont: { rev: '7', variable: false }, display: { appearance: { font: 'custom' } } });
  await expect.poll(() => loaded(page)).toBe(true);
  expect(await page.evaluate(() => [...document.fonts].find((f) => f.family.replace(/"/g, '') === 'PB Custom').weight)).toBe('normal');
});

test('a font that cannot be read leaves the original font', async ({ page }) => {
  await page.route('**/agent/api/font*', (route) => route.fulfill({ body: Buffer.from('not a font'), contentType: 'font/ttf' }));
  await show(page, { customFont: { rev: '8', variable: false }, display: { appearance: { font: 'custom' } } });
  await expect(page.locator('.w-note').first()).toHaveClass(/has-widget-font/);
  await page.waitForTimeout(500);
  expect(await loaded(page)).toBe(false);
});

test('choosing Custom font shows the file picker right under Font', async ({ page }) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  const editor = page.locator('#appearanceSettings');
  await expect(editor.locator('.custom-font-controls')).toHaveCount(0);
  const font = editor.getByRole('combobox', { name: 'Font', exact: true });
  await font.selectOption('custom');
  await expect(editor.getByRole('combobox', { name: 'Font', exact: true })).toHaveValue('custom');
  const controls = editor.locator('.custom-font-controls');
  await expect(controls.getByRole('button', { name: 'Choose a font file…', exact: true })).toBeVisible();
  // the demo has no font: nothing to remove, and it says so
  await expect(controls.locator('.custom-font-remove')).toBeHidden();
  await expect(controls.locator('.custom-font-none')).toBeVisible();
  // another font needs no file
  await editor.getByRole('combobox', { name: 'Font', exact: true }).selectOption('mono');
  await expect(editor.locator('.custom-font-controls')).toHaveCount(0);
});
