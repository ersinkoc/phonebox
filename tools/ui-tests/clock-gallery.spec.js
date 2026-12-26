const { test, expect } = require('@playwright/test');
test.use({ hasTouch: true });
test('tap a clock to select a face and remember it across reloads', async ({ page }) => {
  test.setTimeout(90000);
  await page.setViewportSize({ width: 890, height: 390 });
  await page.goto('/panel/style.css');
  await page.evaluate(() =>
    localStorage.setItem(
      'pb-demo-config',
      JSON.stringify({
        night: { enabled: false },
        pages: [
          {
            id: 'test',
            enabled: true,
            title: 'Home',
            widgets: [{ id: 'clock', type: 'clock', x: 0, y: 2, w: 4, h: 2, options: { weather: true, status: true } }],
          },
        ],
      })
    )
  );
  await page.goto('/panel/');
  const tile = page.locator('.w-clock').first(),
    choices = page.locator('.face-grid button');
  await tile.tap();
  await expect(choices).toHaveCount(70);
  await page.locator('.face-tabs').getByText('Dials').tap();
  await expect(page.locator('.face-grid button:visible')).toHaveCount(10);
  await page.locator('.face-tabs').getByText('All').tap();
  for (let i = 0; i < 70; i++) {
    await choices.nth(i).tap();
    await expect(tile.locator('.travel-face svg')).toBeVisible();
    // A tick can replace the SVG between locating it and measuring it.
    await expect
      .poll(() => tile.evaluate((el) => el.querySelector('.travel-face svg')?.clientHeight ?? 0))
      .toBeGreaterThan(35);
    await tile.tap();
  }
  await page.getByRole('button', { name: 'Close', exact: true }).last().click();
  await page.reload();
  await tile.click();
  await expect(page.locator('.face-chosen')).toHaveAttribute('aria-label', 'Timeline');
  await page.locator('.face-top button').first().click();
  await expect(tile.locator('.clock')).toBeVisible();
});

for (const weather of [true, false]) {
  test('lock follows the home clock with weather ' + (weather ? 'on' : 'off'), async ({ page }) => {
    await page.clock.install({ time: new Date('2026-01-02T10:09:00Z') });
    await page.addInitScript(
      (weather) =>
        localStorage.setItem(
          'pb-demo-config',
          JSON.stringify({
            display: { showSeconds: false },
            night: { enabled: false },
            weather: { city: 'Tallinn', unit: 'celsius' },
            pages: [
              {
                id: 'p',
                title: 'Home',
                widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 8, h: 4, options: { weather, status: false } }],
              },
            ],
          })
        ),
      weather
    );
    await page.goto('/panel/');
    await page.locator('.w-clock').tap();
    await page.locator('.face-grid button').first().tap();
    await page.clock.pauseAt(new Date('2026-01-02T10:09:30Z'));
    await page.evaluate(async () => {
      const { D, applyState, emit } = await import('/panel/main.js');
      D.weather = { current: { temperature_2m: 17, weather_code: 2, is_day: 1, apparent_temperature: 16 } };
      emit('weather');
      applyState({ ...D.state, lockClock: true });
    });
    const lock = page.locator('#lock-clock');
    await expect(lock).toBeVisible();
    expect(await lock.locator('svg').innerHTML()).toEqual(await page.locator('.travel-face svg').innerHTML());
    await expect(lock.locator('.lock-weather')).toBeVisible({ visible: weather });
    if (weather) {
      await expect(lock).toContainText('17°C');
      await expect(page.locator('.travel-face')).toContainText('17°C');
    }
    await page.keyboard.press('Escape');
    await expect(lock).toBeVisible();
    await page.evaluate(async () => {
      const { D, applyState } = await import('/panel/main.js');
      applyState({ ...D.state, lockClock: false });
    });
    await expect(lock).toHaveCount(0);
  });
}
