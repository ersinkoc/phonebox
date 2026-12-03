const { test, expect } = require('@playwright/test');

// Like alarm.spec.js, use the real panel and demo config with a native bridge stub.
test.use({ timezoneId: 'UTC', locale: 'en-US' });
const NOW = new Date('2026-01-01T12:00:00Z');
const ICON_REQUESTS = new WeakMap();
const APPS = [
  { id: 'org.mozilla.firefox', name: 'Firefox', iconVersion: '1' },
  { id: 'org.example.calendar', name: 'Calendar' },
];

async function openWidget(page, { app = true, apps = APPS, options = {}, display = {}, w = 6, h = 4 } = {}) {
  await page.clock.install({ time: NOW });
  const requests = [];
  ICON_REQUESTS.set(page, requests);
  await page.route('**/phoneicons/**', async (route) => {
    const request = route.request();
    const headers = await request.allHeaders();
    requests.push({ url: request.url(), headers });
    // Match the native handler's panel-only access rather than accepting plain image requests.
    if (request.method() !== 'GET' || headers['x-phonebox-panel'] !== '1') {
      await route.fulfill({ status: 403, body: '' });
      return;
    }
    await route.fulfill({
      contentType: 'image/svg+xml',
      body: '<svg xmlns="http://www.w3.org/2000/svg" width="44" height="44"><rect width="44" height="44" fill="purple"/></svg>',
    });
  });
  await page.addInitScript(({ app, apps, options, display, w, h }) => {
    const config = JSON.stringify({
      display: { language: 'en', ...display }, night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'apps', title: 'Apps', widgets: [
        { id: 'pa', type: 'phoneapps', x: 0, y: 0, w, h, options },
      ] }],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
    window.__phoneApps = apps;
    window.__launched = [];
    if (!app) return;
    window.Android = {
      phoneApps: () => JSON.stringify(window.__phoneApps),
      launchApp: (key, id) => { window.__launched.push(id); return true; },
      haptic() {},
    };
  }, { app, apps, options, display, w, h });
  await page.goto('/panel/');
  const widget = page.locator('.w-phoneapps');
  await expect(widget).toBeVisible();
  await page.clock.pauseAt(new Date('2026-01-01T12:01:00Z'));
  return widget;
}

async function expectIcon(page, tile, path) {
  const url = new URL(path, page.url()).href;
  await expect.poll(() => ICON_REQUESTS.get(page).some((request) =>
    request.url === url && request.headers['x-phonebox-panel'] === '1')).toBe(true);
  const image = tile.locator('img');
  await expect(image).toHaveAttribute('src', /^blob:/);
  await expect.poll(() => image.evaluate((img) => img.complete && img.naturalWidth > 0)).toBe(true);
}

async function saveScreenshot(page, name) {
  await page.evaluate(() => document.fonts.ready);
  const path = test.info().outputPath(name);
  await page.screenshot({ path, fullPage: true, animations: 'disabled' });
  await test.info().attach(name, { path, contentType: 'image/png' });
  console.log(`Phoneapps screenshot: ${path}`);
}

async function refresh(page) {
  // Advance the existing ten-minute refresh, without calling widget internals.
  await page.clock.fastForward(10 * 60_000 + 2_000);
  await page.clock.runFor(1_000);
}

test('without a native bridge it shows an empty state without throwing', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  const widget = await openWidget(page, { app: false });
  await expect(widget.locator('.empty')).toHaveText('Open this page on the device to see its apps');
  await expect(widget.locator('.ap-tile')).toHaveCount(0);
  expect(errors).toEqual([]);
});

