// Display brightness: Follow the room's light (discussion 2703), off by default.
const { test, expect } = require('@playwright/test');

// what a follower sends for readings taken every second: [seconds, wanted level], the monitor doing what it is told
const run = (page, script) => page.evaluate(async (script) => {
  const { roomFollower, roomLevel } = await import('/panel/widgets/room-light.js');
  return new Function('roomFollower', 'roomLevel', script)(roomFollower, roomLevel);
}, script);
const FOLLOW = `
  const f = roomFollower(), sent = []; let level = 60, now = 0;
  const go = (seconds, target) => { for (let i = 0; i < seconds; i++) { now += 1000; const v = f.next(target, level, now); if (v !== null) { sent.push([now / 1000, v]); level = v; } } };
`;

test.beforeEach(({ page }) => page.goto('/panel/'));

test('the level lies between the lowest and the highest one, on the scale of the eye', async ({ page }) => {
  expect(await run(page, `return [0, 1, 30, 1000, 50000].map((l) => roomLevel(l, 20, 100))`)).toEqual([20, 28, 60, 100, 100]);
  expect(await run(page, `return [0, 1000].map((l) => roomLevel(l, 90, 30))`)).toEqual([30, 90]); // typed the wrong way round
});

test('it waits for a steady change, then moves in steps and stops', async ({ page }) => {
  expect(await run(page, FOLLOW + `go(120, 100); return sent`)).toEqual([[16, 75], [26, 90], [36, 100]]);
  expect(await run(page, FOLLOW + `go(120, 66); return sent`)).toEqual([]); // too small
  expect(await run(page, FOLLOW + `go(10, 20); go(3, 60); go(10, 20); go(60, 60); return sent`)).toEqual([]); // shadows
});

test('a level set by hand stays until the light changes clearly', async ({ page }) => {
  expect(await run(page, FOLLOW + `go(40, 100); const n = sent.length; level = 40; go(300, 100); go(60, 92); const kept = sent.length === n; go(60, 70); return [kept, level]`))
    .toEqual([true, 70]);
});

test('small steps by hand, a failed command and a change of direction are not overruled', async ({ page }) => {
  // nudged down by 2 at a time
  expect(await run(page, FOLLOW + `go(5, 60); for (const l of [58, 56, 54, 52]) { level = l; go(5, 60); } go(60, 60); return [sent, level]`)).toEqual([[], 52]);
  // the step failed, then someone set 40
  expect(await run(page, FOLLOW + `go(16, 100); f.failed(); level = 40; go(60, 100); return [sent, level]`)).toEqual([[[16, 75]], 40]);
  // the step failed on the way back: the monitor has it, and nobody touched anything
  expect(await run(page, FOLLOW + `go(16, 100); f.failed(); go(30, 100); return sent.map((s) => s[1])`)).toEqual([75, 90, 100]);
  // a shadow right when the light has been different for long enough
  expect(await run(page, FOLLOW + `go(15, 100); go(1, 20); return sent`)).toEqual([]);
});

test('time in which nobody looked does not count as steady light', async ({ page }) => {
  expect(await run(page, FOLLOW + `go(3, 100); now += 60000; go(10, 100); return sent`)).toEqual([]);
  expect(await run(page, FOLLOW + `go(12, 100); f.pause(); go(10, 100); return sent`)).toEqual([]);
});

test('a late answer with the old level is not taken for a hand', async ({ page }) => {
  expect(await run(page, `const f = roomFollower(); for (let i = 0; i < 15; i++) f.next(100, 60, i * 1000); const first = f.next(100, 60, 15000);
    return [first, f.next(100, 60, 16000), f.next(100, 75, 17000), f.next(100, 75, 21000), f.next(100, 75, 25000)]`)).toEqual([75, null, null, null, 90]);
});

async function widget(page, options, first = []) {
  await page.clock.install();
  await page.addInitScript(() => {
    window.__sent = [];
    addEventListener('DOMContentLoaded', () => {
      const demo = window.fetch;
      window.fetch = (input, ...rest) => {
        const u = String(input.url || input);
        if (u.includes('/controls/command/brightness')) window.__sent.push(+new URL(u, location.href).searchParams.get('value'));
        return demo(input, ...rest);
      };
    });
  });
  await page.goto('/panel/style.css');
  await page.evaluate(({ options, first }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], rules: [],
      pages: [...first, { id: 'one', title: 'One', widgets: [{ id: 'b', type: 'brightness', x: 0, y: 0, w: 6, h: 4, options }] }] }));
  }, { options, first });
  await page.goto('/panel/');
  await expect(page.locator('.w-brightness input')).toBeAttached();
}
const seconds = async (page, n) => { for (let i = 0; i < n; i++) await page.clock.runFor(1000); };

test('the monitor is left alone until the option is on', async ({ page }) => {
  await widget(page, {});
  await expect(page.locator('.w-brightness .deck-caption')).toHaveCount(0);
  await page.evaluate(() => window.onAndroidSensor('light', 1000));
  await seconds(page, 30);
  expect(await page.evaluate(() => window.__sent)).toEqual([]);
});

test('a widget on the page beside the one on the screen leaves the monitor alone', async ({ page }) => {
  await widget(page, { followLight: true }, [{ id: 'zero', title: 'Zero', widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} }] }]);
  await page.evaluate(() => window.onAndroidSensor('light', 1000));
  await seconds(page, 40);
  expect(await page.evaluate(() => window.__sent)).toEqual([]);
});

test('with the option on, the monitor goes to the level for the room', async ({ page }) => {
  await widget(page, { followLight: true, lightMin: 20, lightMax: 90 });
  const note = page.locator('.w-brightness .deck-caption');
  await expect(note).toHaveText('This phone gives no light reading');
  await page.evaluate(() => window.onAndroidSensor('light', 1000));
  await seconds(page, 50);
  await expect(note).toHaveText("Follows the room's light");
  await expect.poll(() => page.evaluate(() => window.__sent)).toEqual([75, 90]);
  await expect(page.locator('.w-brightness input')).toHaveValue('90');
});
