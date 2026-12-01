const { test, expect } = require('@playwright/test');

// The Equalizer widget: one fader per band (31 Hz to 16 kHz) in half-dB steps, a button that turns the equalizer on or
// off and one that sets every band back to 0 dB. It works on Linux (PipeWire); anywhere else it says so, as the agent does.
async function show(page, os) {
  await page.addInitScript((os) => { window.__demoOs = os; }, os);
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'controls', title: 'Controls', widgets: [{ id: 'eq', type: 'equalizer', x: 0, y: 0, w: 12, h: 6, options: {} }] }] }));
  });
  await page.goto('/panel/');
}

const fader = (page, hz) => page.getByRole('slider', { name: `${hz} Hz`, exact: true });

test('draws a fader for each of the ten bands, all at 0 dB', async ({ page }) => {
  await show(page, 'linux');
  await expect(page.getByRole('slider')).toHaveCount(10);
  for (const hz of [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]) await expect(fader(page, hz)).toHaveValue('0');
  // the labels under them are short: 1k, not 1000
  await expect(page.locator('.deck-eq-hz')).toHaveText(['31', '62', '125', '250', '500', '1k', '2k', '4k', '8k', '16k']);
});

test('a fader moves in half-dB steps and keeps its value', async ({ page }) => {
  await show(page, 'linux');
  await fader(page, 1000).fill('7'); // 7 half-dB steps: +3.5 dB
  await expect(page.locator('.deck-eq-band', { has: fader(page, 1000) }).locator('output')).toHaveText('+3.5');
  // the agent answers with the gain it kept, and the next read of the state shows the same
  await expect.poll(() => fader(page, 1000).inputValue()).toBe('7');
  await fader(page, 1000).fill('-24'); // the lowest: -12 dB
  await expect(page.locator('.deck-eq-band', { has: fader(page, 1000) }).locator('output')).toHaveText('-12');
});

test('Turn on and Turn off switch the equalizer, and Reset sets every band to 0 dB', async ({ page }) => {
  await show(page, 'linux');
  await expect(page.getByText('Equalizer off', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Turn on', exact: true }).click();
  await expect(page.getByText('Equalizer on', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Turn off', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await fader(page, 62).fill('10');
  await fader(page, 8000).fill('-6');
  await expect.poll(() => fader(page, 62).inputValue()).toBe('10');
  await page.getByRole('button', { name: 'Reset', exact: true }).click();
  for (const hz of [62, 8000]) await expect.poll(() => fader(page, hz).inputValue()).toBe('0');
  await page.getByRole('button', { name: 'Turn off', exact: true }).click();
  await expect(page.getByText('Equalizer off', { exact: true })).toBeVisible();
});

for (const os of ['windows', 'macos']) {
  test(`says it is Linux-only on ${os}`, async ({ page }) => {
    await show(page, os);
    await expect(page.getByText('The equalizer is available on Linux only', { exact: true })).toBeVisible();
    await expect(page.getByRole('slider')).toHaveCount(0);
  });
}
