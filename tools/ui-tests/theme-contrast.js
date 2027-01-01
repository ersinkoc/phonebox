// What the theme specs share: the panel with a theme on, every template page of it, and the contrast of its text.
const templates = require('../../agent/PhoneBox.Agent/templates.json');

/** Opens the panel in a theme with these pages (the template pages when none are given). */
async function open(page, theme, { display = {}, shortcuts, pages, ...rest } = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((config) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  }, {
    night: { enabled: false }, rules: [], ...rest, ...(shortcuts ? { shortcuts } : {}), display: { idleReturnSec: 0, theme, ...display },
    pages: pages || templates.map((t) => ({ id: t.id, title: t.title, enabled: true, widgets: t.widgets.map((w, i) => ({ id: `${t.id}-${i}`, ...w })) })),
  });
  await page.goto('/panel/');
  await page.locator('#pager > .page .w').first().waitFor();
}

/** Text below `min`:1 on the page at `index`, where the surface under it is a plain colour. */
function lowContrast(page, index, min) {
  return page.evaluate(([index, min]) => {
    const parse = (c) => {
      const srgb = c.match(/color\(srgb ([^)]+)\)/), m = c.match(/rgba?\(([^)]+)\)/);
      const [r, g, b, a = 1] = (srgb || m || ['', ''])[1].split(/[ ,/]+/).filter(Boolean).map(Number);
      return srgb ? { r: r * 255, g: g * 255, b: b * 255, a } : { r, g, b, a };
    };
    const over = (t, u) => ({ r: t.r * t.a + u.r * (1 - t.a), g: t.g * t.a + u.g * (1 - t.a), b: t.b * t.a + u.b * (1 - t.a), a: 1 });
    const lum = ({ r, g, b }) => {
      const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
      return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
    };
    const surface = (el) => {
      const layers = [];
      for (let e = el; e && e.nodeType === 1; e = e.parentElement) {
        const cs = getComputedStyle(e), c = parse(cs.backgroundColor);
        if (cs.backgroundImage !== 'none') return null;
        if (c.a > 0) { layers.push(c); if (c.a >= 1) return layers.reduceRight((u, t) => over(t, u)); }
      }
      return null;
    };
    const root = document.querySelectorAll('#pager > .page')[index], bad = [], seen = new Set();
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      const el = n.parentElement;
      if (!n.textContent.trim() || seen.has(el) || el.closest('svg, canvas, [aria-hidden="true"], [hidden]')) continue;
      seen.add(el);
      const box = el.getBoundingClientRect(), cs = getComputedStyle(el), under = surface(el);
      if (!box.width || !box.height || cs.visibility === 'hidden' || !under) continue;
      const [hi, lo] = [lum(over(parse(cs.color), under)), lum(under)].sort((a, b) => b - a), ratio = (hi + 0.05) / (lo + 0.05);
      if (ratio < min) bad.push(`${[...(el.closest('.w')?.classList || [])].join('.')} ${el.className} "${n.textContent.trim().slice(0, 24)}" ${ratio.toFixed(2)}`);
    }
    return bad;
  }, [index, min]);
}

/** A test per group of template pages: every text on a plain surface has to keep `min`:1. */
function templatePagesStayReadable(test, expect, theme, min = 3) {
  test(`text stays readable on every template page: ${theme}`, async ({ page }) => {
    test.setTimeout(90_000);
    await page.setViewportSize({ width: 780, height: 360 });
    await open(page, theme);
    const bad = [];
    for (let i = 0; i < templates.length; i++) {
      await page.evaluate((i) => { const p = document.querySelector('#pager'); p.scrollTo({ left: i * p.clientWidth, behavior: 'instant' }); }, i);
      await page.waitForTimeout(400);
      bad.push(...(await lowContrast(page, i, min)).map((line) => `${templates[i].id}: ${line}`));
    }
    expect(bad).toEqual([]);
  });
}

module.exports = { open, lowContrast, templatePagesStayReadable, templates };
