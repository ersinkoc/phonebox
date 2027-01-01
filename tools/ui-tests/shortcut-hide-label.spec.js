// A key can hide its name: the phone then draws only the icon, while the label stays as the button's accessible name.
const { test, expect } = require('@playwright/test');

const SHORTCUTS = [
  { id: 'icon', label: 'Icon only', icon: '💡', color: '#6b7280', toggle: true, cmd: 'builtin:keys', hideLabel: true },
  { id: 'plain', label: 'Plain', icon: '🔘', color: '#6b7280', toggle: true, cmd: 'builtin:keys' },
];

const runs = (page) => page.evaluate(() => window.__runs);

async function open(page) {
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: SHORTCUTS,
    pages: [{ id: 'hide-label-test', title: 'Keys', widgets: SHORTCUTS.map((s, i) => ({ id: 'b' + i, type: 'button', x: i * 4, y: 0, w: 4, h: 6, options: { id: s.id } })) }],
  }));
  await page.goto('/panel/');
  const key = (i) => page.locator('[data-id="hide-label-test"] .w-button').nth(i).locator('.key');
  await expect(key(0)).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/night/);
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = [];
    window.fetch = (input, init) => { const u = new URL(String(input.url || input), location.href); if (u.pathname.includes('/api/run/')) window.__runs.push(decodeURIComponent(u.pathname.split('/').pop()) + u.search); return original(input, init); };
  });
  return key;
}

test('a key with Hide label draws only its icon and keeps its accessible name', async ({ page }) => {
  const key = await open(page);
  await expect(key(0)).toHaveClass(/k-nolabel/);
  await expect(key(0).locator('.k-label')).toBeHidden();
  await expect(key(0)).toHaveAttribute('aria-label', 'Icon only');
  // tapping it still runs the key as before
  await key(0).click();
  await expect.poll(() => runs(page)).toEqual(['icon']);
});

test('a key without Hide label still shows its name', async ({ page }) => {
  const key = await open(page);
  await expect(key(1)).not.toHaveClass(/k-nolabel/);
  await expect(key(1).locator('.k-label')).toBeVisible();
});

test('the key editor offers Hide label', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 860 });
  await page.goto('/settings/#shortcuts');
  await expect(page.locator('#deck .key:not(.add)').first()).toBeVisible();
  await expect(page.getByText('Hide label (icon only)')).toBeVisible();
});

const CYCLE_SHORTCUTS = [
  { id: 'hidden', label: 'Hidden', icon: '💡', color: '#6b7280', cmd: 'builtin:keys', hideLabel: true },
  { id: 'shown', label: 'Shown', icon: '🔊', color: '#6b7280', cmd: 'builtin:keys' },
  { id: 'cycle', label: 'Cycle', icon: '🎡', color: '#6b7280', cmd: 'builtin:cycle', cycle: ['hidden', 'shown'] },
];

async function openCycle(page, widget) {
  await page.addInitScript((config) => localStorage.setItem('pb-demo-config', config), JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: CYCLE_SHORTCUTS,
    pages: [{ id: 'cycle-face-test', title: 'Keys', widgets: [{ id: 'b0', type: 'button', x: 0, y: 0, w: 4, h: 6, options: widget }] }],
  }));
  await page.goto('/panel/');
  const key = page.locator('[data-id="cycle-face-test"] .w-button .key');
  await expect(key).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/night/);
  return key;
}

test('a cycle key showing an icon-only shortcut hides its label too, and shows it again on a labelled one', async ({ page }) => {
  const key = await openCycle(page, { id: 'cycle' });
  await expect(key.locator('.k-label')).toHaveText('Cycle');
  await expect(key).not.toHaveClass(/k-nolabel/);
  await key.click();
  await expect(key.locator('.k-label')).toHaveText('Hidden');
  await expect(key).toHaveClass(/k-nolabel/);
  await expect(key.locator('.k-label')).toBeHidden();
  await expect(key).toHaveAttribute('aria-label', 'Hidden');
  await key.click();
  await expect(key.locator('.k-label')).toHaveText('Shown');
  await expect(key).not.toHaveClass(/k-nolabel/);
  await expect(key.locator('.k-label')).toBeVisible();
});

test('a Big button with Show the label off keeps the label hidden across a cycle face change', async ({ page }) => {
  const key = await openCycle(page, { id: 'cycle', showLabel: false });
  await expect(key).toHaveClass(/k-nolabel/);
  await key.click();
  await expect(key.locator('.k-label')).toHaveText('Hidden');
  await expect(key).toHaveClass(/k-nolabel/);
  await key.click();
  await expect(key.locator('.k-label')).toHaveText('Shown');
  await expect(key).toHaveClass(/k-nolabel/);
  await expect(key).toHaveAttribute('aria-label', 'Shown');
});
