// The Moon widget names the evening of the next full or new moon, so its phase has to follow the real moon, which runs up to
// 14 hours ahead of or behind a steady pace.
const { test, expect } = require('@playwright/test');

// full and new moons as published (USNO, UTC)
const PHASES = [
  ['2026-02-01T22:09Z', 180], ['2026-02-17T12:01Z', 0], ['2026-03-03T11:38Z', 180], ['2026-04-02T02:12Z', 180],
  ['2026-08-12T17:37Z', 0], ['2026-08-28T04:18Z', 180], ['2027-01-22T12:17Z', 180], ['2027-08-02T10:05Z', 0],
];

test('the phase is full and new when the almanac says so', async ({ page }) => {
  await page.goto('/panel/');
  const found = await page.evaluate(async (phases) => {
    const { moonIn, moonPhase } = await import('/panel/widgets/sky.js');
    return phases.map(([at, angle]) => {
      const time = Date.parse(at), weekBefore = new Date(time - 7 * 864e5);
      return { at, hoursOff: Math.abs(moonIn(weekBefore, angle || 360) - 7) * 24, name: moonPhase(new Date(time)).name, lit: moonPhase(new Date(time)).illum };
    });
  }, PHASES);
  found.forEach(({ at, hoursOff, name, lit }, i) => {
    const full = PHASES[i][1] === 180;
    expect(hoursOff, at).toBeLessThan(1);
    expect(name, at).toBe(full ? 'Full moon' : 'New moon');
    expect(lit, at).toBeCloseTo(full ? 1 : 0, 2);
  });
});

for (const [now, next] of [
  ['2026-01-31T20:00Z', 'Full moon tomorrow'], ['2026-02-01T20:00Z', 'Full moon tonight'], ['2026-02-02T20:00Z', 'New moon in 15 days'],
  ['2026-02-15T20:00Z', 'New moon in 2 days'], ['2026-02-16T20:00Z', 'New moon tomorrow'],
]) {
  test(`on ${now.slice(0, 10)} the widget says "${next}"`, async ({ page }) => {
    await page.clock.install({ time: new Date(now) });
    await page.goto('/panel/');
    const text = await page.evaluate(async () => {
      await import('/panel/main.js');
      const { W } = await import('/panel/registry.js');
      const box = document.createElement('div');
      document.body.append(box);
      W.moon.create(box).update();
      return box.querySelector('.mo-next').textContent;
    });
    expect(text).toBe(next);
  });
}