test('shows launchable apps with shared styling and same-origin icons, including legacy unversioned icons', async ({ page }) => {
  const widget = await openWidget(page);
  await expect(widget).toHaveClass(/\bw-apps\b/);
  await expect(widget.locator('.ap-name')).toHaveText(['Calendar', 'Firefox']);
  await expect(widget.locator('.ap-count')).toHaveText('2');
  await expectIcon(page, widget.locator('[title="Calendar"]'), '/phoneicons/org.example.calendar.png');
  await expectIcon(page, widget.locator('[title="Firefox"]'), '/phoneicons/org.mozilla.firefox.png?v=1');
  expect(ICON_REQUESTS.get(page).every((request) =>
    new URL(request.url).origin === new URL(page.url()).origin && request.headers['x-phonebox-panel'] === '1')).toBe(true);
  await saveScreenshot(page, 'phoneapps-list.png');
});

test('searches by name, reports no matches and restores the list', async ({ page }) => {
  const widget = await openWidget(page);
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  await search.fill('  FiRe  ');
  await expect(widget.locator('.ap-name')).toHaveText(['Firefox']);
  await expect(widget.locator('.ap-count')).toHaveText('1/2');
  await search.fill('missing');
  await expect(widget.locator('.empty')).toHaveText('No apps match "missing"');
  await search.fill('');
  await expect(widget.locator('.ap-tile')).toHaveCount(2);
});

test('one tap launches the selected app by its exact id', async ({ page }) => {
  const widget = await openWidget(page);
  await widget.getByRole('button', { name: 'Firefox', exact: true }).click();
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
});

test('confirmation expires after four seconds and otherwise requires a second tap', async ({ page }) => {
  const widget = await openWidget(page, { options: { confirm: true } });
  const tile = widget.locator('[title="Firefox"]');
  await tile.click();
  await expect(tile).toHaveClass(/\barmed\b/);
  await expect(tile).toHaveText('Tap again to open');
  expect(await page.evaluate(() => window.__launched)).toEqual([]);
  await page.clock.runFor(4_001);
  await expect(tile).not.toHaveClass(/\barmed\b/);
  await expect(tile).toHaveText('Firefox');
  await tile.click();
  expect(await page.evaluate(() => window.__launched)).toEqual([]);
  await tile.click();
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
});

for (const { field, change, name, icon } of [
  { field: 'id', change: { id: 'org.example.browser' }, name: 'Firefox', icon: '/phoneicons/org.example.browser.png?v=1' },
  { field: 'name', change: { name: 'Browser' }, name: 'Browser', icon: '/phoneicons/org.mozilla.firefox.png?v=1' },
  { field: 'iconVersion', change: { iconVersion: '2' }, name: 'Firefox', icon: '/phoneicons/org.mozilla.firefox.png?v=2' },
]) {
  test(`ten-minute refresh detects a changed ${field} with the same app count`, async ({ page }) => {
    const widget = await openWidget(page);
    await expectIcon(page, widget.locator('[title="Firefox"]'), '/phoneicons/org.mozilla.firefox.png?v=1');
    const requestsBefore = ICON_REQUESTS.get(page).length;
    await page.evaluate((change) => { window.__phoneApps[0] = { ...window.__phoneApps[0], ...change }; }, change);
    await refresh(page);
    await expect(widget.locator('.ap-tile')).toHaveCount(2);
    await expect(widget.locator('.ap-name')).toHaveText(['Calendar', name].sort());
    await expect.poll(() => ICON_REQUESTS.get(page).length).toBeGreaterThan(requestsBefore);
    await expectIcon(page, widget.getByRole('button', { name, exact: true }), icon);
  });
}

