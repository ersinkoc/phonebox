// A Custom HTML widget gets the OBS widgets' state with "Receive OBS state" and their actions with "Control OBS" (#2177):
// both off by default, only while the widget is on screen, and every call gets an answer.
const { test, expect } = require('@playwright/test');

const HTML = "<script>window.seen=[];phonebox.on('obs',function(o){seen.push(o)})</script>";
const widget = (options) => ({ id: 'h', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML, ...options } });
const clock = { id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} };

async function open(page, first, second = [clock]) {
  await page.addInitScript((pages) => {
    if (window.top !== window) return;
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      display: { idleReturnSec: 0, language: 'en' }, pages }));
    window.__obs = [];
    let inner = window.fetch;
    Object.defineProperty(window, 'fetch', { configurable: true, set: (v) => { inner = v; }, get: () => (input, init) => {
      const url = typeof input === 'string' ? input : input.url;
      if (url.includes('/controls/obs')) window.__obs.push((init?.method || 'GET') + ' ' + url.split('/controls/obs')[1]);
      return inner(input, init);
    } });
  }, [{ id: 'one', title: 'One', enabled: true, widgets: first }, { id: 'two', title: 'Two', enabled: true, widgets: second }]);
  await page.goto('/panel/');
}
async function frameOf(page) {
  const frame = await (await page.locator('iframe.html-frame').elementHandle()).contentFrame();
  await expect.poll(() => frame.evaluate(() => typeof window.phonebox?.obs?.act)).toBe('function');
  return frame;
}
const asked = (page) => page.evaluate(() => window.__obs);
const act = (frame, ...args) => frame.evaluate((a) => window.phonebox.obs.act(...a), args);

test('without its options the page gets no OBS state, and an action is refused before it reaches the computer', async ({ page }) => {
  await open(page, [widget({ obsControl: true })]); // Control alone is nothing: it is offered only with the state
  const frame = await frameOf(page);
  await page.waitForTimeout(2500);
  expect(await frame.evaluate(() => [window.seen.length, window.phonebox.data.obs])).toEqual([0, undefined]);
  expect(await act(frame, 'record')).toEqual({ ok: false, error: "Control OBS is off in the widget's settings" });
  expect(await asked(page)).toEqual([]);
});

test('the state arrives once per change, and only the second option lets the page act', async ({ page }) => {
  await open(page, [widget({ obs: true })]);
  const frame = await frameOf(page);
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs?.scenes?.length)).toBeGreaterThan(1);
  expect(await act(frame, 'record')).toMatchObject({ ok: false });
  expect((await asked(page)).filter((x) => x.startsWith('POST'))).toEqual([]);
  const states = await frame.evaluate(() => window.seen.map((x) => JSON.stringify(x)));
  expect(states.every((x, i) => i === 0 || x !== states[i - 1])).toBe(true);
});

test('with both options the page switches scenes, sources and volume, and hears a refusal', async ({ page }) => {
  await open(page, [widget({ obs: true, obsControl: true })]);
  const frame = await frameOf(page);
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs?.connected)).toBe(true);
  expect(await act(frame, 'scene', 'Camera')).toEqual({ ok: true });
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs.scene)).toBe('Camera');
  expect(await act(frame, 'source', { id: 4, enabled: false })).toEqual({ ok: true });
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs.sources[0].enabled)).toBe(false);
  expect(await act(frame, 'volume', { id: 'Mic/Aux', value: 41.7 })).toEqual({ ok: true });
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs.inputs[1].volume)).toBe(42);
  expect(await act(frame, 'scene', 'No such scene')).toMatchObject({ ok: false });
  // a name that would leave the OBS address is not sent at all
  const before = (await asked(page)).filter((x) => x.startsWith('POST')).length;
  expect(await act(frame, '../spotify/action/next')).toMatchObject({ ok: false });
  expect((await asked(page)).filter((x) => x.startsWith('POST')).length).toBe(before);
});

test('on another page the widget asks for nothing and controls nothing', async ({ page }) => {
  await open(page, [clock], [widget({ obs: true, obsControl: true })]);
  const frame = await frameOf(page);
  await page.waitForTimeout(2500);
  expect(await act(frame, 'record')).toEqual({ ok: false, error: 'The widget is not on screen' });
  expect(await asked(page)).toEqual([]);
  await page.evaluate(async () => (await import('/panel/main.js')).gotoPageRef('two'));
  await expect.poll(() => frame.evaluate(() => window.phonebox.data.obs?.connected)).toBe(true);
});
