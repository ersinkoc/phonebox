// Dynamic Liquid Glass (Tier 1 WebGL1 living 4-edge optics + Tier 2 Canvas / Tier 3 CSS fallbacks)
const { test, expect } = require('@playwright/test');
const { fakeWeather } = require('./weather');

test.beforeEach(({ page }) => fakeWeather(page));

const CARDS = [
  { id: 'clock', type: 'clock', x: 0, y: 0, w: 4, h: 3 },
  { id: 'cpu', type: 'stat', x: 4, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
  { id: 'gauge', type: 'gauge', x: 8, y: 0, w: 4, h: 3, options: { metric: 'gpu' } },
  { id: 'weather', type: 'weather', x: 0, y: 3, w: 8, h: 3 },
  { id: 'ram', type: 'stat', x: 8, y: 3, w: 4, h: 3, options: { metric: 'ram' } },
];

function collectErrors(page) {
  const errors = [];
  page.on('pageerror', (err) => errors.push(`pageerror: ${err.message}`));
  page.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(`console.error: ${msg.text()}`);
  });
  return errors;
}

async function show(page, display = {}, widgets = CARDS, wallpaperRev) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display, widgets, wallpaperRev }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      display: { idleReturnSec: 0, theme: 'liquid-glass', artTint: false, ...display },
      pages: ['one', 'two', 'three'].map((id) => ({
        id,
        title: id,
        widgets: widgets.map((w) => ({ ...w, id: id + '-' + w.id })),
      })),
      ...(wallpaperRev ? { wallpaperRev } : {}),
    }));
  }, { display, widgets, wallpaperRev });
  await page.goto('/panel/');
  await expect(page.locator('.w').first()).toBeVisible();
}

async function cardContrast(page, card, vars = ['--text', '--muted', '--dim']) {
  await page.addStyleTag({ content: '.w * { visibility: hidden !important; } *, *::before, *::after { transition: none !important; }' });
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const box = await card.boundingBox();
  const clip = {
    x: Math.round(box.x + 8),
    y: Math.round(box.y + 8),
    width: Math.max(8, Math.round(box.width - 16)),
    height: Math.max(8, Math.round(box.height - 16)),
  };
  const shot = await page.screenshot({ clip });
  return page.evaluate(async ({ b64, vars }) => {
    const img = new Image();
    img.src = 'data:image/png;base64,' + b64;
    await img.decode();
    const c = document.createElement('canvas');
    c.width = img.width;
    c.height = img.height;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0);
    const d = g.getImageData(0, 0, c.width, c.height).data;
    const lin = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
    const lum = (r, g, b) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
    let bright = 0;
    for (let i = 0; i < d.length; i += 4) bright = Math.max(bright, lum(d[i], d[i + 1], d[i + 2]));
    const decodeRgb = (cssColor) => {
      const fc = document.createElement('canvas');
      fc.width = 1;
      fc.height = 1;
      const fgCtx = fc.getContext('2d');
      fgCtx.fillStyle = cssColor;
      fgCtx.fillRect(0, 0, 1, 1);
      return fgCtx.getImageData(0, 0, 1, 1).data;
    };
    const out = {};
    for (const v of vars) {
      const probe = document.createElement('span');
      probe.style.color = `var(${v})`;
      document.body.appendChild(probe);
      const [cr, cg, cb] = decodeRgb(getComputedStyle(probe).color);
      probe.remove();
      const text = lum(cr, cg, cb);
      out[v] = (Math.max(text, bright) + 0.05) / (Math.min(text, bright) + 0.05);
    }
    return out;
  }, { b64: shot.toString('base64'), vars });
}

