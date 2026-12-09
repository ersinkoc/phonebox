const { test, expect } = require('@playwright/test');

const panelConfig = (language) => ({
  display: { language, idleReturnSec: 0 }, night: { enabled: false }, rules: [], shortcuts: [],
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'breathe', type: 'breathe', x: 0, y: 0, w: 5, h: 3 }] }],
});

test('the first panel layout loads only its language and English fallback', async ({ page }) => {
  await page.addInitScript((cfg) => {
    localStorage.setItem('cfg', JSON.stringify(cfg));
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
    const observer = new MutationObserver(() => {
      const widget = document.querySelector('.br-w');
      if (widget) { window.firstWidgetText = widget.textContent; observer.disconnect(); }
    });
    observer.observe(document, { childList: true, subtree: true });
  }, panelConfig('de'));
  const translations = [];
  page.on('request', (request) => {
    const pathname = new URL(request.url()).pathname;
    if (/\/(?:locale-[^/]+|i18n|panel-locales\/[^/]+)\.js$/.test(pathname)) translations.push(pathname);
  });

  await page.goto('/panel/');
  await expect(page.locator('.br-w')).toHaveText('Tippen zum Starten');
  expect(await page.evaluate(() => window.firstWidgetText)).toBe('Tippen zum Starten');
  expect(translations.sort()).toEqual(['/panel/panel-locales/de.js', '/panel/panel-locales/en.js']);
});

test('a panel language change loads the new dictionary and updates direction', async ({ page }) => {
  await page.addInitScript((cfg) => {
    localStorage.setItem('cfg', JSON.stringify(cfg));
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
  }, panelConfig('en'));
  await page.goto('/panel/');
  await expect(page.locator('.br-w')).toHaveText('Tap to start');
  const arabic = page.waitForResponse('**/panel-locales/ar.js');
  await page.evaluate((cfg) => {
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
    window.PhoneBoxDemo.emit('refresh');
  }, panelConfig('ar'));
  expect((await arabic).ok()).toBe(true);
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
  await expect(page.locator('.br-w')).toHaveText(/[^\x00-\x7f]/);
});
