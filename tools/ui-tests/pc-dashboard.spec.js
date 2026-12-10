const { test, expect } = require('@playwright/test');

async function open(page, { mode, native = true, width = 8, height = 4 } = {}) {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00Z') });
  await page.addInitScript(({ mode, native, width, height }) => {
    const config = JSON.stringify({
      display: { language: 'en', idleReturnSec: 0 }, night: { enabled: false }, rules: [], shortcuts: [],
      pages: [
        { id: 'clock', widgets: [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 4 }] },
        { id: 'computers', widgets: [{ id: 'pcs', type: 'pcswitch', x: 0, y: 0, w: width, h: height, options: { mode } }] },
      ],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
    if (native === 'demo') return;
    if (!native) { Object.defineProperty(window, 'Android', { get: () => undefined, set() {} }); return; }
    const pcs = [{ id: 'work', name: 'Workstation', active: true }, { id: 'laptop', name: 'Laptop', active: false }];
    window.pcReads = [];
    window.pcSwitches = [];
    window.pcMetrics = {
      work: { route: 'usb', metrics: { cpu: 23, ram: 48, gpu: 62 } },
      laptop: { route: 'wifi', metrics: { cpu: 0, ram: 16 } },
    };
    window.Android = {
      pcs: () => JSON.stringify(pcs),
      transport: () => 'wifi',
      selectPc: (_, id) => window.pcSwitches.push(id),
      readPcDashboard(_, id, request) {
        window.pcReads.push(id);
        setTimeout(() => window.onPcDashboard(request, id, JSON.stringify(window.pcMetrics[id])), id === 'work' ? 40 : 400);
        return true;
      },
    };
  }, { mode, native, width, height });
  await page.goto('/panel/');
  await expect(page.locator('.w-clock')).toBeVisible();
  await page.clock.pauseAt(new Date('2026-01-01T12:01:00Z'));
}

const go = (page, i) => page.evaluate(async (i) => (await import('/panel/main.js')).goPage(i, true), i);
const reads = (page) => page.evaluate(() => window.pcReads);

test('dashboard shows each paired computer and keeps the other live when one goes offline', async ({ page }) => {
  await open(page, { mode: 'dashboard' });
  expect(await reads(page)).toEqual([]);
  await go(page, 1);
  await page.clock.runFor(2300);
  const widget = page.locator('.w-pcswitch');
  const work = widget.locator('.pcs-card').filter({ hasText: 'Workstation' });
  const laptop = widget.locator('.pcs-card').filter({ hasText: 'Laptop' });
  await expect(work).toContainText('Connected');
  await expect(work).toContainText('CPU 23%');
  await expect(work).toContainText('RAM 48%');
  await expect(work).toContainText('GPU 62%');
  await expect(laptop).toContainText('CPU 0%');
  await expect(laptop).not.toContainText('GPU');
  await expect(laptop).toContainText('Last updated');
  await expect(widget.getByRole('button')).toHaveCount(0);
  expect(await reads(page)).toEqual(['work', 'laptop']);

  await page.evaluate(() => {
    window.pcMetrics.laptop = { route: 'wifi', reason: 'unreachable' };
    window.pcMetrics.work.metrics.cpu = 32;
  });
  await page.clock.runFor(6000);
  await expect(work).toContainText('CPU 32%');
  await expect(laptop).toContainText('Offline');
  await expect(laptop).toContainText('Last updated');
  const screenshot = test.info().outputPath('pc-dashboard.png');
  await widget.screenshot({ path: screenshot, animations: 'disabled' });
  await test.info().attach('Computer dashboard', { path: screenshot, contentType: 'image/png' });
  expect(await page.evaluate(() => window.pcSwitches)).toEqual([]);

  await page.evaluate(() => { window.pcMetrics.laptop = { route: 'wifi', metrics: { cpu: 12, ram: 19 } }; });
  await page.clock.runFor(6000);
  await expect(laptop).toContainText('Connected');
  await expect(laptop).toContainText('CPU 12%');
});

test('dashboard polling waits for its page and for the app to resume', async ({ page }) => {
  await open(page, { mode: 'dashboard' });
  await go(page, 1);
  await page.clock.runFor(1800);
  const initial = await reads(page);
  expect(initial).toEqual(['work', 'laptop']);
  await page.evaluate(() => window.onAppPause(true));
  await page.clock.runFor(16_000);
  expect(await reads(page)).toEqual(initial);
  await page.evaluate(() => window.onAppPause(false));
  await page.clock.runFor(1200);
  expect(await reads(page)).toEqual([...initial, ...initial]);
  await go(page, 0);
  await page.clock.runFor(16_000);
  expect(await reads(page)).toEqual([...initial, ...initial]);
});

test('dashboard explains each failed connection and tags the last successful reading', async ({ page }) => {
  await open(page, { mode: 'dashboard' });
  await page.evaluate(() => {
    window.pcMetrics.work = { route: 'usb', metrics: { cpu: 23, ram: 48 } };
    window.pcMetrics.laptop = { route: 'wifi', metrics: { cpu: 18, ram: 16 } };
  });
  await go(page, 1);
  await page.clock.runFor(2300);
  const cards = page.locator('.pcs-card');
  const workstation = cards.filter({ hasText: 'Workstation' });
  const laptop = cards.filter({ hasText: 'Laptop' });
  await expect(workstation.locator('.pcs-route')).toHaveText('USB');
  await expect(laptop.locator('.pcs-route')).toHaveText('Wi-Fi');
  const previous = await laptop.locator('.pcs-updated').textContent();

  await page.evaluate(() => { window.pcMetrics.laptop = { route: 'wifi', reason: 'credentials' }; });
  await page.clock.runFor(6000);
  await expect(workstation.locator('.pcs-status')).toHaveText('Connected');
  await expect(laptop.locator('.pcs-status')).toHaveText('Offline');
  await expect(laptop.locator('.pcs-hint')).toHaveText('Enable Wi-Fi in PhoneBox on the computer, then pair again.');
  await expect(laptop).toContainText('CPU 18%');
  await expect(laptop.locator('.pcs-stale')).toHaveText('Stale reading');
  await expect(laptop.locator('.pcs-updated')).toHaveText(previous);

  await page.evaluate(() => {
    window.pcMetrics.work = { route: 'usb', reason: 'usb' };
    window.pcMetrics.laptop = { route: 'wifi', reason: 'unreachable' };
  });
  await page.clock.runFor(6000);
  await expect(workstation.locator('.pcs-hint')).toHaveText('Reconnect USB or check Wi-Fi.');
  await expect(laptop.locator('.pcs-hint')).toHaveText('Check Wi-Fi and make sure PhoneBox is running.');

  await page.evaluate(() => {
    window.pcMetrics.work = { route: 'usb', reason: 'credentials' };
    window.pcMetrics.laptop = { route: 'wifi', metrics: { cpu: 29 } };
  });
  await page.clock.runFor(6000);
  await expect(workstation.locator('.pcs-hint')).toHaveText('Pair this computer again.');
  await expect(laptop.locator('.pcs-status')).toHaveText('Connected');
  await expect(laptop.locator('.pcs-hint')).toBeHidden();
  await expect(laptop.locator('.pcs-stale')).toBeHidden();
  await expect(laptop).toContainText('CPU 29%');
  await expect(cards.getByRole('button')).toHaveCount(0);
});

test('existing Computers widgets still switch explicitly', async ({ page }) => {
  await open(page);
  await go(page, 1);
  await page.locator('.w-pcswitch').getByRole('button', { name: 'Laptop' }).click();
  await page.clock.runFor(400);
  expect(await page.evaluate(() => window.pcSwitches)).toEqual(['laptop']);
  expect(await reads(page)).toEqual([]);
});

test('a browser without the phone bridge has a dashboard empty state', async ({ page }) => {
  await open(page, { mode: 'dashboard', native: false });
  await go(page, 1);
  await expect(page.locator('.w-pcswitch')).toContainText('Available in the Android app');
});

test('the web demo shows two readable cards at the default widget size', async ({ page }) => {
  await open(page, { mode: 'dashboard', native: 'demo', width: 4, height: 2 });
  await go(page, 1);
  await page.clock.runFor(2400);
  const widget = page.locator('.w-pcswitch'), cards = widget.locator('.pcs-card');
  await expect(cards.locator('.pcs-name')).toHaveText(['Workstation', 'Laptop']);
  await expect(cards.locator('.pcs-status')).toHaveText(['Connected', 'Connected']);
  // Wider platform fonts can wrap the connection route onto a second line.
  await page.addStyleTag({ content: '.pcs-route { flex-basis: 100%; }' });
  await expect(cards.locator('.pcs-updated-time:visible')).toHaveCount(2);
  const screenshot = test.info().outputPath('pc-dashboard-compact.png');
  await widget.screenshot({ path: screenshot, animations: 'disabled' });
  await test.info().attach('Compact computer dashboard', { path: screenshot, contentType: 'image/png' });
  const overflow = await widget.locator('.pcs-cards').evaluate((list) => {
    const bounds = list.getBoundingClientRect();
    return [...list.querySelectorAll('.pcs-name, .pcs-status, .pcs-metrics, .pcs-updated')].filter((part) => {
      const rect = part.getBoundingClientRect();
      return rect.right > bounds.right + 1 || rect.bottom > bounds.bottom + 1;
    }).map((part) => part.textContent);
  });
  expect(overflow).toEqual([]);
});

test('the layout preview shows sample computers without asking the phone', async ({ page }) => {
  await open(page, { mode: 'dashboard', native: false });
  await page.evaluate(() => {
    const frame = document.createElement('iframe');
    frame.id = 'mock-pc-preview';
    frame.width = '780';
    frame.height = '360';
    frame.src = '/panel/?preview';
    document.body.append(frame);
  });
  const preview = page.frameLocator('#mock-pc-preview');
  await expect.poll(() => page.evaluate(() => document.querySelector('#mock-pc-preview').contentWindow.__pbUp)).toBe(true);
  await page.evaluate(() => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    document.querySelector('#mock-pc-preview').contentWindow.postMessage({ type: 'phonebox-preview', config, page: 1 }, location.origin);
  });
  await expect(preview.locator('.w-pcswitch')).toBeVisible();
  await page.clock.runFor(2200);
  await expect(preview.locator('.pcs-card .pcs-status')).toHaveText(['Connected', 'Offline']);
});
