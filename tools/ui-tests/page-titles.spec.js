// A page title the user typed in Settings › Pages stays exactly as typed, also when it happens to be a
// word of the catalog; a template page's title is the panel's own, so the panel shows it in the interface
// language. The two are told apart by p.titleTyped, which the Settings title input sets when the user types.
const { test, expect } = require('@playwright/test');

test('a typed page title stays as typed while a template title follows the language', async ({ page }) => {
  // the panel starts in zh-Hant, where "Clock" is a catalog word
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'zh-Hant' },
      pages: [
        { id: 'tpl', title: 'Clock', enabled: true, widgets: [] }, // a template page's title: no flag
        { id: 'typed', title: 'Clock', titleTyped: true, enabled: true, widgets: [] }, // the same words, typed
      ],
    }));
  });
  await page.goto('/panel/');
  const translated = await page.evaluate(() => window.PhoneBoxI18n.tp('Clock'));
  expect(translated).not.toBe('Clock'); // the catalog really translates the word, or this proves nothing
  const labels = await page.locator('.dot .dot-nm').allTextContents();
  expect(labels[0]).toBe(translated); // the template page's title follows the language
  expect(labels[1]).toBe('Clock'); // the typed title stays exactly as typed
});
