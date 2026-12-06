const { test, expect } = require('@playwright/test');

const bg = (page) => page.evaluate(() => getComputedStyle(document.body).backgroundColor);
const LIGHT = 'rgb(244, 245, 247)';
const DARK = 'rgb(12, 14, 18)';

async function open(page, scheme, saved) {
  await page.emulateMedia({ colorScheme: scheme });
  await page.goto('/settings/');
  await page.evaluate((saved) => { if (saved) localStorage.setItem('pb-color-scheme', saved); else localStorage.removeItem('pb-color-scheme'); }, saved);
  await page.reload();
  await page.waitForFunction(() => typeof cfg === 'object' && cfg);
}

test('the settings page follows the system color scheme until one is chosen', async ({ page }) => {
  await open(page, 'dark', null);
  expect(await bg(page)).toBe(DARK);
  await expect(page.locator('#themeSel')).toHaveValue('auto');
  await open(page, 'light', null);
  expect(await bg(page)).toBe(LIGHT);
});

test('choosing Light or Dark overrides the system and is remembered', async ({ page }) => {
  await open(page, 'dark', null);
  await page.locator('#themeSel').selectOption('light');
  expect(await bg(page)).toBe(LIGHT);
  await page.reload();
  await expect(page.locator('#themeSel')).toHaveValue('light');
  expect(await bg(page)).toBe(LIGHT);

  await open(page, 'light', null);
  await page.locator('#themeSel').selectOption('dark');
  expect(await bg(page)).toBe(DARK);
  await page.reload();
  expect(await bg(page)).toBe(DARK);
});

test('Follow system clears the choice', async ({ page }) => {
  await open(page, 'dark', 'light');
  expect(await bg(page)).toBe(LIGHT);
  await page.locator('#themeSel').selectOption('auto');
  expect(await bg(page)).toBe(DARK);
  expect(await page.evaluate(() => localStorage.getItem('pb-color-scheme'))).toBeNull();
});

// The phone panel: the Theme "Follow system" choice picks White in light mode and the default dark theme otherwise.
for (const [scheme, theme] of [['light', 'white'], ['dark', 'default']]) {
  test(`the panel's Follow system theme is ${theme} when the system is ${scheme}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto('/panel/style.css');
    await page.evaluate(() => {
      localStorage.clear();
      localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { idleReturnSec: 0, theme: 'system' },
        pages: [{ id: 'p', title: 'P', widgets: [{ id: 'note', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Hi' } }] }] }));
    });
    await page.goto('/panel/');
    await expect(page.locator('.w-note').first()).toBeVisible();
    await expect(page.locator('body')).toHaveAttribute('data-theme', theme);
    // and it follows the system while the panel is open
    await page.emulateMedia({ colorScheme: scheme === 'light' ? 'dark' : 'light' });
    await expect(page.locator('body')).toHaveAttribute('data-theme', scheme === 'light' ? 'default' : 'white');
  });
}
