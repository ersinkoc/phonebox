const { test, expect } = require('@playwright/test');

// The Google Colab widget: the tier line and one row per assigned runtime, from the demo's pretend
// sign-in. The widget never sees a token; a not-signed-in account says to connect in desktop settings.
async function show(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en', ...display },
      pages: [{ id: 's', title: 'AI', widgets: [{ id: 'c', type: 'colab', x: 0, y: 0, w: 3, h: 3, options: {} }] }] }));
  }, { display });
  await page.goto('/panel/');
}

test('the widget shows the tier and the assigned runtimes', async ({ page }) => {
  await show(page);
  await expect(page.locator('.colab-status')).toHaveText('Colab: Pro');
  await expect(page.locator('.colab-row')).toHaveText(['L4 GPU']);
  await expect(page.locator('.s-label', { hasText: 'Google Colab' })).toBeVisible();
});

test('the rows are translated like every other label', async ({ page }) => {
  await page.addInitScript(() => { window.__demoColabNoRuntimes = true; });
  await show(page, { language: 'de' });
  await expect(page.locator('.colab-status')).toHaveText('Colab: Free');
  // the product tier name stays; the sentence around it is translated
  await expect(page.locator('.colab-row')).toHaveText('Keine Colab-Runtime zugewiesen');
});

test('an account that is not signed in says to connect in desktop settings', async ({ page }) => {
  await page.addInitScript(() => { window.__demoColabDisconnected = true; });
  await show(page, { language: 'es' });
  await expect(page.locator('.colab-status')).toHaveText('Conecta Colab en los ajustes del escritorio');
  await expect(page.locator('.colab-row')).toHaveCount(0);
});

test('no assigned runtime is said, not left blank', async ({ page }) => {
  await page.addInitScript(() => { window.__demoColabNoRuntimes = true; });
  await show(page);
  await expect(page.locator('.colab-status')).toHaveText('Colab: Free');
  await expect(page.locator('.colab-row')).toHaveText('No Colab runtime assigned');
});