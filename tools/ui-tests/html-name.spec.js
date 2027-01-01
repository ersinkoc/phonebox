// Custom HTML: an optional name tells several of these cards apart in the layout editor (#2932). The phone never shows it.
const { test, expect } = require('@playwright/test');

const HTML = '<p id="own">Own content</p>';
const WIDGETS = [
  { id: 'named', type: 'html', x: 0, y: 0, w: 4, h: 3, options: { name: 'Voice', html: HTML } },
  { id: 'plain', type: 'html', x: 4, y: 0, w: 4, h: 3, options: { html: HTML } },
];

async function open(page, path, widgets = WIDGETS) {
  await page.goto('/panel/style.css');
  await page.evaluate((widgets) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      display: { language: 'en', theme: 'default', idleReturnSec: 0 },
      pages: [{ id: 'home', title: 'Home', widgets }],
    }));
  }, widgets);
  await page.goto(path);
}

test('the layout editor shows the name of a Custom HTML card, and nothing extra without one', async ({ page }) => {
  await page.setViewportSize({ width: 1300, height: 1400 });
  await open(page, '/settings/#pages');
  const cards = page.locator('#canvas .wb');
  await expect(cards).toHaveCount(2);
  await expect(cards.locator('b')).toHaveText(['Custom HTML', 'Custom HTML']);
  await expect(cards.locator('small')).toHaveText(['Voice', '']);
  // a card one row high has no room for the line: the tooltip has the name too
  await expect(cards.nth(0)).toHaveAttribute('title', 'Custom HTML · Voice');
  await expect(cards.nth(1)).toHaveAttribute('title', 'Custom HTML');
});

test('a name typed in the widget settings appears on its card and is saved', async ({ page }) => {
  await page.setViewportSize({ width: 1300, height: 1400 });
  await open(page, '/settings/#pages');
  const plain = page.locator('#canvas .wb').nth(1);
  await plain.click();
  const field = page.getByLabel('Name (shown in the layout editor only)');
  await expect(field).toHaveValue('');
  await field.fill('<b>Clock</b>');
  await field.blur();
  await expect(plain.locator('small')).toHaveText('<b>Clock</b>'); // as text, never as markup
  await page.locator('#save').click();
  await expect.poll(() => page.evaluate(() =>
    JSON.parse(localStorage.getItem('pb-demo-config')).pages[0].widgets[1].options.name)).toBe('<b>Clock</b>');
});

test('the card list of a Smart Stack shows the names, also right after typing one', async ({ page }) => {
  await page.setViewportSize({ width: 1300, height: 1400 });
  await open(page, '/settings/#pages', [{ id: 'stack', type: 'stack', x: 0, y: 0, w: 4, h: 3, options: {
    widgets: WIDGETS.map((w) => ({ id: w.id, type: w.type, enabled: true, options: w.options })) } }]);
  await page.locator('#canvas .wb').click();
  const rows = page.locator('.stack-row-name');
  await expect(rows).toHaveText(['Custom HTML · Voice', 'Custom HTML']);
  await rows.nth(1).click();
  const field = page.getByLabel('Name (shown in the layout editor only)');
  await field.fill('Clock');
  await field.blur();
  await expect(rows).toHaveText(['Custom HTML · Voice', 'Custom HTML · Clock']);
});

test('the phone draws a named Custom HTML card like one without a name', async ({ page }) => {
  await open(page, '/panel/');
  for (const id of ['named', 'plain']) {
    const card = page.locator(`.w[data-wid="${id}"]`);
    await expect(card.frameLocator('iframe').locator('#own')).toHaveText('Own content');
    await expect(card).not.toContainText('Voice');
  }
  const markup = (id) => page.locator(`.w[data-wid="${id}"]`).evaluate((el) => {
    const copy = el.cloneNode(true);
    copy.querySelector('iframe').removeAttribute('srcdoc'); // carries a random token per frame
    return copy.innerHTML;
  });
  expect(await markup('named')).toBe(await markup('plain'));
});
