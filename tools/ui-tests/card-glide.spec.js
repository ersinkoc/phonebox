// A card with a new place in the layout glides there from its old one.
const { test, expect } = require('@playwright/test');

const WIDGETS = [
  { id: 'a', type: 'note', x: 0, y: 0, w: 4, h: 3, options: { text: 'A' } },
  { id: 'b', type: 'note', x: 6, y: 0, w: 4, h: 3, options: { text: 'B' } },
];

async function open(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(([widgets, display]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [],
    display: { idleReturnSec: 0, ...display }, pages: [{ id: 'p', title: 'P', enabled: true, widgets }] })), [WIDGETS, display]);
  await page.goto('/panel/');
  await expect(page.locator('[data-wid="b"]')).toBeVisible();
}

/** Puts another layout on the page; what moves, from where, and where everything is in the end. */
const change = (page, edit) => page.evaluate(async (edit) => {
  const { cfg, buildLayout } = await import('/panel/main.js');
  const box = (id) => document.querySelector(`[data-wid="${id}"]`), left = (id) => { const r = box(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(Math.round); };
  const before = left('a');
  Object.assign(cfg.pages[0], edit.page || {});
  cfg.pages[0].widgets = cfg.pages[0].widgets.map((w) => ({ ...w, ...(edit[w.id] || {}) }));
  if (edit.theme) cfg.display = { ...cfg.display, theme: edit.theme }; // builds every card again
  buildLayout();
  const moving = ['a', 'b'].filter((id) => box(id).getAnimations().some((x) => x.effect.getTiming().duration === 420));
  const first = left('a');
  for (const id of moving) box(id).getAnimations().forEach((x) => x.finish());
  return { before, moving, first, last: left('a') };
}, edit);

for (const [name, more] of [['the cards kept', {}], ['every card built again', { theme: 'midnight' }]]) {
  test(`a moved card starts where it was, the others stay: ${name}`, async ({ page }) => {
    await open(page);
    const { before, moving, first, last } = await change(page, { a: { x: 1, y: 3, w: 5 }, ...more });
    expect(moving).toEqual(['a']);
    first.forEach((v, i) => expect(Math.abs(v - before[i])).toBeLessThanOrEqual(1));
    expect(last[0]).toBeGreaterThan(before[0]);
    expect(last[1]).toBeGreaterThan(before[1]);
  });
}

test('nothing glides when only the content changes', async ({ page }) => {
  await open(page);
  expect((await change(page, { a: { options: { text: 'Other' } } })).moving).toEqual([]);
});

test('nothing glides with reduced motion or on e-ink', async ({ page }) => {
  await open(page, { eInk: true });
  expect((await change(page, { a: { x: 1, y: 3 } })).moving).toEqual([]);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await open(page);
  expect((await change(page, { a: { x: 1, y: 3 } })).moving).toEqual([]);
});

test('nothing glides after a rotation', async ({ page }) => {
  await page.setViewportSize({ width: 900, height: 420 });
  await open(page);
  await page.setViewportSize({ width: 420, height: 900 });
  await page.waitForTimeout(600);
  expect(await page.evaluate(() => document.querySelector('[data-wid="a"]').getAnimations().length)).toBe(0);
});

test('a moved card arrives, and leaves nothing behind', async ({ page }) => {
  await open(page);
  await page.evaluate(async () => {
    const { cfg, buildLayout } = await import('/panel/main.js');
    cfg.pages[0].widgets = cfg.pages[0].widgets.map((w) => (w.id === 'a' ? { ...w, y: 3 } : w));
    buildLayout();
  });
  const card = page.locator('[data-wid="a"]');
  expect(await card.evaluate((el) => el.getAnimations().length)).toBeGreaterThan(0);
  await expect.poll(() => card.evaluate((el) => el.getAnimations().length)).toBe(0);
  expect(await card.evaluate((el) => getComputedStyle(el).transform)).toBe('none');
});
