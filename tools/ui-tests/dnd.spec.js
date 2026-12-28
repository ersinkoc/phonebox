const { test, expect } = require('@playwright/test');

// The do-not-disturb widget: one button that flips the computer's own do-not-disturb mode, and a
// status line the platform answers. The demo pretends to be GNOME: the state reads back, POST flips it.
async function show(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en', ...display },
      pages: [{ id: 's', title: 'Computer', widgets: [{ id: 'd', type: 'dnd', x: 0, y: 0, w: 3, h: 2, options: {} }] }] }));
  }, { display });
  await page.goto('/panel/');
}

test('the widget shows the state and the button flips it', async ({ page }) => {
  await show(page);
  const status = page.locator('.dnd-status');
  const btn = page.locator('.dnd-btn');
  await expect(status).toHaveText('Do not disturb: off');
  await expect(btn).toBeEnabled();
  await btn.click();
  await expect(status).toHaveText('Do not disturb: on');
  await btn.click();
  await expect(status).toHaveText('Do not disturb: off');
  // the title comes from the widget's own label
  await expect(page.locator('.s-label', { hasText: 'Do not disturb' })).toBeVisible();
});

test('the status and the button are translated like every other label', async ({ page }) => {
  await show(page, { language: 'de' });
  await expect(page.locator('.dnd-status')).toHaveText('Nicht stören: aus');
  await expect(page.locator('.dnd-btn')).toHaveText('Umschalten');
  await expect(page.locator('.s-label', { hasText: 'Nicht stören' })).toBeVisible();
});

test('a platform without a switch disables the button and says so', async ({ page }) => {
  // the agent answers no switch: the widget must not fail silently
  await page.addInitScript(() => { window.__demoDndNoSwitch = true; });
  await show(page);
  await expect(page.locator('.dnd-status')).toHaveText('This platform has no command-line do-not-disturb switch');
  await expect(page.locator('.dnd-btn')).toBeDisabled();
});