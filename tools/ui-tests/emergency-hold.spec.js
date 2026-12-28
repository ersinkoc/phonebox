// "Hold to activate" for Emergency mute and Mics off, camera off (#2686): off unless the widget's option
// says so, and a press let go early never mutes anything.
const { test, expect } = require('@playwright/test');

async function show(page, options) {
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'controls', title: 'Controls', widgets: [
        { id: 'privacy', type: 'mics-camera-off', x: 0, y: 0, w: 6, h: 6, options },
      ] }] }));
  }, options);
  await page.goto('/panel/');
  await expect(page.locator('body')).not.toHaveClass(/night/);
}

const muted = (page) => page.evaluate(async () => {
  const state = await (await fetch('/agent/api/controls/state')).json();
  return state.audio.devices.filter((d) => d.direction === 'input').every((d) => d.muted);
});

test('with the option off, one tap mutes as before and no caption is shown', async ({ page }) => {
  await show(page, {});
  await expect(page.locator('.deck-caption')).toHaveCount(0);
  await page.getByRole('button', { name: 'Mute microphones + stop OBS camera' }).click();
  await expect(page.locator('#toast')).toHaveClass(/\bon\b/);
  expect(await muted(page)).toBe(true);
});

test('a short press does nothing, and a long one mutes exactly once', async ({ page }) => {
  await show(page, { longPress: true });
  const button = page.getByRole('button', { name: 'Mute microphones + stop OBS camera' });
  await expect(page.locator('.deck-caption')).toHaveText('Hold to activate');

  await button.dispatchEvent('pointerdown');
  await page.waitForTimeout(200);
  await button.dispatchEvent('pointerup');
  await page.waitForTimeout(500);
  expect(await muted(page)).toBe(false);
  await expect(page.locator('#toast')).not.toHaveClass(/\bon\b/);

  await button.dispatchEvent('pointerdown');
  await page.waitForTimeout(700);
  expect(await muted(page)).toBe(true);

  // still held: it must not run a second time
  await page.waitForTimeout(700);
  await button.dispatchEvent('pointerup');
  await expect(page.locator('#toast')).toHaveClass(/\bok\b/);
});

test('the caption follows the panel language', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'de' },
      pages: [{ id: 'controls', title: 'Controls', widgets: [
        { id: 'privacy', type: 'mics-camera-off', x: 0, y: 0, w: 6, h: 6, options: { longPress: true } },
      ] }] }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.deck-caption')).toHaveText('Zum Auslösen gedrückt halten');
});