test('Tier 1 WebGL activates, parks rAF at idle (0% idle GPU), wakes on scroll/pointer, and pauses in Night mode', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);

  await expect(page.locator('#lgGl')).toHaveCount(1);
  await expect(page.locator('body')).toHaveClass(/lg-gl-on/);
  await expect(page.locator('#pager > .page').first()).toHaveClass(/lg-lens-on/);
  await expect(page.locator('.lg-lens')).toHaveCount(0);

  // Confirm live WebGL renders initial settled frame then parks rAF cleanly to 0% idle GPU/CPU usage
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBeGreaterThan(0);
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);
  const settled = await page.evaluate(() => ({
    mode: window.__pbLiquidGlass.mode,
    cardCount: window.__pbLiquidGlass.cardCount,
    activeFrames: window.__pbLiquidGlass.activeFrames,
  }));
  expect(settled.mode).toBe('webgl');
  expect(settled.cardCount).toBeGreaterThanOrEqual(4);
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBe(settled.activeFrames);
  expect(await page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);

  // Scroll wakes rAF for live refraction and parks cleanly once settled
  await page.evaluate(() => {
    const p = document.getElementById('pager');
    p.style.scrollSnapType = 'none';
    p.scrollLeft = Math.round(p.clientWidth * 0.35);
    p.dispatchEvent(new Event('scroll'));
  });
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBeGreaterThan(settled.activeFrames);
  await page.evaluate(() => {
    const p = document.getElementById('pager');
    p.scrollLeft = 0;
    p.style.scrollSnapType = '';
    p.dispatchEvent(new Event('scroll'));
  });
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);

  // Press-and-hold touch liquid bulge wakes rAF, Night mode pauses it immediately, and release parks cleanly
  const beforeTouch = await page.evaluate(() => window.__pbLiquidGlass.activeFrames);
  const card = page.locator('.w-weather').first();
  const box = await card.boundingBox();
  await page.mouse.move(box.x + box.width * 0.5, box.y + box.height * 0.5);
  await page.mouse.down();
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBeGreaterThan(beforeTouch);

  await page.evaluate(() => document.body.classList.add('night'));
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);
  const nightFrames = await page.evaluate(() => window.__pbLiquidGlass.activeFrames);
  await page.waitForTimeout(250);
  expect(await page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBe(nightFrames);

  await page.mouse.up();
  await page.evaluate(() => document.body.classList.remove('night'));
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBeGreaterThan(nightFrames);
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);

  // Cards leave fill/outer shadow to WebGL and keep only a crisp native-DPI vector rim (inset-only shadow, no outer drop shadow)
  const cardStyle = await page.locator('.w-stat').first().evaluate((el) => ({
    bg: getComputedStyle(el).backgroundColor,
    shadow: getComputedStyle(el).boxShadow,
    border: getComputedStyle(el).borderTopColor,
  }));
  expect(cardStyle.bg).toBe('rgba(0, 0, 0, 0)');
  expect(cardStyle.shadow.split(/,(?![^(]*\))/).every((part) => part.includes('inset'))).toBe(true);
  expect(cardStyle.border).not.toBe('rgba(0, 0, 0, 0)');
  expect(errors).toEqual([]);
});

test('zero-copy #pager > #lgGl stays compositor-locked with 0px scroll separation, no mid-swipe resize, and clean fallback', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#pager > #lgGl')).toHaveCount(1);
  await expect(page.locator('.lg-gl-stamp')).toHaveCount(0);

  const info = await page.evaluate(() => {
    const p = document.getElementById('pager');
    const c = document.getElementById('lgGl');
    const pages = [...p.children].filter((el) => el.classList.contains('page') && !el.classList.contains('sub-page'));
    return {
      compositorLocked: window.__pbLiquidGlass.compositorLocked,
      stampCount: window.__pbLiquidGlass.stampCount,
      isLastChild: p.lastElementChild === c,
      scrollWidth: p.scrollWidth,
      expectedWidth: pages.length * p.clientWidth,
      bufW: c.width,
      bufH: c.height,
    };
  });
  expect(info.compositorLocked).toBe(true);
  expect(info.stampCount).toBe(0);
  expect(info.isLastChild).toBe(true);
  expect(info.scrollWidth).toBe(info.expectedWidth);

  // Mid-swipe: #lgGl moves natively with #pager's content (0.00px separation from Page 1) with ZERO buffer reallocation
  const mid = await page.evaluate(async () => {
    const p = document.getElementById('pager');
    const c = document.getElementById('lgGl');
    const pg0 = p.querySelector(':scope > .page');
    p.style.scrollSnapType = 'none';
    p.scrollLeft = Math.round(p.clientWidth * 0.35);
    p.dispatchEvent(new Event('scroll'));
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    const cr = c.getBoundingClientRect();
    const pr = pg0.getBoundingClientRect();
    return {
      sep: Math.hypot(cr.left - pr.left, cr.top - pr.top),
      bufW: c.width,
      bufH: c.height,
    };
  });
  expect(mid.sep).toBeLessThan(0.5);
  expect(mid.bufW).toBe(info.bufW);
  expect(mid.bufH).toBe(info.bufH);

  // Tier 3 safe-gfx disposes #lgGl cleanly and restores it inside #pager when turned off
  await page.evaluate(() => document.documentElement.classList.add('safe-gfx'));
  await expect(page.locator('#lgGl')).toHaveCount(0);
  await page.evaluate(() => document.documentElement.classList.remove('safe-gfx'));
  await expect(page.locator('#pager > #lgGl')).toHaveCount(1);
  expect(errors).toEqual([]);
});

