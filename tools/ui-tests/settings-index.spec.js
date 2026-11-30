// The Settings index: every setting of the General section is reachable from a list that stays on screen,
// one setting is open at a time under a breadcrumb, a filter narrows that list without closing what is open,
// and the old section links (`#general`, `#pages`, …) keep showing every card they show today.
const { test, expect } = require('@playwright/test');

const generalCards = (page) => page.locator('#nav a[data-slug]');
const card = (page, slug) => page.locator(`#general .card[data-slug="${slug}"]`);

test('the index groups every general setting under its area', async ({ page }) => {
  await page.goto('/settings/#s/layout');
  const groups = page.locator('#nav .idx-group');
  await expect(groups).toHaveCount(6);
  await expect(page.locator('#nav .idx-title')).toHaveText([
    'Layout', 'Widgets & data', 'Connections', 'Device', 'AI agents', 'System',
  ]);
  await expect(generalCards(page)).toHaveCount(35);
  // One row per card in the DOM, and each row sits in the area its card declares.
  await expect(page.locator('#nav .idx-group[data-area="device"] a[data-slug]')).toHaveCount(9);
  await expect(page.locator('#nav a[data-slug="night"]')).toBeVisible();
});

test('choosing a setting opens only that setting, under a breadcrumb', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  await expect(card(page, 'display')).toBeVisible();
  // exactly one card open: a card the page hides per system (phone mic on macOS, device batteries) must not leak back in
  await expect(page.locator('#general .card:visible')).toHaveCount(1);
  await expect(card(page, 'night')).toBeHidden();
  await expect(card(page, 'kiosk')).toBeHidden();
  await expect(page.locator('#crumb')).toHaveText('Device › Display');
  await expect(page.locator('#nav a[data-slug="display"]')).toHaveClass(/on/);
});

test('a setting opens from the index without leaving it', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  await page.locator('#nav a[data-slug="night"]').click();
  await expect(page).toHaveURL(/#s\/device\/night$/);
  await expect(card(page, 'night')).toBeVisible();
  await expect(card(page, 'display')).toBeHidden();
  await expect(page.locator('#nav a[data-slug="display"]')).toBeVisible();
});

test('the filter narrows the index and keeps the open setting open', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  await page.locator('#idxFilter').fill('night');
  await expect(page.locator('#nav a[data-slug="night"]')).toBeVisible();
  await expect(page.locator('#nav a[data-slug="stocks"]')).toBeHidden();
  await expect(page.locator('#nav a[data-slug="display"]')).toBeHidden();
  await expect(card(page, 'display')).toBeVisible();
  await page.locator('#idxFilter').fill('');
  await expect(generalCards(page)).toHaveCount(35);
});

test('a filter with no match says so and keeps a way back', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  await page.locator('#idxFilter').fill('zzzz');
  await expect(page.locator('#idxEmpty')).toBeVisible();
  await page.locator('#idxClear').click();
  await expect(page.locator('#idxEmpty')).toBeHidden();
  await expect(generalCards(page)).toHaveCount(35);
});

test('the old section links still show every card of the section', async ({ page }) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#mqttCard')).toBeVisible();
  await expect(card(page, 'display')).toBeVisible();
  await expect(card(page, 'night')).toBeVisible();
  // focus mode must not leak into the section route: every card of the section is there, not one. The exact count is
  // platform-dependent (the macOS-only cards stay hidden elsewhere), so it is a floor.
  expect(await page.locator('#general .card:visible').count()).toBeGreaterThan(30);
  await expect(page.locator('#crumb')).toBeHidden();
  await page.goto('/settings/#pages');
  await expect(page.locator('#pages')).toHaveClass(/on/);
});

test('one Save still applies every setting', async ({ page }) => {
  await page.goto('/settings/#s/device/night');
  await expect(page.locator('#save')).toHaveCount(1);
  await expect(page.locator('#save')).toBeVisible();
});

test('on a narrow screen the index stacks above the setting instead of a fixed column', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 900 });
  await page.goto('/settings/#s/device/display');
  const idx = await page.locator('#nav').boundingBox();
  const main = await page.locator('main').boundingBox();
  expect(idx.y + idx.height).toBeLessThanOrEqual(main.y + 2);
  await expect(card(page, 'display')).toBeVisible();
});

// A seeded config: night on, LAN off and nothing else, so the index has to tell three different states apart.
const seeded = { display: { language: 'en', theme: 'default' }, pages: [], night: { enabled: true }, lan: { enabled: false } };
async function seed(page, cfg) {
  await page.goto('/panel/style.css');
  await page.evaluate((c) => localStorage.setItem('pb-demo-config', JSON.stringify(c)), cfg);
}

test('a closed setting states its own value in the index', async ({ page }) => {
  await seed(page, seeded);
  await page.goto('/settings/#s/device/display');
  await expect(page.locator('#nav a[data-slug="night"] .st')).toHaveText('On');
  await expect(page.locator('#nav a[data-slug="wifi"] .st')).toHaveText('Off');
  await expect(page.locator('#nav a[data-slug="weather"] .st')).toHaveText('Not set');
  // a setting with no single value to report shows no label rather than an empty or invented one
  await expect(page.locator('#nav a[data-slug="calendars"] .st')).toHaveText('');
});

test('the index label follows an edit without a reload', async ({ page }) => {
  await seed(page, seeded);
  await page.goto('/settings/#s/device/night');
  await expect(page.locator('#nav a[data-slug="night"] .st')).toHaveText('On');  await page.locator('.switch:has([data-bind="night.enabled"])').click();
  await expect(page.locator('#nav a[data-slug="night"] .st')).toHaveText('Off');
});

test('a locale that has no translation for the new strings keeps the English ones', async ({ page }) => {
  await seed(page, { ...seeded, display: { language: 'de', theme: 'default' } });
  await page.goto('/settings/#s/device/display');
  // every shipped locale is complete, so drop the two keys at runtime and re-render: the fallback itself is what this
  // checks, not a half-translated dictionary that the completeness specs would reject
  await page.evaluate(() => {
    delete window.PhoneBoxI18n.STRINGS.de['s.area.device'];
    delete window.PhoneBoxI18n.STRINGS.de['s.idx.filter'];
    window.PhoneBoxI18n.applyDom();
    buildIndex();
  });
  await expect(page.locator('#nav .idx-title').nth(3)).toHaveText('Device');
  await expect(page.locator('#idxFilter')).toHaveAttribute('placeholder', 'Filter settings');
  await expect(page.locator('#nav')).not.toContainText('s.area.');
  await expect(page.locator('#nav')).not.toContainText('s.idx.');
});

test('a status label comes from a control inside its own card', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  const strays = await page.evaluate(() => [...document.querySelectorAll('#general .card[data-status]')]
    .filter((card) => !card.querySelector(`[data-bind="${card.dataset.status}"]`))
    .map((card) => `${card.dataset.slug}: ${card.dataset.status}`));
  expect(strays).toEqual([]);
});

test('at phone width nothing spills past the window', async ({ page }) => {
  await page.setViewportSize({ width: 512, height: 720 });
  for (const route of ['/settings/#webhooks', '/settings/#s/device/display']) {
    await page.goto(route);
    // a vertical scrollbar already shrinks clientWidth, so the honest bound is "never wider", not "exactly equal"
    const spill = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(spill, route).toBeLessThanOrEqual(0);
  }
});
