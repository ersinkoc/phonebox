// The template gallery ends with one quiet line that leads to the list of community add-ons (discussion #2936).
// It says who is behind them, opens only on a click, and Settings loads nothing from it.
const { test, expect } = require('@playwright/test');

const LIST = 'https://github.com/ersinkoc/phonebox/blob/main/docs/COMMUNITY-ADDONS.md';

async function gallery(page, language = 'en') {
  await page.goto('/panel/style.css');
  await page.evaluate((language) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language, theme: 'default', idleReturnSec: 0 },
      pages: [{ id: 'home', title: 'Home', widgets: [] }],
    }));
  }, language);
  await page.goto('/settings/#pages');
  await page.locator('#pageTabs > button.btn').click(); // "New page", drawn once the settings have loaded, in their language
  await expect(page.locator('#modal')).toBeVisible();
}

test('the line stands under the templates and says who is behind the add-ons', async ({ page }) => {
  await gallery(page);
  const line = page.locator('#modalBody .tpl-more');
  await expect(line).toHaveText('More pages by other people: community add-ons (not checked by PhoneBox)');
  await expect(page.locator('#modalBody > *').last()).toHaveClass(/tpl-more/);
  const link = line.locator('a');
  await expect(link).toHaveText('community add-ons');
  await expect(link).toHaveAttribute('href', LIST);
  await expect(link).toHaveAttribute('target', '_blank');
  await expect(link).toHaveAttribute('rel', 'noopener noreferrer');
});

test('the list opens only on a click, in a tab of its own, and Settings asks GitHub for nothing', async ({ page, context }) => {
  const asked = [];
  await context.route(/^https:\/\/([\w-]+\.)*github(usercontent)?\.com\//, (route) => {
    asked.push(route.request().url());
    return route.fulfill({ contentType: 'text/html', body: '<title>list</title>' });
  });
  await gallery(page);
  await page.locator('#modalBody .tpl-more').scrollIntoViewIfNeeded();
  await page.locator('#modalBody .tpl-more a').hover();
  await page.waitForTimeout(300);
  expect(asked).toEqual([]);
  const [tab] = await Promise.all([context.waitForEvent('page'), page.locator('#modalBody .tpl-more a').click()]);
  await tab.waitForLoadState();
  expect(tab.url()).toBe(LIST);
  expect(asked).toEqual([LIST]);
  await expect(page.locator('#modal')).toBeVisible(); // the gallery stays open behind it
});

test('the line is there when the widgets of a page are replaced too', async ({ page }) => {
  await gallery(page);
  await page.evaluate(() => openTemplates(0));
  await expect(page.locator('#modalBody .tpl-more a')).toHaveAttribute('href', LIST);
});

test('every interface language has its own words, with the link inside the sentence', async ({ page }) => {
  await gallery(page);
  const texts = await page.evaluate(() => {
    const { LANGUAGES, STRINGS } = window.PhoneBoxI18n;
    return LANGUAGES.map(({ code }) => [code, STRINGS[code]?.['s.js.moreAddons'], STRINGS[code]?.['s.js.moreAddonsLink']]);
  });
  expect(texts.length).toBeGreaterThanOrEqual(25);
  const english = texts.find(([code]) => code === 'en');
  for (const [code, line, link] of texts) {
    expect(line?.split('{link}').length, `${code}: {link} once`).toBe(2);
    expect(line, `${code}: names PhoneBox`).toContain('PhoneBox');
    expect(link?.trim(), `${code}: the link has words`).toBeTruthy();
    if (code !== 'en') expect([line, link], `${code}: translated`).not.toEqual(english.slice(1));
  }
});

test('a narrow window and a right-to-left language keep the line inside the dialog', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 700 });
  for (const language of ['ar', 'de']) {
    await gallery(page, language);
    const box = await page.evaluate(() => {
      const line = document.querySelector('#modalBody .tpl-more').getBoundingClientRect();
      const body = document.querySelector('#modalBody').getBoundingClientRect();
      const link = document.querySelector('#modalBody .tpl-more a').getBoundingClientRect();
      return { inside: line.left >= body.left - 1 && line.right <= body.right + 1 && link.left >= body.left - 1 && link.right <= body.right + 1,
        dir: getComputedStyle(document.querySelector('#modalBody .tpl-more')).direction };
    });
    expect(box, language).toEqual({ inside: true, dir: language === 'ar' ? 'rtl' : 'ltr' });
  }
});
