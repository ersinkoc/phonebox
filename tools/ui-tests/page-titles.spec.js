// A page title the user typed stays exactly as typed, also when it happens to be a word of the catalog;
// a template page's title follows the interface language. The two are told apart by p.titleFromTemplate:
// template pages carry it, typing in the Settings title field clears it.
const { test, expect } = require('@playwright/test');

test('an unmarked page title stays as typed while a template title follows the language', async ({ page }) => {
  // the panel starts in zh-Hant, where "Clock" is a catalog word
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'zh-Hant' },
      pages: [
        { id: 'unmarked', title: 'Clock', enabled: true, widgets: [] }, // every page that exists today: no marker
        { id: 'marked', title: 'Clock', titleFromTemplate: true, enabled: true, widgets: [] }, // a template page's title
      ],
    }));
  });
  await page.goto('/panel/');
  const translated = await page.evaluate(() => window.PhoneBoxI18n.tp('Clock'));
  expect(translated).not.toBe('Clock'); // the catalog really translates the word, or this proves nothing
  const labels = await page.locator('.dot .dot-nm').allTextContents();
  expect(labels[0]).toBe('Clock'); // an unmarked title stays exactly as typed, also when it is a catalog word
  expect(labels[1]).toBe(translated); // a template title follows the language
});

test('typing a title through the Settings field clears the template marker', async ({ page }) => {
  await page.goto('/settings/');
  // every page arrives as a template page; typing in a title field makes that page's title the user's own
  await page.evaluate(() => { cfg.pages.forEach((p) => { p.titleFromTemplate = true; }); renderPageEditor(); changed(); });
  await page.evaluate(() => {
    // the title field of the first page card: the text input without the icon input's maxlength
    const input = document.querySelector('.pe-card .pe-bar input[type="text"]:not(.icon-input)');
    input.value = 'My own name';
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  const state = await page.evaluate(() => cfg.pages.map((p) => [p.title, p.titleFromTemplate]));
  const typed = state.find(([title]) => title === 'My own name');
  expect(typed).toBeTruthy(); // the field's page is among the config's pages
  expect(typed[1]).toBe(false); // typing cleared the marker: the title stays as typed from now on
});

test('a page added from a template is stored in English and shown in the language of Settings', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg?.pages?.length && catalogRaw?.templates?.length);
  // a template whose name has a Turkish translation, picked from the list as a user does
  const tpl = await page.evaluate(() => {
    window.PhoneBoxI18n.setLang('tr'); localizeCatalog();
    const raw = catalogRaw.templates.find((x) => tc(x.title) !== x.title);
    openTemplates(null);
    [...document.querySelectorAll('.tpl')].find((b) => b.querySelector('b')?.textContent.includes(tc(raw.title))).click();
    return { title: raw.title, shown: tc(raw.title) };
  });
  const added = await page.evaluate(() => cfg.pages[cfg.pages.length - 1]);
  expect([added.title, added.titleFromTemplate]).toEqual([tpl.title, true]);
  await expect(page.locator('.pt-name').last()).toHaveText(tpl.shown);
  await expect(page.locator('.pe-card .pe-bar input[type="text"]:not(.icon-input)')).toHaveValue(tpl.shown);
});
