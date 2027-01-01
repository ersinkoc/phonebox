const { test, expect } = require('@playwright/test');

// The do-not-disturb binding (#2754) is a control of the Focus profiles widget: its button shows the desktop's own state.
test('a do-not-disturb binding shows on Focus profiles with its state and can be pressed', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      controls: { actions: [{ id: 'quiet', label: 'Quiet desk', kind: 'dnd', enabled: true }] },
      pages: [{ id: 'controls', title: 'Controls', widgets: [{ id: 'focus', type: 'focus-profile', x: 0, y: 0, w: 12, h: 6 }] }] }));
  });
  await page.goto('/panel/');
  const button = page.locator('.deck-actions button', { hasText: 'Quiet desk' });
  await expect(button).toBeVisible();
  await expect(button).toBeEnabled();
  await expect(button.locator('small')).toHaveText('Off');
  const sent = page.evaluate(() => new Promise((done) => {
    const real = window.fetch;
    window.fetch = (input, init) => { const u = String(input.url || input); if (u.includes('/controls/command/action')) done(u); return real(input, init); };
  }));
  await button.click();
  expect(await sent).toContain('id=quiet');
  await expect(button.locator('small')).toHaveText('On');
});
