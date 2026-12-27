// The macro editor lists the conditions on what the computer is doing (#2588), in the settings page's language.
const { test, expect } = require('@playwright/test');

for (const [language, words] of [['en', 'More conditions'], ['de', 'Weitere Bedingungen']]) {
  test(`the macro editor lists the newer conditions (${language})`, async ({ page }) => {
    await page.addInitScript((c) => localStorage.setItem('pb-demo-config', c), JSON.stringify({
      display: { language, theme: 'default' }, pages: [], night: { enabled: false },
      shortcuts: [{ id: 'macro', label: 'Macro', cmd: 'builtin:macro', steps: ['wait:1'] }],
    }));
    await page.goto('/settings/#shortcuts');
    await page.locator('#deck .key:not(.add)').filter({ hasText: 'Macro' }).click();
    const line = page.locator('.hint', { hasText: words });
    await expect(line).toBeVisible();
    for (const condition of ['app-in-front:', 'mic', 'camera', 'time:22:00-07:00', 'obs-recording']) await expect(line).toContainText(condition);
  });
}
