const { test, expect } = require('@playwright/test');

// The GitHub widget's "Contributions calendar" layout: the signed-in user's green wall, drawn inside
// the widget it belongs to — month labels over the week columns, weekday labels at the left, square
// cells, a thin border on the days without contributions. The demo's work feed carries the calendar.
const PAGES = (options) => [{ id: 'gh', title: 'GitHub', icon: '', enabled: true,
  widgets: [{ id: 'g', type: 'github', x: 0, y: 0, w: 12, h: 8, options }] }];

async function open(page, options) {
  await page.goto('/panel/');
  await page.evaluate((pages) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, pages, rules: [], shortcuts: cfg.shortcuts || [] }));
  }, PAGES(options));
  await page.reload();
}

test('the contributions layout draws the calendar and hides the lists', async ({ page }) => {
  await open(page, { layout: 'contributions', days: 365 });
  const contrib = page.locator('.w-github .gh-contrib');
  await expect(contrib).toBeVisible();
  // the lists and the counter row step aside
  await expect(page.locator('.w-github .gh-lists')).toBeHidden();
  await expect(page.locator('.w-github .gh-counters')).toBeHidden();
  // a year of weeks: the week columns and the cells inside them
  await expect.poll(async () => page.locator('.w-github .gh-grid > div').count()).toBeGreaterThan(50);
  // every day of the window has a square, the days without contributions among them (a thin border)
  await expect.poll(async () => page.locator('.w-github .gh-grid > div > div').count()).toBeGreaterThan(50 * 7);
  const bordered = await page.locator('.w-github .gh-grid > div > div').evaluateAll(
    (els) => els.filter((e) => e.style.boxShadow.startsWith('inset')).length);
  expect(bordered).toBeGreaterThan(0);
  // the month labels reach beyond the first screen: a year carries about twelve of them (a few drop
  // out where the cells are too narrow for the text to fit beside each other)
  await expect.poll(async () => page.locator('.w-github .gh-contrib > div:first-child span').count()).toBeGreaterThanOrEqual(10);
});

test('the window option narrows the calendar, and the other layouts hide it', async ({ page }) => {
  await open(page, { layout: 'contributions', days: 60 });
  await expect(page.locator('.w-github .gh-contrib')).toBeVisible();
  const narrow = await page.locator('.w-github .gh-grid > div').count();
  expect(narrow).toBeGreaterThan(5);
  expect(narrow).toBeLessThan(20); // two months of weeks, not a year's
  // the cells are roomy here, so the weekday labels sit on their rows: the grid starts on Sunday,
  // and Monday, Wednesday and Friday are the rows the calendar labels
  const dayLabels = await page.locator('.w-github .gh-daycol span').allTextContents();
  expect(dayLabels.filter((s) => s.trim())).toEqual(['Mon', 'Wed', 'Fri']);
  await page.evaluate((pages) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, pages, rules: [], shortcuts: cfg.shortcuts || [] }));
  }, PAGES({ layout: 'lists' }));
  await page.reload();
  await expect(page.locator('.w-github .gh-contrib')).toBeHidden();
  await expect(page.locator('.w-github .gh-pr .rp').first()).toBeVisible();
});