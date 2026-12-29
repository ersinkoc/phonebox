const { test, expect } = require('@playwright/test');

// The open-target option: where a tap on a stocks row opens. The agent reads it the same way
// (WidgetConfig.OpenTarget), so the panel's reading is pinned here and the chooser's two answers
// are watched through the fetch the page makes at call time.
async function show(page, options = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'm', title: 'Markets', widgets: [
        { id: 'list', type: 'stocks', x: 0, y: 0, w: 4, h: 3, options },
      ] }],
    }));
  }, options);
  await page.goto('/panel/');
}

test('the openTarget option lands on the widgets that open links and defaults off', async ({ page }) => {
  await page.goto('/panel/style.css');
  const data = await page.evaluate(() => fetch('/widgets.json').then((r) => r.json()));
  const widgets = Array.isArray(data) ? data : (data.widgets || []);
  for (const type of ['stocks', 'push', 'feeds', 'trello', 'agenda', 'nextup']) {
    const w = widgets.find((x) => x.type === type);
    const opt = (w?.options || []).find((o) => o.key === 'openTarget');
    expect(opt, type + ' carries the option').toBeTruthy();
    expect(opt.default, type + ' defaults off').toBe('off');
    expect(opt.choices.map((c) => c[0]), type + ' choices').toContain('computer');
    expect(opt.choices.map((c) => c[0])).toContain('ask');
    if (type === 'agenda' || type === 'nextup') expect(opt.choices.map((c) => c[0])).not.toContain('phone');
    else expect(opt.choices.map((c) => c[0])).toContain('phone');
  }
});

test('a widget without a target shows no affordance and posts nothing', async ({ page }) => {
  await show(page);
  const rows = page.locator('.fx-list .fx-i');
  await expect(rows.first()).toBeVisible();
  await expect(page.locator('.fx-list button.fx-i')).toHaveCount(0);
  let posts = 0;
  await page.evaluate(() => {
    const of = window.fetch;
    window.__posts = 0;
    window.fetch = (input, ...rest) => { if (String(input).includes('/open/')) window.__posts++; return of(input, ...rest); };
  });
  await rows.first().click();
  expect(await page.evaluate(() => window.__posts)).toBe(0);
});

test('ask draws the chooser and both answers are honoured', async ({ page }) => {
  await show(page, { openTarget: 'ask' });
  await page.evaluate(() => {
    const of = window.fetch;
    window.__calls = [];
    window.__opened = null;
    window.open = (url) => { window.__opened = url; };
    window.fetch = (input, ...rest) => {
      const url = String(input);
      if (url.includes('/open/resolve')) {
        window.__calls.push('resolve');
        return Promise.resolve(new Response('{"url":"https://example.test/quote"}', { status: 200, headers: { 'Content-Type': 'application/json' } }));
      }
      if (url.includes('/open/')) { window.__calls.push('open'); return Promise.resolve(new Response('{"ok":true}', { status: 200, headers: { 'Content-Type': 'application/json' } })); }
      return of(input, ...rest);
    };
  });
  const row = page.locator('.fx-list button.fx-i').first();
  await row.click();
  const dialog = page.locator('.session-backdrop [role="dialog"]');
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText('Open this link?');
  // the phone answer asks the agent for the address, then opens it on the phone
  await dialog.getByRole('button', { name: 'On the phone' }).click();
  await expect.poll(() => page.evaluate(() => window.__opened)).toBe('https://example.test/quote');
  expect(await page.evaluate(() => window.__calls)).toContain('resolve');
  // the computer answer goes to the computer's opener
  await row.click();
  await dialog.getByRole('button', { name: 'On the computer' }).click();
  await expect.poll(() => page.evaluate(() => window.__calls.filter((c) => c === 'open').length)).toBeGreaterThan(0);
});