test('unrelated DOM mutations do not wake parked rAF or throw errors', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);

  const before = await page.evaluate(() => window.__pbLiquidGlass.activeFrames);
  await page.evaluate(() => {
    for (let i = 0; i < 10; i++) {
      document.body.classList.toggle('unrelated-toast-flag');
      document.documentElement.style.setProperty('--unrelated-widget-var', String(i));
      const div = document.createElement('div');
      div.className = 'unrelated-node';
      document.body.appendChild(div);
      div.remove();
    }
    document.body.classList.remove('unrelated-toast-flag');
  });
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBe(before);
  expect(await page.evaluate(() => window.__pbLiquidGlass.rafActive)).toBe(false);
  expect(errors).toEqual([]);
});

test('webglcontextlost cleanly falls back to Tier 2 Canvas without blank cards or errors', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(1);

  await page.evaluate(() => {
    const c = document.getElementById('lgGl');
    c.dispatchEvent(new Event('webglcontextlost', { cancelable: true }));
  });

  await expect(page.locator('#lgGl')).toHaveCount(0);
  await expect(page.locator('.lg-lens').first()).toBeVisible();
  const state = await page.evaluate(() => ({
    mode: window.__pbLiquidGlass.mode,
    reason: window.__pbLiquidGlass.fallbackReason,
    lgGlOn: document.body.classList.contains('lg-gl-on'),
  }));
  expect(state).toEqual({ mode: 'canvas', reason: 'context-lost', lgGlOn: false });
  expect(errors).toEqual([]);
});

test('missing WebGL cleanly falls back to Tier 2 Canvas on boot without errors', async ({ page }) => {
  const errors = collectErrors(page);
  await page.addInitScript(() => {
    const orig = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (type, ...rest) {
      if (type === 'webgl' || type === 'experimental-webgl') return null;
      return orig.call(this, type, ...rest);
    };
  });
  await show(page);

  await expect(page.locator('#lgGl')).toHaveCount(0);
  await expect(page.locator('.lg-lens').first()).toBeVisible();
  const state = await page.evaluate(() => ({
    mode: window.__pbLiquidGlass.mode,
    reason: window.__pbLiquidGlass.fallbackReason,
  }));
  expect(state).toEqual({ mode: 'canvas', reason: 'no-webgl' });
  expect(errors).toEqual([]);
});

test('forceFallback and restoreWebGL transition cleanly between Tier 1 WebGL and Tier 2 Canvas', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(1);

  await page.evaluate(() => window.__pbLiquidGlass.forceFallback('slow-fps-test'));
  await expect(page.locator('#lgGl')).toHaveCount(0);
  await expect(page.locator('.lg-lens').first()).toBeVisible();
  expect(await page.evaluate(() => window.__pbLiquidGlass.mode)).toBe('canvas');
  expect(await page.evaluate(() => window.__pbLiquidGlass.fallbackReason)).toBe('slow-fps-test');

  await page.evaluate(() => window.__pbLiquidGlass.restoreWebGL());
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await expect(page.locator('.lg-lens')).toHaveCount(0);
  expect(await page.evaluate(() => window.__pbLiquidGlass.mode)).toBe('webgl');
  expect(errors).toEqual([]);
});

test('prefers-reduced-motion steps down to Tier 2 Canvas and restores cleanly', async ({ page }) => {
  const errors = collectErrors(page);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(0);
  await expect(page.locator('.lg-lens').first()).toBeVisible();
  expect(await page.evaluate(() => window.__pbLiquidGlass.mode)).toBe('canvas');
  expect(await page.evaluate(() => window.__pbLiquidGlass.fallbackReason)).toBe('reduced-motion');
  expect(errors).toEqual([]);
});

