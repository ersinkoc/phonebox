const { test, expect } = require('@playwright/test');

test('Network Metric tiles can use a 10 KB/s minimum sparkline scale', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00Z') });
  await page.addInitScript(() => {
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { language: 'en' },
      night: { enabled: false },
      pages: [{
        id: 'network', title: 'Network', enabled: true,
        widgets: [
          { id: 'default', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'net' } },
          { id: 'floor', type: 'stat', x: 3, y: 0, w: 3, h: 2, options: { metric: 'net', networkScaleFloor: true } },
        ],
      }],
      shortcuts: [],
    }));

    // Capture the last point of each canvas stroke in units of the chart's vertical plotting area.
    const ctx = CanvasRenderingContext2D.prototype;
    const lineTo = ctx.lineTo;
    const stroke = ctx.stroke;
    ctx.lineTo = function (x, y) {
      this.lastLineY = y;
      return lineTo.call(this, x, y);
    };
    ctx.stroke = function (...args) {
      if (this.canvas.closest('.w-stat')) {
        const height = this.canvas.height;
        this.canvas.dataset.lastPoint = (height - this.lastLineY) / (height - 4 * devicePixelRatio);
      }
      return stroke.apply(this, args);
    };
  });

  await page.goto('/panel/');
  const tiles = page.locator('.w-stat');
  await expect(tiles).toHaveCount(2);
  await page.clock.pauseAt(new Date('2026-01-01T12:01:00Z'));

  const resetHistory = () => page.evaluate(async () => {
    const panel = await import('/panel/main.js');
    panel.hist.down.length = 0;
    panel.hist.up.length = 0;
    panel.applyState({ ts: 9000000000000, pc: { netDownBps: 0, netUpBps: 0 } });
  });

  const sample = (rate) => page.evaluate(async (rate) => {
    const panel = await import('/panel/main.js');
    panel.applyState({ ts: 9000000000001, pc: { netDownBps: rate, netUpBps: 0 } });
  }, rate);

  const lastPoint = (index) => tiles.nth(index).locator('canvas').evaluate((canvas) => Number(canvas.dataset.lastPoint));
  await resetHistory();
  await sample(980);
  await expect(tiles.nth(0).locator('.t-val')).toHaveText('980B/s');
  await expect(tiles.nth(1).locator('.t-val')).toHaveText('980B/s');
  expect(await lastPoint(0)).toBeCloseTo(1 / 1.15, 4);
  expect(await lastPoint(1)).toBeCloseTo(980 / 10000, 4);

  await sample(50000);
  await expect(tiles.nth(1).locator('.t-val')).toHaveText('50KB/s');
  expect(await lastPoint(1)).toBeCloseTo(1 / 1.15, 4);
});

test('the Metric tile settings offer the scale floor only for Network', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'network-scale-test', type: 'stat', x: 0, y: 0, w: 3, h: 2 });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });

  const inspector = page.locator('#inspector');
  const metric = inspector.locator('select').filter({ has: page.locator('option[value="net"]') });
  const floor = inspector.getByRole('checkbox', { name: 'Minimum graph scale (10 KB/s)' });
  await expect(metric).toHaveValue('cpu');
  await expect(floor).toHaveCount(0);

  await metric.selectOption('net');
  await expect(floor).toBeVisible();
  await expect(floor).not.toBeChecked();
  await floor.check();

  await metric.selectOption('ram');
  await expect(floor).toHaveCount(0);
  await metric.selectOption('net');
  await expect(floor).toBeChecked();

  await page.locator('#save').click();
  await expect.poll(() => page.evaluate(async () => {
    const settings = await (await fetch('/api/settings')).json();
    const widget = settings.pages.flatMap((page) => page.widgets).find((widget) => widget.id === 'network-scale-test');
    return widget?.options;
  })).toEqual({ metric: 'net', networkScaleFloor: true });
});
