// A notification's own "sound" (#1835): true and false as before, or the name of a tone; and the key that switches the option.
const { test, expect } = require('@playwright/test');

async function load(page, display) {
  await page.addInitScript((d) => {
    window.__notes = [];
    const param = (set) => ({ setValueAtTime: set, linearRampToValueAtTime() {}, exponentialRampToValueAtTime() {} });
    window.AudioContext = class {
      constructor() { this.currentTime = 0; this.state = 'running'; this.destination = {}; }
      resume() { return Promise.resolve(); }
      suspend() { return Promise.resolve(); }
      createGain() { return { gain: param(() => {}), connect() {} }; }
      createOscillator() {
        const o = { freq: 0, connect() {}, stop() {}, start() { window.__notes.push(o.freq); } };
        o.frequency = param((v) => { o.freq = v; });
        return o;
      }
    };
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', ...d }, pages: [{ id: 'p', title: 'P', widgets: [] }] }));
  }, display);
  await page.goto('/panel/');
}
const played = (page, body) => page.evaluate(async (d) => {
  const m = await import('/panel/main.js');
  window.__notes.length = 0;
  m.handleNotify({ text: 'x', vibrate: false, ...d });
  return [...window.__notes];
}, body);

for (const [sound, notes] of [['bell', [1047]], [' Falling ', [1100, 880, 660]], ['nope', []], [{ a: 1 }, []], [undefined, []], [true, [988, 784]]])
  test(`with the option off, sound ${JSON.stringify(sound)} plays ${notes.length} notes`, async ({ page }) => {
    await load(page, { notifySound: false, notifyTone: 'dingdong' });
    expect(await played(page, { sound })).toEqual(notes);
  });

for (const [sound, notes] of [['bell', [1047]], ['nope', [988, 784]], [false, []]])
  test(`with the option on, sound ${JSON.stringify(sound)} plays ${notes.length} notes`, async ({ page }) => {
    await load(page, { notifySound: true, notifyTone: 'dingdong' });
    expect(await played(page, { sound })).toEqual(notes);
  });

for (const os of ['windows', 'linux', 'macos']) test(`the preset is offered on ${os}, as an on / off key`, async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('pb-demo-config', JSON.stringify({ rules: [], shortcuts: [{ id: 'k', label: 'K', cmd: 'x.exe' }], pages: [{ id: 'p', title: 'P', widgets: [] }] })));
  await page.goto('/settings/#shortcuts');
  await page.locator('#deck .key').first().click();
  await page.evaluate((name) => { osName = name; renderEditor(); }, os);
  await page.locator('#editor select:has(option[value="builtin:notify-sound"])').selectOption('builtin:notify-sound');
  expect(await page.evaluate(() => cfg.shortcuts[0].cmd)).toBe('builtin:notify-sound');
  const toggle = page.locator('#editor label.check input[type="checkbox"]').first();
  await expect(toggle).toBeChecked();
  await expect(toggle).toBeDisabled();
});