test('Tier 3 CSS fallbacks (safe-gfx, e-ink, no-shadows, reduced-transparency) dispose WebGL and keep cards visible', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);

  for (const [sel, cls] of [['html', 'safe-gfx'], ['body', 'e-ink'], ['body', 'no-shadows']]) {
    await expect(page.locator('#lgGl')).toHaveCount(1);
    await page.locator(sel).evaluate((el, c) => el.classList.add(c), cls);
    await expect(page.locator('#lgGl'), cls).toHaveCount(0);
    await expect(page.locator('.lg-lens'), cls).toHaveCount(0);
    expect(await page.evaluate(() => window.__pbLiquidGlass.mode), cls).toBe('css');
    const bg = await page.locator('.w-stat').first().evaluate((el) => getComputedStyle(el).backgroundColor);
    expect(bg, cls).not.toBe('rgba(0, 0, 0, 0)');
    await page.locator(sel).evaluate((el, c) => el.classList.remove(c), cls);
  }
  await expect(page.locator('#lgGl')).toHaveCount(1);

  // Reduced transparency also drops WebGL cleanly
  const cdp = await page.context().newCDPSession(page);
  await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-reduced-transparency', value: 'reduce' }] });
  await expect(page.locator('#lgGl')).toHaveCount(0);
  expect(await page.evaluate(() => window.__pbLiquidGlass.mode)).toBe('css');
  expect(errors).toEqual([]);
});

test('Vivid and Immersive album-tint modes keep Tier 1 WebGL active with album-tint refraction and WCAG >= 4.5:1 contrast', async ({ page }) => {
  const errors = collectErrors(page);
  for (const level of ['vivid', 'immersive']) {
    await show(page, { artTint: level });
    await expect(page.locator('#lgGl')).toHaveCount(1);

    await page.evaluate(async () => {
      const c = document.createElement('canvas');
      c.width = c.height = 48;
      const g = c.getContext('2d');
      g.fillStyle = '#ff4fa3'; g.fillRect(0, 0, 24, 48);
      g.fillStyle = '#ffd60a'; g.fillRect(24, 0, 24, 48);
      const img = new Image();
      img.src = c.toDataURL();
      await img.decode();
      const { setArtColor, averageColor } = await import('/panel/main.js');
      setArtColor(averageColor(img), img);
    });

    await expect(page.locator('body')).toHaveClass(/album-tint-on/);
    await expect(page.locator('#lgScene')).toHaveCount(0);
    await expect(page.locator('#lgGl')).toHaveCount(1);
    await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.backdropKind)).toBe('album-tint');
    expect(await page.evaluate(() => window.__pbLiquidGlass.mode), level).toBe('webgl');

    const ratios = await cardContrast(page, page.locator('.w-weather').first());
    expect(ratios['--text'], `${level} --text`).toBeGreaterThanOrEqual(4.5);
    expect(ratios['--muted'], `${level} --muted`).toBeGreaterThanOrEqual(4.5);
    expect(ratios['--dim'], `${level} --dim`).toBeGreaterThanOrEqual(4.5);
  }
  expect(errors).toEqual([]);
});

