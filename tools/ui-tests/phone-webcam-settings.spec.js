const { test, expect } = require('@playwright/test');

test('Windows 11 settings offer the connected camera setup', async ({ page }) => {
  await page.goto('/settings/#s/device/phoneWebcam');
  const card = page.locator('#phoneWebcamCard');
  await expect(card).toBeVisible();
  await expect(card.getByRole('heading')).toHaveText('Phone webcam');
  await expect(card.getByRole('link', { name: 'Open Mobile devices' }))
    .toHaveAttribute('href', 'ms-settings:mobile-devices');
  await expect(card).toContainText('Use as connected camera');
  await expect(card).toContainText('Android 10');
});

test('the webcam setup entry is hidden when Windows Connected Camera is unavailable', async ({ page }) => {
  await page.addInitScript(() => { window.__demoPhoneWebcam = false; });
  await page.goto('/settings/#s/device/phoneWebcam');
  await expect(page.locator('#phoneWebcamCard')).toBeAttached();
  await expect(page.locator('#phoneWebcamCard')).toBeHidden();
  await expect(page.locator('#nav a[data-slug="phoneWebcam"]')).toBeHidden();
  await expect(page.locator('#general .card:visible')).toHaveCount(1);
});
