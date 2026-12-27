const { test, expect } = require('@playwright/test');

// A text corrected in Settings › System › Translations shows in a widget that writes the text only once, when it is
// built (#2578): the correction arrives while the panel is open, and nothing else about the layout changes.
test('a corrected translation shows in a widget that writes its text once', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(() => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({
      ...cfg, display: { ...(cfg.display || {}), language: 'es' }, rules: [], shortcuts: [],
      pages: [{ id: 'gh', title: 'GitHub', icon: '', enabled: true, widgets: [{ id: 'g', type: 'github', x: 0, y: 0, w: 12, h: 8, options: {} }] }],
    }));
  });
  await page.reload();
  const head = (text) => page.locator('.w-github .gh-sec').filter({ hasText: text });
  await expect(head('Mis solicitudes de pull')).toHaveCount(1);
  await page.evaluate(async () => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config'));
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, translations: { es: { 'tp:My pull requests': 'Mis pull requests' } } }));
    await (await import('/panel/main.js')).loadConfig();
  });
  await expect.poll(() => page.evaluate(() => window.PhoneBoxI18n.tp('My pull requests'))).toBe('Mis pull requests');
  await expect(head('Mis pull requests')).toHaveCount(1);
  await expect(head('Mis solicitudes de pull')).toHaveCount(0);
});
