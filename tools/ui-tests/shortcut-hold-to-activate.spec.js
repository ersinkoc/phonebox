// A key can ask for a hold: a tap does nothing, and holding it for half a second runs the key itself.
const { test, expect } = require('@playwright/test');

const SHORTCUTS = [
  { id: 'guarded', label: 'Guarded', icon: '🛡️', color: '#6b7280', toggle: true, cmd: 'builtin:keys', holdToActivate: true },
  { id: 'plain', label: 'Plain', icon: '🔘', color: '#6b7280', toggle: true, cmd: 'builtin:keys' },
];

const runs = (page) => page.evaluate(() => window.__runs);

async function open(page) {
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: SHORTCUTS,
    pages: [{ id: 'hold-activate-test', title: 'Keys', widgets: SHORTCUTS.map((s, i) => ({ id: 'b' + i, type: 'button', x: i * 4, y: 0, w: 4, h: 6, options: { id: s.id } })) }],
  }));
  await page.goto('/panel/');
  const key = (i) => page.locator('[data-id="hold-activate-test"] .w-button').nth(i).locator('.key');
  await expect(key(0)).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/night/);
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.includes('/api/run/')) window.__runs.push(decodeURIComponent(u.pathname.split('/').pop()) + u.search); return original(input, init); };
  });
  return key;
}

/** A finger held on the key for `ms`. */
async function press(page, locator, ms) {
  const box = await locator.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(ms);
  await page.mouse.up();
}

test('a tap on a Hold to activate key does nothing', async ({ page }) => {
  const key = await open(page);
  await key(0).click();
  await page.waitForTimeout(300);
  expect(await runs(page)).toEqual([]);
});

test('a short press on a Hold to activate key does nothing', async ({ page }) => {
  const key = await open(page);
  await press(page, key(0), 250);
  await page.waitForTimeout(300);
  expect(await runs(page)).toEqual([]);
});

test('holding a Hold to activate key runs the key itself once', async ({ page }) => {
  const key = await open(page);
  await press(page, key(0), 700);
  await expect.poll(() => runs(page)).toEqual(['guarded']);
  await page.waitForTimeout(300);
  expect(await runs(page)).toEqual(['guarded']);
});

test('Enter and Space have to be held as well', async ({ page }) => {
  const key = await open(page);
  await key(0).focus();
  for (const name of ['Enter', ' ']) {
    await page.evaluate(() => { window.__runs = []; });
    await page.keyboard.press(name);
    await page.waitForTimeout(700);
    expect(await runs(page)).toEqual([]);
    await page.keyboard.down(name);
    await expect.poll(() => runs(page)).toEqual(['guarded']);
    await page.keyboard.up(name);
    await page.waitForTimeout(200);
    expect(await runs(page)).toEqual(['guarded']);
  }
});

test('a key press does not end the hold of a finger', async ({ page }) => {
  const key = await open(page);
  await key(0).focus();
  const box = await key(0).boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.keyboard.press('Enter');
  await expect.poll(() => runs(page)).toEqual(['guarded']);
  await page.mouse.up();
});

test('a Control Deck pad asks for the hold too', async ({ page }) => {
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: SHORTCUTS,
    pages: [{ id: 'pad', title: 'Pad', widgets: [{ id: 'h', type: 'hotkeys', x: 0, y: 0, w: 12, h: 6 }] }],
  }));
  await page.goto('/panel/');
  const key = (name) => page.locator('.deck-actions button', { hasText: name });
  await expect(key('Guarded')).toBeVisible();
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.endsWith('/controls/command/action')) window.__runs.push(u.searchParams.get('id')); return original(input, init); };
  });
  await key('Guarded').click();
  await page.waitForTimeout(300);
  expect(await runs(page)).toEqual([]);
  await press(page, key('Guarded'), 700);
  await expect.poll(() => runs(page)).toEqual(['shortcut:guarded']);
  await key('Plain').click();
  await expect.poll(() => runs(page)).toEqual(['shortcut:guarded', 'shortcut:plain']);
});

test('turning Hold to activate on takes the long press away', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 860 });
  await page.goto('/settings/#shortcuts');
  await expect(page.locator('#deck .key:not(.add)').first()).toBeVisible();
  const longPress = page.locator('section.on select').filter({ has: page.locator('option', { hasText: /^Nothing \(a long press/ }) });
  await expect(longPress).toBeVisible();
  const hold = page.locator('label.check', { hasText: 'Hold to activate' }).locator('input');
  await expect(hold).toBeVisible();
  await hold.check();
  await expect(longPress).toBeHidden();
  await hold.uncheck();
  await expect(longPress).toBeVisible();
});

test('a guarded key in a folder keeps the folder open on a tap and closes it after a hold', async ({ page }) => {
  const shortcuts = [
    { id: 'guarded', label: 'Guarded', icon: '🛡️', color: '#6b7280', toggle: true, cmd: 'builtin:keys', holdToActivate: true },
    { id: 'folder', label: 'Folder', icon: '📁', color: '#0ea5e9', cmd: '', folder: ['guarded'] },
  ];
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts,
    pages: [{ id: 'folder-test', title: 'Keys', widgets: [{ id: 'b0', type: 'button', x: 0, y: 0, w: 4, h: 6, options: { id: 'folder' } }] }],
  }));
  await page.goto('/panel/');
  const folderKey = page.locator('[data-id="folder-test"] .w-button .key');
  await expect(folderKey).toBeVisible();
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.includes('/api/run/')) window.__runs.push(decodeURIComponent(u.pathname.split('/').pop()) + u.search); return original(input, init); };
  });
  await folderKey.click();
  const win = page.locator('.folder-panel');
  await expect(win).toBeVisible();
  const inside = win.locator('.key[data-id="guarded"]');
  await inside.click();
  await expect(win).toBeVisible();
  expect(await runs(page)).toEqual([]);
  await press(page, inside, 700);
  await expect.poll(() => runs(page)).toEqual(['guarded']);
  await expect(win).toHaveCount(0);
});

test('closing a folder cancels a hold that has already started on one of its keys', async ({ page }) => {
  const shortcuts = [
    { id: 'guarded', label: 'Guarded', icon: '🛡️', color: '#6b7280', toggle: true, cmd: 'builtin:keys', holdToActivate: true },
    { id: 'folder', label: 'Folder', icon: '📁', color: '#0ea5e9', cmd: '', folder: ['guarded'] },
  ];
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts,
    pages: [{ id: 'folder-cancel-test', title: 'Keys', widgets: [{ id: 'b0', type: 'button', x: 0, y: 0, w: 4, h: 6, options: { id: 'folder' } }] }],
  }));
  await page.goto('/panel/');
  const folderKey = page.locator('[data-id="folder-cancel-test"] .w-button .key');
  await expect(folderKey).toBeVisible();
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.includes('/api/run/')) window.__runs.push(decodeURIComponent(u.pathname.split('/').pop()) + u.search); return original(input, init); };
  });
  await folderKey.click();
  const win = page.locator('.folder-panel');
  await expect(win).toBeVisible();
  const inside = win.locator('.key[data-id="guarded"]');
  const box = await inside.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(100);
  await page.keyboard.press('Escape');
  await expect(win).toHaveCount(0);
  await page.waitForTimeout(700);
  await page.mouse.up();
  expect(await runs(page)).toEqual([]);
});
