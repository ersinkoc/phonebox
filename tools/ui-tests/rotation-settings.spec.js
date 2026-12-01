const { test, expect } = require('@playwright/test');

// Rotation page picker: enabling needs two runnable pages, subsets persist.
async function general(page) {
  await page.goto('/settings/');
  await page.getByRole('link', { name: 'General' }).click();
  await expect(page.locator('#rotationPages')).toBeVisible();
}

test('enabling rotation needs two enabled pages', async ({ page }) => {
  await general(page);
  await page.evaluate(() => {
    cfg.pages.filter((p) => p.id).forEach((p, i) => { p.enabled = i < 1; });
    renderPageEditor(); changed();
  });
  await page.locator('#rotationEnabledChk').click();
  await expect(page.locator('#toast')).toContainText('at least two pages');
  expect(await page.evaluate(() => !!cfg.display.rotationEnabled)).toBe(false);
  await page.evaluate(() => {
    cfg.pages.filter((p) => p.id).forEach((p, i) => { p.enabled = i < 2; });
    renderPageEditor(); changed();
  });
  await page.locator('#rotationEnabledChk').click();
  expect(await page.evaluate(() => !!cfg.display.rotationEnabled)).toBe(true);
  await page.screenshot({ path: '/tmp/rot-toggle.png' });
});

test('a custom subset persists and rechecking all clears it', async ({ page }) => {
  await general(page);
  const ids = await page.evaluate(() => cfg.pages.filter((p) => p.id).map((p) => p.id));
  expect(ids.length).toBeGreaterThanOrEqual(4);
  const box = page.locator('#rotationPages');
  const checks = box.locator('input[type="checkbox"]');
  for (let i = 2; i < ids.length; i++) await checks.nth(i).uncheck();
  await expect.poll(async () => page.evaluate(() => cfg.display.rotationPages), { timeout: 5000 }).toEqual(ids.slice(0, 2));
  for (let i = 2; i < ids.length; i++) await checks.nth(i).check();
  await expect.poll(async () => page.evaluate(() => cfg.display.rotationPages ?? null), { timeout: 5000 }).toBeNull();
});