test('unified Liquid Glass covers AI Quotas (.q-card), Shortcuts (.key), Processes (.proc), and glass surface while preserving flat/borderless', async ({ page }) => {
  const errors = collectErrors(page);
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      shortcuts: [
        { id: 'lamp', label: 'Lamp', icon: '💡', color: '#e11d48' },
        { id: 'build', label: 'Build', icon: '🔨', color: '#3898ff' },
      ],
      display: { idleReturnSec: 0, theme: 'liquid-glass', artTint: false },
      pages: [{
        id: 'unified',
        title: 'Unified',
        widgets: [
          { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' }, appearance: { style: 'glass' } },
          { id: 'flat', type: 'stat', x: 4, y: 0, w: 4, h: 3, options: { metric: 'ram' }, appearance: { style: 'flat' } },
          { id: 'keys', type: 'shortcuts', x: 8, y: 0, w: 4, h: 3 },
          { id: 'quotas', type: 'quotas', x: 0, y: 3, w: 5, h: 3 },
          { id: 'procs', type: 'processes', x: 5, y: 3, w: 5, h: 3 },
          { id: 'sticky', type: 'note', x: 10, y: 3, w: 2, h: 3, options: { text: 'Hi', color: '#fbbf24' } },
        ],
      }],
    }));
  });
  await page.goto('/panel/');
  await expect(page.locator('#pager > #lgGl')).toHaveCount(1);
  await expect(page.locator('.q-grid > .q-card').first()).toBeVisible();
  await expect(page.locator('.w-shortcuts .key').first()).toBeVisible();
  await expect(page.locator('.w-processes .proc').first()).toBeVisible();
  await expect(page.locator('.w.w-note.bare').first()).toBeVisible();

  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.cardCount)).toBeGreaterThanOrEqual(6);

  const styles = await page.evaluate(() => {
    const q = document.querySelector('.q-grid > .q-card');
    const p = document.querySelector('.w-processes .proc');
    const n = document.querySelector('.w.w-note.bare');
    const g = document.querySelector('[data-widget-surface="glass"]');
    const f = document.querySelector('[data-widget-surface="flat"]');
    return {
      qBg: getComputedStyle(q).backgroundColor,
      qShadow: getComputedStyle(q).boxShadow,
      pBg: getComputedStyle(p).backgroundColor,
      pShadow: getComputedStyle(p).boxShadow,
      nShadow: getComputedStyle(n).boxShadow,
      gBg: getComputedStyle(g).backgroundColor,
      gBeforeDisplay: getComputedStyle(g, '::before').display,
      fBg: getComputedStyle(f).backgroundColor,
    };
  });
  expect(styles.qBg).toBe('rgba(0, 0, 0, 0)');
  expect(styles.qShadow).toContain('inset');
  expect(styles.pBg).toBe('rgba(0, 0, 0, 0)');
  expect(styles.pShadow).toContain('inset');
  expect(styles.nShadow).toContain('inset');
  expect(styles.gBg).toBe('rgba(0, 0, 0, 0)');
  expect(styles.gBeforeDisplay).toBe('none');
  expect(styles.fBg).not.toBe('rgba(0, 0, 0, 0)');
  expect(errors).toEqual([]);
});

