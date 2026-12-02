const { test, expect } = require('@playwright/test');

test.use({ hasTouch: true });

// Automatic rotation steps on the panel itself: quiet steps, skips while the
// panel is busy, and a rule's hold and back stay intact.
async function demo(page) {
  await page.goto('/panel/');
  return page.evaluate(async () => {
    const M = await import('/panel/main.js');
    M.cfg.display.rotationEnabled = true;
    M.cfg.display.rotationSec = 5;
    M.cfg.display.touchGraceSec = 0;
    M.cfg.display.minDwellSec = 0;
    return { pages: M.pages.length };
  });
}

async function state(page) {
  return page.evaluate(async () => {
    const M = await import('/panel/main.js');
    return {
      cur: M.curPage, nav: M.navQueue.length, hold: !!M.ruleHold,
      paused: M.pagePaused, cards: document.querySelectorAll('#navCard.on, #navChip.on').length,
    };
  });
}

// waitForFunction does not await async predicates (a pending promise is
// truthy), so poll synchronously instead.
async function waitFor(page, fn, timeout = 12000) {
  const end = Date.now() + timeout;
  for (;;) {
    if (await fn()) return;
    if (Date.now() > end) throw new Error('timed out waiting for condition');
    await page.waitForTimeout(250);
  }
}

test('rotation steps quietly to the next page', async ({ page }) => {
  const start = await demo(page);
  expect(start.pages).toBeGreaterThanOrEqual(3);
  const first = (await state(page)).cur;
  await waitFor(page, async () => (await state(page)).cur !== first);
  const s = await state(page);
  expect(s.cur).not.toBe(first);
  expect(s.cards).toBe(0);
  expect(s.nav).toBe(0);
});

test('rotation skips while touched or paused', async ({ page }) => {
  await demo(page);
  await page.evaluate(async () => {
    const M = await import('/panel/main.js');
    M.cfg.display.touchGraceSec = 120;
  });
  await page.touchscreen.tap(390, 180);
  const touched = (await state(page)).cur;
  await page.waitForTimeout(6500);
  expect((await state(page)).cur).toBe(touched);
  await page.evaluate(async () => {
    const M = await import('/panel/main.js');
    M.cfg.display.touchGraceSec = 0;
    M.setPagePaused(true);
  });
  const paused = (await state(page)).cur;
  await page.waitForTimeout(6500);
  expect((await state(page)).cur).toBe(paused);
  await page.evaluate(async () => (await import('/panel/main.js')).setPagePaused(false));
  await waitFor(page, async () => (await state(page)).cur !== paused);
});

test('rotation paces itself with the minimum dwell', async ({ page }) => {
  const start = await demo(page);
  await page.evaluate(async () => {
    const M = await import('/panel/main.js');
    M.cfg.display.minDwellSec = 30;
  });
  // the first step still happens on the interval (no automatic switch yet)
  await waitFor(page, async () => (await state(page)).cur !== start.cur);
  // right after a step, the dwell window blocks the next one
  expect(await page.evaluate(async () => (await import('/panel/main.js')).rotationDue(Date.now()))).toBeNull();
  // ...and with the dwell off, a later moment is due again
  const advances = await page.evaluate(async () => {
    const M = await import('/panel/main.js');
    M.cfg.display.minDwellSec = 0;
    return M.rotationDue(Date.now() + 120000);
  });
  expect(advances).not.toBeNull();
});

test('rotation is not dragged home by the idle return', async ({ page }) => {
  const start = await demo(page);
  await page.evaluate(async () => {
    (await import('/panel/main.js')).cfg.display.idleReturnSec = 6;
  });
  // collect visited pages; every step must follow rotation order, never a jump home
  const seen = [];
  let last = -1;
  const t0 = Date.now();
  while (Date.now() - t0 < 16000) {
    await page.waitForTimeout(1000);
    const cur = (await state(page)).cur;
    if (cur !== last) { seen.push(cur); last = cur; }
  }
  expect(seen.length).toBeGreaterThanOrEqual(2);
  const n = start.pages;
  for (let i = 1; i < seen.length; i++) expect(seen[i]).toBe((seen[i - 1] + 1) % n);
}, { timeout: 60000 });

test('a rule hold pauses rotation and its back lands', async ({ page }) => {
  const start = await demo(page);
  const from = (await state(page)).cur;
  const other = (from + 2) % start.pages;
  await page.evaluate(async (idx) => {
    const M = await import('/panel/main.js');
    M.requestPage({ page: idx + 1, rule: 'spectest', name: 'Spec', detail: '', hold: true, priority: 5, countdown: 0 });
  }, other);
  await waitFor(page, async () => (await state(page)).hold);
  await waitFor(page, async () => (await state(page)).cur === other);
  await page.waitForTimeout(6500);
  // rotation skipped the held page instead of queueing behind it
  expect((await state(page)).cur).toBe(other);
  const foreign = await page.evaluate(async () => (await import('/panel/main.js')).navQueue.filter((r) => !r.rule || r.rule !== 'spectest').length);
  expect(foreign).toBe(0);
  await page.evaluate(async () => (await import('/panel/main.js')).requestBack('spectest'));
  await waitFor(page, async () => (await state(page)).cur === from);
  expect((await state(page)).hold).toBe(false);
});