for (const { language, theme, size, width, height, w, h } of [
  { language: 'en', theme: 'default', size: 'small', width: 780, height: 360, w: 6, h: 4 },
  { language: 'en', theme: 'white', size: 'large', width: 1280, height: 720, w: 8, h: 4 },
  { language: 'zh', theme: 'default', size: 'large', width: 1280, height: 720, w: 8, h: 4 },
  { language: 'zh', theme: 'white', size: 'small', width: 780, height: 360, w: 6, h: 4 },
]) {
  test(`layout screenshot ${language} ${theme} ${size} keeps long app names inside the scrollable grid`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    const longName = language === 'zh'
      ? '用于检查长应用名称是否正确省略并保持按钮布局的摄影工作室应用程序'
      : 'PhotographyStudioApplicationWithAnExtremelyLongUnbrokenNameForOverflowChecks';
    const apps = Array.from({ length: 48 }, (_, index) => ({
      id: `org.example.app${index}`, iconVersion: '1',
      name: `${String(index + 1).padStart(2, '0')} ${index % 3 === 0 ? longName : language === 'zh' ? '应用' : 'App'}`,
    }));
    const widget = await openWidget(page, { apps, w, h, display: {
      language, theme,
      // Use the same saved appearance settings as appearance.spec.js, not DOM overrides.
      appearance: { style: 'flat', radius: 24, gap: 16, padding: 8, pagePadding: 4 },
    } });
    await expect(page.locator('body')).toHaveAttribute('data-theme', theme);
    await expect(widget).toHaveAttribute('data-widget-surface', 'flat');
    await expect(widget).toHaveCSS('border-top-left-radius', '24px');
    await expect(page.locator('.grid')).toHaveCSS('gap', '16px');
    await expect(widget.locator('.w-title')).toContainText(language === 'zh' ? '应用' : 'Apps');
    await expect(widget.getByRole('searchbox')).toHaveAccessibleName(language === 'zh' ? '搜索应用' : 'Search apps');
    await expect(widget.locator('.ap-tile')).toHaveCount(apps.length);
    await expectIcon(page, widget.locator('.ap-tile').first(), '/phoneicons/org.example.app0.png?v=1');
    await page.evaluate(() => document.fonts.ready);
    const layout = await widget.evaluate((box) => {
      const grid = box.querySelector('.ap-grid');
      const bounds = box.getBoundingClientRect(), gridBounds = grid.getBoundingClientRect();
      const inside = (a, b) => a.left >= b.left - 1 && a.right <= b.right + 1
        && a.top >= b.top - 1 && a.bottom <= b.bottom + 1;
      const bad = [];
      for (const selector of ['.w-title', '.ap-search', '.ap-grid']) {
        if (!inside(box.querySelector(selector).getBoundingClientRect(), bounds)) bad.push(selector);
      }
      for (const tile of grid.querySelectorAll('.ap-tile')) {
        const rect = tile.getBoundingClientRect(), name = tile.querySelector('.ap-name');
        // Rows outside the vertical scrollport are intentional; horizontal overflow is not.
        if (rect.left < gridBounds.left - 1 || rect.right > gridBounds.right + 1
          || !inside(name.getBoundingClientRect(), rect)) bad.push(tile.title);
      }
      const firstName = grid.querySelector('.ap-name'), style = getComputedStyle(firstName);
      return {
        bad, outerFits: box.scrollWidth <= box.clientWidth + 1 && box.scrollHeight <= box.clientHeight + 1,
        horizontalFits: grid.scrollWidth <= grid.clientWidth + 1
          && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1,
        scrolls: grid.scrollHeight > grid.clientHeight,
        truncates: firstName.scrollWidth > firstName.clientWidth && style.textOverflow === 'ellipsis'
          && style.overflowX === 'hidden' && style.whiteSpace === 'nowrap',
      };
    });
    await saveScreenshot(page, `phoneapps-${language}-${theme}-${size}.png`);
    expect(layout.bad).toEqual([]);
    expect(layout.outerFits).toBe(true);
    expect(layout.horizontalFits).toBe(true);
    expect(layout.scrolls).toBe(true);
    expect(layout.truncates).toBe(true);
    const last = widget.locator('.ap-tile').last();
    await last.scrollIntoViewIfNeeded();
    expect(await last.evaluate((tile) => {
      const bounds = tile.closest('.ap-grid').getBoundingClientRect(), rect = tile.getBoundingClientRect();
      return rect.top >= bounds.top - 1 && rect.bottom <= bounds.bottom + 1;
    })).toBe(true);
  });
}