test('multi-page jump (0 -> 4 -> 0) rebuilds cache for visible page immediately and hidden startup recovers on visibilitychange', async ({ page }) => {
  const errors = collectErrors(page);
  const sixPages = Array.from({ length: 6 }, (_, i) => ({
    id: `p${i}`,
    title: `Page ${i + 1}`,
    widgets: i === 4 ? [
      { id: 'cpu4', type: 'stat', x: 0, y: 0, w: 6, h: 3, options: { metric: 'cpu' } },
      { id: 'ram4', type: 'stat', x: 6, y: 0, w: 6, h: 3, options: { metric: 'ram' } },
      { id: 'gpu4', type: 'stat', x: 0, y: 3, w: 6, h: 3, options: { metric: 'gpu' } },
      { id: 'wx4', type: 'weather', x: 6, y: 3, w: 6, h: 3 },
    ] : [
      { id: `cpu${i}`, type: 'stat', x: 0, y: 0, w: 6, h: 3, options: { metric: 'cpu' } },
      { id: `ram${i}`, type: 'stat', x: 6, y: 0, w: 6, h: 3, options: { metric: 'ram' } },
    ],
  }));
  await page.addInitScript(() => {
    const orig = WebGLRenderingContext.prototype.bufferData;
    window.__lgQuadUploads = 0;
    window.__lgLastQuads = [];
    WebGLRenderingContext.prototype.bufferData = function (target, data, usage) {
      if (usage === this.DYNAMIC_DRAW && data instanceof Float32Array && data.length >= 60 && data.length % 60 === 0) {
        window.__lgQuadUploads++;
        const quads = [];
        for (let o = 0; o < data.length; o += 60) {
          quads.push({
            cx: data[o] - data[o + 2],
            cy: data[o + 1] - data[o + 3],
            hx: data[o + 4],
            hy: data[o + 5],
          });
        }
        window.__lgLastQuads = quads;
      }
      return orig.call(this, target, data, usage);
    };
  });
  await page.goto('/panel/style.css');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      display: { idleReturnSec: 0, theme: 'liquid-glass', artTint: false },
      pages,
    }));
  }, sixPages);
  const pageAligned = (pageIdx, expectedCards) => page.evaluate(({ pageIdx, expectedCards }) => {
    const canvas = document.getElementById('lgGl');
    const cr = canvas.getBoundingClientRect();
    const pg = document.querySelectorAll('#pager > .page')[pageIdx];
    const quads = window.__lgLastQuads || [];
    const cards = [...pg.querySelectorAll('.w.card')].map((el) => {
      const r = el.getBoundingClientRect();
      return { cx: r.left - cr.left + r.width * 0.5, cy: r.top - cr.top + r.height * 0.5 };
    });
    const maxErr = cards.reduce((worst, card) => {
      const best = quads.reduce((d, q) => Math.min(d, Math.hypot(q.cx - card.cx, q.cy - card.cy)), Infinity);
      return Math.max(worst, best);
    }, 0);
    return pg.classList.contains('lg-lens-on') && cards.length === expectedCards && maxErr < 2;
  }, { pageIdx, expectedCards });

  await page.goto('/panel/');
  await expect(page.locator('#pager > #lgGl')).toHaveCount(1);
  await expect.poll(() => pageAligned(0, 2)).toBe(true);

  // Jump 0 -> 4, wait for cache to settle near page 4 (p4 has 4 cards incl. unique bottom row y=3), then jump back to 0
  await page.evaluate(() => {
    const p = document.getElementById('pager');
    p.scrollLeft = 4 * p.clientWidth;
  });
  await expect.poll(() => pageAligned(4, 4)).toBe(true);
  await page.waitForTimeout(240);
  await page.evaluate(() => {
    const p = document.getElementById('pager');
    p.scrollLeft = 0;
  });
  // Before the 170ms scroll-settle timer fires, renderFrame must rebuild so page 0's quads are aligned immediately
  await page.waitForTimeout(60);
  expect(await page.evaluate(() => window.__pbLiquidGlass.mode)).toBe('webgl');
  expect(await pageAligned(0, 2)).toBe(true);

  // Verify .page.later removal triggers pageWatch replan & ring style.order re-centering uploads fresh aligned quads
  await page.evaluate(() => {
    const first = document.querySelector('#pager > .page');
    first.classList.add('later');
  });
  await expect(page.locator('#pager > .page').first()).not.toHaveClass(/lg-lens-on/);
  await page.evaluate(() => {
    const first = document.querySelector('#pager > .page');
    first.classList.remove('later');
  });
  await expect(page.locator('#pager > .page').first()).toHaveClass(/lg-lens-on/);
  await expect.poll(() => pageAligned(0, 2)).toBe(true);

  await page.evaluate(() => {
    const pager = document.getElementById('pager');
    pager.style.scrollSnapType = 'none';
    pager.style.overflowAnchor = 'none';
    pager.querySelectorAll(':scope > .page.later').forEach((p) => p.classList.remove('later'));
  });
  await page.waitForTimeout(240);
  const uploadsBeforeRing = await page.evaluate(() => window.__lgQuadUploads);
  await page.evaluate(() => {
    const pages = [...document.querySelectorAll('#pager > .page')];
    pages.forEach((p, idx) => { p.style.order = String((idx + 2) % pages.length); });
  });
  // Reordering with scrollSnapType/overflowAnchor off and no pending .later mutations keeps scrollLeft === 0 ->
  // pageWatch style observation + offset-drift detection trigger a fresh VBO upload aligned to p4's 4 cards (incl. y=3)
  await expect.poll(() => page.evaluate(() => window.__lgQuadUploads)).toBeGreaterThan(uploadsBeforeRing);
  await expect.poll(() => pageAligned(4, 4)).toBe(true);
  expect(await page.evaluate(() => document.getElementById('pager').scrollLeft)).toBe(0);

  await page.evaluate(() => {
    const pager = document.getElementById('pager');
    pager.querySelectorAll(':scope > .page').forEach((p) => { p.style.order = ''; });
    pager.scrollLeft = 0;
    pager.style.overflowAnchor = '';
    pager.style.scrollSnapType = '';
  });
  await expect.poll(() => pageAligned(0, 2)).toBe(true);

  // Verify hidden startup -> visibility restoration calls sync() and renders cleanly
  await page.addInitScript(() => {
    let hidden = true;
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
    window.__setHidden = (v) => {
      hidden = v;
      document.dispatchEvent(new Event('visibilitychange'));
    };
  });
  await page.goto('/panel/');
  await page.waitForTimeout(200);
  const whileHidden = await page.evaluate(() => window.__pbLiquidGlass);
  expect(whileHidden.mode).toBe('webgl');
  expect(whileHidden.rafActive).toBe(false);

  await page.evaluate(() => window.__setHidden(false));
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.cardCount)).toBeGreaterThanOrEqual(2);
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass.activeFrames)).toBeGreaterThan(0);
  expect(errors).toEqual([]);
});

