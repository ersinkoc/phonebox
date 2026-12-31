// The GitHub widget's "Contributions calendar" layout: weeks from Sunday, months above, weekdays at the left.
const { test, expect } = require('@playwright/test');

async function open(page, options, w = 12, h = 6) {
  await page.goto('/panel/style.css');
  await page.evaluate(([options, w, h]) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify({
    night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
    pages: [{ id: 'gh', title: 'GitHub', enabled: true, widgets: [{ id: 'g', type: 'github', x: 0, y: 0, w, h, options }] }] })); }, [options, w, h]);
  await page.goto('/panel/');
}

test('the year pager and the sliding window come with the years option', async ({ page }) => {
  await open(page, { layout: 'contributions', years: 2 });
  const sel = page.locator('.gh-year');
  await expect(sel).toBeVisible();
  const label = page.locator('.gh-range-label');
  await expect(label).toBeHidden(); // Year mode: the pager steps years, no window to name
  await page.locator('.gh-wall-mode button', { hasText: 'Days' }).click();
  await expect(page.locator('.gh-wall-mode button', { hasText: 'Days' })).toHaveClass(/on/);
  await expect(label).toBeVisible();
  await expect(label).toHaveText(/\d{4}/);
  await expect(page.locator('.gh-wall-len')).toBeVisible();
  const before = await label.textContent();
  await page.locator('.gh-year-nav').first().click(); // slide the window back by its own length
  await expect(label).not.toHaveText(before);
  // the demo's days stop 400 days back: one slide of 365 days reached the oldest days, and there is
  // nothing older to slide into, so Previous gives up
  await expect(page.locator('.gh-year-nav').first()).toBeDisabled();
  // and Year mode again: the pager steps years, the window controls leave
  await page.locator('.gh-wall-mode button', { hasText: 'Year' }).click();
  await expect(label).toBeHidden();
  const year = await sel.inputValue();
  await page.locator('.gh-year-nav').first().click();
  await expect(sel).not.toHaveValue(year);
});

test('a year is shown, a square per day, in place of the lists', async ({ page }) => {
  await open(page, { layout: 'contributions' });
  await expect(page.locator('.gh-contrib')).toBeVisible();
  await expect(page.locator('.gh-lists')).toBeHidden();
  await expect(page.locator('.gh-day:not(.none)')).toHaveCount(365);
  // the demo's counts go from 0 to 4: each has its own shade
  for (const l of ['l0', 'l1', 'l2', 'l3', 'l4']) expect(await page.locator('.gh-day.' + l).count(), l).toBeGreaterThan(30);
  await expect(page.locator('.gh-day.l1').first()).toHaveCSS('background-color', 'rgb(155, 233, 168)');
  expect(await page.locator('.gh-months span').count()).toBeGreaterThanOrEqual(10);
  // nothing leaves the card
  const inside = await page.evaluate(() => { const b = document.querySelector('.w-github').getBoundingClientRect(); return [...document.querySelectorAll('.gh-week')].every((w) => w.getBoundingClientRect().bottom <= b.bottom + 1); });
  expect(inside).toBe(true);
});

test('a small card scrolls and starts at the newest weeks, with the months above them', async ({ page }) => {
  await open(page, { layout: 'contributions' }, 3, 3);
  await expect(page.locator('.gh-day:not(.none)')).toHaveCount(365);
  const at = () => page.evaluate(() => { const g = document.querySelector('.gh-grid'), m = document.querySelector('.gh-months');
    return { rest: Math.round(g.scrollWidth - g.clientWidth - g.scrollLeft), scrolled: g.scrollLeft > 0, months: Math.abs(m.scrollLeft - g.scrollLeft) <= 2 }; });
  await expect.poll(at).toEqual({ rest: 0, scrolled: true, months: true });
  await expect(page.locator('.gh-grid')).toHaveClass(/scrolls/);
  // the same data again draws nothing: the place someone scrolled to stays
  await page.evaluate(() => { document.querySelector('.gh-grid').scrollLeft = 40; document.querySelector('.gh-day').dataset.mark = '1'; });
  await page.waitForTimeout(3000);
  expect(await page.evaluate(() => [document.querySelector('.gh-grid').scrollLeft, document.querySelectorAll('.gh-day[data-mark]').length])).toEqual([40, 1]);
  // no data any more: nothing to scroll, so a swipe is the page's again
  const left = await page.evaluate(async () => {
    const main = await import('/panel/main.js');
    main.D.work = { github: { ...main.D.work.github, contributions: [] } };
    main.emit('work');
    const grid = document.querySelector('.gh-grid');
    return { days: grid.querySelectorAll('.gh-day').length, scrolls: grid.classList.contains('scrolls') };
  });
  expect(left).toEqual({ days: 0, scrolls: false });
});

test('fewer days, and the accent colour', async ({ page }) => {
  await open(page, { layout: 'contributions', days: 60, ghColors: 'accent' });
  await expect(page.locator('.gh-day:not(.none)')).toHaveCount(60);
  await expect(page.locator('.gh-daycol span')).toHaveText(['', 'Mon', '', 'Wed', '', 'Fri', '']);
  await expect(page.locator('.gh-grid')).not.toHaveClass(/scrolls/); // nothing to scroll: a swipe turns the page
  await expect(page.locator('.gh-contrib')).toHaveClass(/accent/);
});
