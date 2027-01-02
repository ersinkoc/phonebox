// The Gauge's needle look: which way it points, that a reading only turns the needle, and that it can be read when small.
const { test, expect } = require('@playwright/test');

const gauge = (metric, x, y, w, h, options = {}) => ({ id: `${metric}-${x}-${y}`, type: 'gauge', x, y, w, h, options: { metric, look: 'needle', ...options } });

async function open(page, widgets, display = {}) {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate(([widgets, display]) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      display: { idleReturnSec: 0, ...display }, pages: [{ id: 'p', title: 'P', enabled: true, widgets }] }));
  }, [widgets, display]);
  await page.goto('/panel/');
  await expect(page.locator('.w-gauge .g-val').first()).toHaveText(/\d/);
}

test('the needle leans from the left end to the right one, and stays on the scale', async ({ page }) => {
  await page.goto('/panel/');
  expect(await page.evaluate(async () => {
    const { needleAngle } = await import('/panel/rings.js');
    return [-20, 0, 25, 50, 100, 180, null].map(needleAngle);
  })).toEqual([-60, -60, -30, 0, 60, 60, -60]);
});

test('a new reading turns the needle without drawing the meter again', async ({ page }) => {
  await open(page, [gauge('cpu', 0, 0, 3, 3)]);
  const meter = page.locator('.g-meter'), lean = () => meter.evaluate((el) => el.style.getPropertyValue('--lean'));
  await meter.evaluate((el) => {
    window.changed = 0;
    new MutationObserver((all) => { window.changed += all.length; }).observe(el.querySelector('svg'), { childList: true, subtree: true, attributes: true });
    new MutationObserver((all) => { window.changed += all.filter((m) => m.target === el).length; }).observe(el, { childList: true });
  });
  const before = await lean();
  await expect.poll(lean, { timeout: 15_000 }).not.toBe(before);
  expect(await page.evaluate(() => window.changed)).toBe(0);
  // both in one call: a reading may arrive between two
  const [angle, shown] = await meter.evaluate((el) => [parseFloat(el.style.getPropertyValue('--lean')), parseFloat(el.closest('.w-gauge').querySelector('.g-val').textContent)]);
  expect(Math.abs((angle + 60) / 120 * 100 - shown)).toBeLessThan(1.5);
});

test('the red end begins where the reading turns amber, and a battery has none', async ({ page }) => {
  await page.goto('/panel/');
  const red = await page.evaluate(async () => {
    const { meterSvg } = await import('/panel/rings.js');
    return [0.85, 0, 1, Infinity, NaN].map((hot) => meterSvg(hot).includes('nm-hot'));
  });
  expect(red).toEqual([true, false, false, false, false]);
  await open(page, [gauge('gputemp', 0, 0, 3, 3), gauge('pcbattery', 3, 0, 3, 3)]);
  const start = await page.locator('.w-gauge').nth(0).locator('.nm-hot').evaluate((el) => {
    const { x, y } = el.getPointAtLength(0);
    return Math.atan2(x - 50, 53 - y) * 180 / Math.PI;
  });
  expect(Math.abs(start - 30), `the red end starts at ${start} degrees`).toBeLessThan(0.5); // 75 °C of 100: 30 degrees right of the middle
  await expect(page.locator('.w-gauge').nth(1).locator('.nm-hot')).toHaveCount(0);
});

for (const [w, h] of [[2, 2], [2, 3], [3, 2], [6, 2], [2, 6], [12, 6]]) {
  test(`${w} by ${h}: the meter, its figure and its name stay inside the card, apart from each other`, async ({ page }) => {
    await open(page, [gauge('ram', 0, 0, w, h)]);
    const at = await page.locator('.w-gauge').evaluate((card) => {
      const box = (el) => { const { left, right, top, bottom, width } = el.getBoundingClientRect(); return { left, right, top, bottom, width }; };
      return { card: box(card), arc: box(card.querySelector('.nm-arc')), hub: box(card.querySelector('.nm-hub')), value: box(card.querySelector('.g-val')), label: box(card.querySelector('.g-label')) };
    });
    for (const part of ['arc', 'hub', 'value', 'label']) {
      expect(at[part].left, part).toBeGreaterThanOrEqual(at.card.left);
      expect(at[part].right, part).toBeLessThanOrEqual(at.card.right);
      expect(at[part].top, part).toBeGreaterThanOrEqual(at.card.top);
      expect(at[part].bottom, part).toBeLessThanOrEqual(at.card.bottom);
    }
    expect(at.value.top).toBeGreaterThanOrEqual(at.hub.bottom - 2);
    expect(at.label.top).toBeGreaterThanOrEqual(at.value.bottom - 2);
    expect(at.arc.width).toBeGreaterThan(55); // the scale of the smallest one
  });
}

for (const theme of ['default', 'white', 'instrument', 'terminal', 'neumorphism', 'depth', 'liquid-glass', 'paper', 'tiles', 'tape-deck']) {
  test(`${theme}: the scale is in the text colour, the needle in the colour of the reading`, async ({ page }) => {
    await open(page, [gauge('cpu', 0, 0, 3, 3), gauge('cpu', 3, 0, 3, 3, { look: 'ring' })], { theme });
    const colours = await page.locator('.w-gauge').first().evaluate((card) => {
      const probe = document.createElement('i'); probe.style.color = 'var(--text)'; card.append(probe);
      const text = getComputedStyle(probe).color; probe.style.color = 'var(--q)';
      const q = getComputedStyle(probe).color; probe.remove();
      return { text, q, mark: getComputedStyle(card.querySelector('.nm-mark')).stroke, needle: getComputedStyle(card.querySelector('.nm-needle')).fill };
    });
    expect(colours.mark).toBe(colours.text);
    expect(colours.needle).toBe(colours.q);
    await expect(page.locator('.w-gauge').nth(1).locator('.g-dial .fg')).toHaveCount(1); // the ring is what it was
  });
}

test('Reduce motion: the needle jumps', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await open(page, [gauge('cpu', 0, 0, 3, 3)]);
  expect(await page.locator('.nm-needle').evaluate((el) => getComputedStyle(el).transitionProperty)).toBe('none');
});
