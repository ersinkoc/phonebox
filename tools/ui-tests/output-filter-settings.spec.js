const { test, expect } = require('@playwright/test');

test('output visibility is saved, affects widget state, and can be restored', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.setItem('pb-demo-config', JSON.stringify({
    night: { enabled: false }, shortcuts: [], display: { idleReturnSec: 0 },
    controls: { actions: [], profiles: [], hiddenOutputs: ['unplugged'] },
    pages: [{ id: 'p', title: 'P', widgets: [] }],
  })));
  await page.goto('/settings/#general');
  const settings = page.locator('#controlSettings');
  const speakers = settings.getByRole('checkbox', { name: 'Desk speakers' });
  const headphones = settings.getByRole('checkbox', { name: 'Headphones' });
  await expect(speakers).toBeChecked();
  await expect(headphones).toBeChecked();
  await expect(settings.getByRole('checkbox', { name: /unplugged/ })).not.toBeChecked();
  await headphones.uncheck();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  const shown = await page.evaluate(async () => (await (await fetch('/api/controls/state')).json()).audio.devices.map(d => d.id));
  expect(shown).toContain('speaker');
  expect(shown).toContain('mic');
  expect(shown).not.toContain('headphones');
  await expect(headphones).not.toBeChecked();
  await headphones.check();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  const restored = await page.evaluate(async () => (await (await fetch('/api/controls/state')).json()).audio.devices.map(d => d.id));
  expect(restored).toContain('headphones');
});
