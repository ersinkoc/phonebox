// The GitHub activity widget: the monthly graph, the year switch and the wall option; and the contributions
// wall's own year switch (the GitHub widget's layout with more than a year of history).
const { test, expect } = require('@playwright/test');

async function open(page, type, options, w = 8, h = 5) {
  await page.goto('/panel/style.css');
  await page.evaluate(([type, options, w, h]) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
    pages: [{ id: 'gh', title: 'GitHub', enabled: true, widgets: [{ id: 'g', type, x: 0, y: 0, w, h, options }] }] })); }, [type, options, w, h]);
  await page.goto('/panel/');
}

test('the radar view draws four axes with each share labelled', async ({ page }) => {
  await open(page, 'github-activity', { view: 'radar' });
  await expect(page.locator('.gha-radar-svg')).toBeVisible();
  await expect(page.locator('.gha-axis')).toHaveCount(4);
  await expect(page.locator('.gha-shape')).toBeVisible();
  await expect(page.locator('.gha-dot')).toHaveCount(4);
  await expect(page.locator('.gha-chart')).toBeHidden();
  await expect(page.locator('.gha-legend')).toBeHidden();
});

test('the graph: twelve month columns, four keys, a bar per month and category', async ({ page }) => {
  await open(page, 'github-activity', {});
  await expect(page.locator('.gha-chart')).toBeVisible();
  await expect(page.locator('.gha-col')).toHaveCount(12);
  await expect(page.locator('.gha-key')).toHaveCount(4);
  await expect(page.locator('.gh-contrib')).toBeHidden(); // the wall is off by default
  // the demo carries activity for the months it has: bars are there, each with its count in its title
  expect(await page.locator('.gha-bars i').count()).toBeGreaterThan(0);
  await expect(page.locator('.gha-bars i').first()).toHaveAttribute('title', /: \d+$/);
  // no year switch without the option: one year is all there is to show
  await expect(page.locator('.gh-year')).toBeHidden();
});

test('the wall option puts the contributions calendar above the graph', async ({ page }) => {
  await open(page, 'github-activity', { wall: true });
  await expect(page.locator('.gh-contrib')).toBeVisible();
  await expect(page.locator('.gha-chart')).toBeVisible();
  await expect(page.locator('.gh-day:not(.none)').first()).toBeVisible(); // the demo's zero days keep their square
  // the switch is shared by both views, and still hidden without the years option
  await expect(page.locator('.gh-year')).toBeHidden();
});

test('the year switch drives the graph once more than a year is asked for', async ({ page }) => {
  await open(page, 'github-activity', { years: 2 });
  const sel = page.locator('.gh-year');
  await expect(sel).toBeVisible();
  const years = await sel.locator('option').allTextContents();
  expect(years.length).toBeGreaterThan(1);
  // the newest year is the one shown first, and its bars carry that year
  await expect(sel).toHaveValue(years[0]);
  await expect(page.locator('.gha-bars i').first()).toHaveAttribute('title', new RegExp(years[0]));
  // an older year redraws the graph with its own months
  const older = years[years.length - 1];
  await sel.selectOption(older);
  await expect(page.locator('.gha-bars i').first()).toHaveAttribute('title', new RegExp('\\b' + older + '\\b'));
});

test('the wall switches years too, and shows exactly that year\'s days', async ({ page }) => {
  await open(page, 'github', { layout: 'contributions', years: 2 });
  const sel = page.locator('.w-github .gh-year');
  await expect(sel).toBeVisible();
  const years = await sel.locator('option').allTextContents();
  expect(years.length).toBeGreaterThan(1);
  const older = years[years.length - 1];
  // the demo's own days: however many the chosen year carries, that is what the wall draws
  const expected = await page.evaluate((y) => import('/panel/main.js').then((main) =>
    main.D.work.github.contributions.filter((d) => d.date.startsWith(y + '-')).length), older);
  expect(expected).toBeGreaterThan(0);
  await sel.selectOption(older);
  await expect.poll(() => page.locator('.gh-day:not(.none)').count()).toBe(expected);
  // and the newest year is the default again after a reload
  await page.reload();
  await expect(sel).toHaveValue(years[0]);
});

test('without the years option the wall keeps its trailing window, as before', async ({ page }) => {
  await open(page, 'github', { layout: 'contributions' });
  await expect(page.locator('.gh-year')).toBeHidden();
  await expect(page.locator('.gh-day:not(.none)')).toHaveCount(365);
});