test('WebGL cards preserve WCAG >= 4.5:1 text contrast over aurora and over a pure white wallpaper', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await page.waitForTimeout(200);

  const auroraRatios = await cardContrast(page, page.locator('.w-weather').first());
  expect(auroraRatios['--text']).toBeGreaterThanOrEqual(4.5);
  expect(auroraRatios['--muted']).toBeGreaterThanOrEqual(4.5);
  expect(auroraRatios['--dim']).toBeGreaterThanOrEqual(4.5);

  // Pure white wallpaper with dim=0 -> adaptive tint + shader luminance ceiling keeps --dim >= 4.5:1
  await page.goto('/panel/style.css');
  const whitePng = Buffer.from(await page.evaluate(() => {
    const c = document.createElement('canvas');
    c.width = 64;
    c.height = 64;
    const g = c.getContext('2d');
    g.fillStyle = '#ffffff';
    g.fillRect(0, 0, 64, 64);
    return c.toDataURL('image/png').split(',')[1];
  }), 'base64');
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: whitePng, contentType: 'image/png' }));
  await show(page, { wallpaper: { dim: 0, blur: 0 } }, CARDS, 'white1');
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await page.waitForTimeout(200);

  const whiteRatios = await cardContrast(page, page.locator('.w-weather').first());
  expect(whiteRatios['--text']).toBeGreaterThanOrEqual(4.5);
  expect(whiteRatios['--muted']).toBeGreaterThanOrEqual(4.5);
  expect(whiteRatios['--dim']).toBeGreaterThanOrEqual(4.5);

  // Default note at 0%, 60%, and 100% fill over undimmed white wallpaper retains >= 4.5:1 contrast for actual .note-t text
  const noteCards = [
    { id: 'sticky0', type: 'note', x: 0, y: 3, w: 4, h: 3, options: { text: 'Zero fill note', color: '#fbbf24' }, appearance: { useGlobalFill: false, widgetFill: 0 } },
    { id: 'sticky60', type: 'note', x: 4, y: 3, w: 4, h: 3, options: { text: 'Mid fill note', color: '#fbbf24' }, appearance: { useGlobalFill: false, widgetFill: 60 } },
    { id: 'sticky100', type: 'note', x: 8, y: 3, w: 4, h: 3, options: { text: 'Full fill note', color: '#fbbf24' }, appearance: { useGlobalFill: false, widgetFill: 100 } },
  ];
  await show(page, { wallpaper: { dim: 0, blur: 0 } }, noteCards, 'whiteNote');
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await page.waitForTimeout(200);
  const noteSpecs = await page.evaluate(() => {
    const firstPage = document.querySelector('#pager > .page');
    return Array.from(firstPage.querySelectorAll('.w.w-note.bare')).map((el) => {
      const s = getComputedStyle(el);
      const txt = el.querySelector('.note-t');
      const rgba = (s.backgroundColor.match(/[\d.]+/g) || []).map(Number);
      return {
        tileFill: s.getPropertyValue('--tile-fill').trim(),
        rgb: rgba.slice(0, 3),
        alpha: rgba.length >= 4 ? rgba[3] : 1,
        fg: getComputedStyle(txt).color,
      };
    });
  });
  expect(noteSpecs).toHaveLength(3);
  expect(noteSpecs[0].tileFill).toBe('0');
  expect(noteSpecs[0].rgb).toEqual([11, 16, 30]);
  expect(noteSpecs[0].alpha).toBeGreaterThanOrEqual(0.8);
  expect(noteSpecs[1].tileFill).toBe('0.6');
  expect(noteSpecs[1].rgb).toEqual([11, 16, 30]);
  expect(noteSpecs[1].alpha).toBeGreaterThanOrEqual(0.6);
  expect(noteSpecs[2].tileFill).toBe('1');
  expect(noteSpecs[2].alpha).toBe(0);

  const noteEls = page.locator('#pager > .page').first().locator('.w.w-note.bare');
  await page.addStyleTag({ content: '.w * { visibility: hidden !important; } *, *::before, *::after { transition: none !important; }' });
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  for (let i = 0; i < 3; i++) {
    const fg = noteSpecs[i].fg;
    const box = await noteEls.nth(i).boundingBox();
    const shot = await page.screenshot({
      clip: { x: Math.round(box.x + 8), y: Math.round(box.y + 8), width: Math.max(8, Math.round(box.width - 16)), height: Math.max(8, Math.round(box.height - 16)) },
    });
    const ratio = await page.evaluate(async ({ b64, fgColor }) => {
      const img = new Image();
      img.src = 'data:image/png;base64,' + b64;
      await img.decode();
      const c = document.createElement('canvas');
      c.width = img.width;
      c.height = img.height;
      const g = c.getContext('2d');
      g.drawImage(img, 0, 0);
      const d = g.getImageData(0, 0, c.width, c.height).data;
      const lin = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
      const lum = (r, g2, b) => 0.2126 * lin(r) + 0.7152 * lin(g2) + 0.0722 * lin(b);
      let bright = 0;
      for (let p = 0; p < d.length; p += 4) bright = Math.max(bright, lum(d[p], d[p + 1], d[p + 2]));
      const fc = document.createElement('canvas');
      fc.width = 1;
      fc.height = 1;
      const fgCtx = fc.getContext('2d');
      fgCtx.fillStyle = fgColor;
      fgCtx.fillRect(0, 0, 1, 1);
      const [fr, fg2, fb] = fgCtx.getImageData(0, 0, 1, 1).data;
      const textLum = lum(fr, fg2, fb);
      return (Math.max(textLum, bright) + 0.05) / (Math.min(textLum, bright) + 0.05);
    }, { b64: shot.toString('base64'), fgColor: fg });
    expect(ratio, `note[${i}] fill=${noteSpecs[i].tileFill}`).toBeGreaterThanOrEqual(4.5);
  }
  expect(errors).toEqual([]);
});

