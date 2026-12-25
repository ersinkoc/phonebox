// A Custom HTML widget knows whether the computer answers, and may wake it when its option is on (#1511): only while the
// computer is away, soon after a touch inside the widget, and with the Wake button's own 10 seconds between two tries.
const { test, expect } = require('@playwright/test');

// like the other data, a value can arrive twice while the frame loads
const HTML = '<button id="b" style="width:100%;height:100%" onclick="phonebox.wake()">wake</button><script>window.seen=[];phonebox.on("online",function(v){if(seen[seen.length-1]!==v)seen.push(v)})</script>';

async function open(page, options) {
  await page.addInitScript(([html, options]) => {
    window.__phoneboxKey = 'k';
    window.__wakes = [];
    window.Android = { pcs: () => JSON.stringify([{ id: 'pc1', name: 'Desk', active: true }]), canWake: () => true, wakePc: (key, id) => { window.__wakes.push(id); return true; } };
    if (window.top === window) localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'h', type: 'html', x: 0, y: 1, w: 6, h: 5, options: { html, ...options } }] }] }));
  }, [HTML, options]);
  await page.goto('/panel/');
  const frame = await (await page.locator('iframe.html-frame').elementHandle()).contentFrame();
  await expect.poll(() => frame.evaluate(() => window.seen)).toEqual([true]);
  return frame;
}
const offline = (page) => page.evaluate(async () => {
  window.onAppPause(true);
  window.fetch = () => Promise.reject(new TypeError('the agent is not running'));
  (await import('/panel/main.js')).setOnline(false);
});
const wakes = (page) => page.evaluate(() => window.__wakes);

test('the page hears when the computer goes away, and a tap in it wakes it once', async ({ page }) => {
  const frame = await open(page, { wake: true });
  await frame.locator('#b').click();
  expect(await wakes(page)).toEqual([]); // the computer answers: nothing to wake
  await offline(page);
  await expect.poll(() => frame.evaluate(() => window.seen)).toEqual([true, false]);
  await frame.locator('#b').click();
  await expect.poll(() => wakes(page)).toEqual(['pc1']);
  await frame.locator('#b').click();
  await page.waitForTimeout(300);
  expect(await wakes(page)).toEqual(['pc1']); // the 10 seconds between two tries
  await expect(page.locator('#wake button')).toHaveText('Waking…'); // the panel's own button shows it too
});

test('without a touch, or without the option, nothing is sent', async ({ page }) => {
  const frame = await open(page, { wake: true });
  await offline(page);
  await frame.evaluate(() => window.phonebox.wake());
  await page.waitForTimeout(300);
  expect(await wakes(page)).toEqual([]);

  const other = await open(page, {});
  await offline(page);
  await other.locator('#b').click();
  await page.waitForTimeout(300);
  expect(await wakes(page)).toEqual([]);
});
