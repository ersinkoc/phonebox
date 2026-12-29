// resolvePage (#1687 follow-up): a string that is a configured page's id names that page, even switched
// off — a rule targeting a disabled page whose id is "2" must not open the second enabled page. A numeric
// string that is no page's id keeps its /api/goto meaning of a 1-based position among the enabled pages.
const { test, expect } = require('@playwright/test');

const note = (id) => ({ id, type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: id } });

test('a disabled page id resolves to none, an enabled numeric id to its own page, a bare number to its position', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      pages,
    }));
  }, [
    { id: 'home', title: 'Home', widgets: [note('a')] },
    { id: '2', title: 'Two', enabled: false, widgets: [note('b')] },
    { id: 'three', title: 'Three', widgets: [note('c')] },
    { id: '7', title: 'Seven', widgets: [note('d')] },
  ]);
  await page.goto('/panel/');
  await expect(page.locator('.w-note').first()).toBeVisible();
  const resolved = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    return {
      disabledId: m.resolvePage('2'),
      numericId: m.resolvePage('7'),
      bareNumber: m.resolvePage('3'),
      numberRef: m.resolvePage(2),
      byId: m.resolvePage('three'),
      byTitle: m.resolvePage('seven'),
      missing: m.resolvePage('nope'),
    };
  });
  // enabled pages in order: home (0), three (1), 7 (2); the disabled "2" is not among them
  expect(resolved).toEqual({ disabledId: -1, numericId: 2, bareNumber: 2, numberRef: 1, byId: 1, byTitle: 2, missing: -1 });
});