test('Slow-FPS watchdog keeps 30 FPS (33ms) on WebGL and steps down ~15 FPS (67ms) to Tier 2 Canvas', async ({ page }) => {
  const errors = collectErrors(page);
  await show(page);
  await expect(page.locator('#lgGl')).toHaveCount(1);
  await expect.poll(() => page.evaluate(() => window.__pbLiquidGlass && window.__pbLiquidGlass.rafActive)).toBe(false);

  const result = await page.evaluate(() => {
    const g = window.__pbLiquidGlass;
    const pager = document.getElementById('pager');
    const origRaf = window.requestAnimationFrame.bind(window);
    const origCaf = window.cancelAnimationFrame.bind(window);
    const queue = new Map();
    let nextId = 1;
    let now = performance.now() + 1000;

    window.requestAnimationFrame = (cb) => {
      const id = nextId++;
      queue.set(id, cb);
      return id;
    };
    window.cancelAnimationFrame = (id) => {
      queue.delete(id);
    };

    const step = (count, dtMs) => {
      for (let i = 0; i < count; i++) {
        now += dtMs;
        const batch = [...queue.values()];
        queue.clear();
        for (const cb of batch) cb(now);
      }
    };

    try {
      pager.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, clientX: 200, clientY: 200 }));
      step(35, 33);
      const at30fps = { mode: g.mode, fallbackReason: g.fallbackReason, rafActive: g.rafActive };

      step(25, 67);
      const at15fps = { mode: g.mode, fallbackReason: g.fallbackReason, rafActive: g.rafActive };

      return { at30fps, at15fps };
    } finally {
      window.requestAnimationFrame = origRaf;
      window.cancelAnimationFrame = origCaf;
      for (const cb of queue.values()) origRaf(cb);
      queue.clear();
      window.dispatchEvent(new PointerEvent('pointerup', { bubbles: true }));
    }
  });

  expect(result.at30fps).toEqual({ mode: 'webgl', fallbackReason: null, rafActive: true });
  expect(result.at15fps).toEqual({ mode: 'canvas', fallbackReason: 'slow-fps', rafActive: false });
  await expect(page.locator('#lgGl')).toHaveCount(0);
  await expect(page.locator('.page > .lg-lens').first()).toBeVisible();
  expect(errors).toEqual([]);
});
