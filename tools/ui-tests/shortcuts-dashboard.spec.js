const { test, expect } = require('@playwright/test');

const widget = (type) => ({ id: type, type, x: 0, y: 0, w: 12, h: 6,
  options: type === 'quotas' ? { providers: ['codex'], rotate: false } : {} });
const config = {
  night: { enabled: false }, display: { idleReturnSec: 0, controlsSide: 'right', pageBarSide: 'right' },
  shortcuts: [
    ...Array.from({ length: 10 }, (_, i) => ({ id: 'app-' + i, label: 'App ' + i, cmd: 'app.exe' })),
    { id: 'stop', label: 'Screen Off', cmd: 'builtin:monitor-off' },
  ],
  pages: [{ id: 'deck', title: 'Shortcuts', widgets: [widget('shortcuts')] },
    { id: 'ai', title: 'AI quotas', widgets: [widget('quotas')] }],
};

async function open(page) {
  await page.addInitScript((value) => localStorage.setItem('pb-demo-config', JSON.stringify(value)), config);
  await page.goto('/panel/');
  await expect(page.locator('.shortcut-apps-rail .key')).toHaveCount(10);
}

for (const [width, height] of [[390, 760], [780, 360]]) {
  test(`the shortcut page separates swipeable apps from PC controls at ${width}×${height}`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await open(page);
    const rail = page.getByRole('region', { name: 'Apps' });
    const controls = page.locator('.shortcut-action-grid');
    expect((await controls.boundingBox()).y).toBeGreaterThan((await rail.boundingBox()).y);
    await expect(page.locator('body')).not.toHaveClass(/controls-right/);
    await expect(controls.getByRole('button', { name: 'Screen Off' })).toBeVisible();
    await page.getByRole('button', { name: 'More apps' }).click();
    await expect.poll(() => rail.evaluate((x) => Math.abs(x.scrollLeft))).toBeGreaterThan(10);
    await expect(page.locator('#dots i.on')).toHaveCount(1);
    await expect(page.locator('#dots i').first()).toHaveClass(/on/);
  });
}

test('the quota dashboard uses the received reading and does not turn missing into zero', async ({ page }) => {
  await open(page);
  await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    m.goPage(1, true);
    m.D.quotas = { providers: [{ id: 'codex', name: 'Codex', plan: 'Plus',
      limits: [{ label: '5-hour', percent: 36 }, { label: 'Weekly', percent: null }] }] };
    m.emit('quotas');
  });
  await expect(page.locator('.q-pct')).toHaveText(['36%']);
  await expect(page.locator('.q-data-state')).toHaveText('Demo data');
});

test('a touch swipe scrolls only the app shelf and does not launch a key', async ({ browser }) => {
  const context = await browser.newContext({ baseURL: 'http://127.0.0.1:8781/', hasTouch: true, viewport: { width: 390, height: 760 } });
  try {
    const page = await context.newPage();
    await open(page);
    await page.evaluate(() => {
      const original = window.fetch;
      window.dashboardRuns = [];
      window.fetch = (input, init) => {
        if (String(input?.url || input).includes('/api/run/')) window.dashboardRuns.push(String(input?.url || input));
        return original(input, init);
      };
    });
    const rail = page.getByRole('region', { name: 'Apps' });
    const b = await rail.boundingBox();
    const client = await context.newCDPSession(page);
    const point = (x) => [{ x: Math.round(x), y: Math.round(b.y + b.height / 2) }];
    const start = b.x + b.width * .82;
    await client.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: point(start) });
    for (let i = 1; i <= 12; i++) {
      await client.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: point(start - b.width * .62 * i / 12) });
    }
    await client.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    await expect.poll(() => rail.evaluate((x) => Math.abs(x.scrollLeft))).toBeGreaterThan(10);
    await expect(page.locator('#dots i').first()).toHaveClass(/on/);
    expect(await page.evaluate(() => window.dashboardRuns)).toEqual([]);
  } finally {
    await context.close();
  }
});
