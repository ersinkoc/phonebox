// Liquid Glass theme (Settings › Display › Theme): GPU-free layered specular glass floating over a static luminous
// ambient mesh canvas, with zero-jank tap feedback, performance regression guards, strict WCAG >= 4.5:1 legibility,
// Appearance precedence, degraded-mode resilience (no-shadows, e-ink, safe-gfx, reduced-motion), clean rollback, and
// Settings integration.
const { test, expect } = require('@playwright/test');
const { fakeWeather } = require('./weather');

test.beforeEach(({ page }) => fakeWeather(page));

const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');

const defaultPages = (cpuAppearance) => {
  const cpu = { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } };
  if (cpuAppearance) cpu.appearance = cpuAppearance;
  return [
    { id: 'one', title: 'One', widgets: [
      cpu,
      { id: 'gauge', type: 'gauge', x: 4, y: 0, w: 4, h: 3, options: { metric: 'gpu' } },
      { id: 'media', type: 'media', x: 8, y: 0, w: 4, h: 6 },
    ] },
    { id: 'two', title: 'Two', widgets: [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 3 }] },
    { id: 'three', title: 'Three', widgets: [{ id: 'ram', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'ram' } }] },
  ];
};

function attachErrorCollector(page) {
  const errors = [];
  page.on('pageerror', (err) => errors.push(`pageerror: ${err.message}`));
  page.on('console', (msg) => {
    if (msg.type() === 'error') errors.push(`console.error: ${msg.text()}`);
  });
  return errors;
}

async function show(page, display = {}, cpuAppearance, { pages, shortcuts = [], wallpaperRev } = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ display, pages, shortcuts, wallpaperRev }) => {
    localStorage.clear();
    const cfg = {
      night: { enabled: false },
      shortcuts,
      display: { idleReturnSec: 0, theme: 'liquid-glass', ...display },
      pages,
    };
    if (wallpaperRev) cfg.wallpaperRev = wallpaperRev;
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
  }, { display, pages: pages || defaultPages(cpuAppearance), shortcuts, wallpaperRev });
  await page.goto('/panel/');
  await expect(page.locator('.w').first()).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/(^|\s)night(\s|$)/);
}

const style = (locator, prop) => locator.evaluate((n, p) => getComputedStyle(n)[p], prop);
const backdropOf = (locator) => locator.evaluate((n) => {
  const s = getComputedStyle(n);
  return s.backdropFilter || s.webkitBackdropFilter || '';
});
const parseRgba = (str) => {
  const m = str && str.match(/rgba?\(\s*([\d.]+),\s*([\d.]+),\s*([\d.]+)(?:,\s*([\d.]+))?\s*\)/);
  if (!m) return null;
  return { r: Number(m[1]), g: Number(m[2]), b: Number(m[3]), a: m[4] === undefined ? 1 : Number(m[4]) };
};

/** Pixel-sampled WCAG contrast of a CSS colour variable over the brightest rendered pixel of a card (content hidden). */
async function contrastOnCard(page, card, vars = ['--text', '--muted', '--dim']) {
  await page.addStyleTag({ content: '.w * { visibility: hidden !important; } *, *::before, *::after { transition: none !important; }' });
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const box = await card.boundingBox();
  const r = Math.min(Math.max(parseFloat(await style(card, 'borderTopLeftRadius')) || 12, 8), box.width / 4);
  const clip = {
    x: Math.round(box.x + r),
    y: Math.round(box.y + 4),
    width: Math.max(8, Math.round(box.width - 2 * r)),
    height: Math.max(8, Math.round(box.height - 8)),
  };
  const shot = await page.screenshot({ clip });
  return page.evaluate(async ({ b64, vars }) => {
    const img = new Image();
    img.src = 'data:image/png;base64,' + b64;
    await img.decode();
    const c = document.createElement('canvas');
    c.width = img.width; c.height = img.height;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0);
    const d = g.getImageData(0, 0, c.width, c.height).data;
    const lin = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
    const lum = (r, g, b) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
    let bright = 0;
    for (let i = 0; i < d.length; i += 4) bright = Math.max(bright, lum(d[i], d[i + 1], d[i + 2]));
    const out = {};
    for (const v of vars) {
      const probe = document.createElement('span');
      probe.style.color = `var(${v})`;
      document.body.appendChild(probe);
      const col = getComputedStyle(probe).color;
      probe.remove();
      const [cr, cg, cb] = col.match(/[\d.]+/g).map(Number);
      const text = lum(cr, cg, cb);
      out[v] = (Math.max(text, bright) + 0.05) / (Math.min(text, bright) + 0.05);
    }
    return out;
  }, { b64: shot.toString('base64'), vars });
}

test('activates liquid-glass on html and body with signature accent and zero errors', async ({ page }) => {
  const errors = attachErrorCollector(page);
  await show(page);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'liquid-glass');
  await expect(page.locator('body')).toHaveAttribute('data-theme', 'liquid-glass');
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent').trim()))
    .toBe('rgb(56, 152, 255)');
  expect(errors).toEqual([]);

  // custom accent chosen by user is still honored
  await show(page, { accent: '#ff8800' });
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent').trim()))
    .toBe('rgb(255, 136, 0)');
  expect(errors).toEqual([]);
});

test('renders GPU-free layered translucent specular glass surfaces and static luminous ambient mesh', async ({ page }) => {
  const errors = attachErrorCollector(page);
  await show(page, { artTint: false });
  const card = page.locator('.w-stat').first();
  const media = page.locator('.w-media').first();

  // the cards' own look, for where the lens (liquid-glass-lens.js) isn't drawn
  await expect(page.locator('.page').first()).toHaveClass(/lg-lens-on/);
  await page.evaluate(() => document.querySelectorAll('.page').forEach((p) => p.classList.remove('lg-lens-on')));

  // translucent glass surface + diagonal caustic sheen + 1px optical border + top specular catchlight (no GPU blur)
  const bg = parseRgba(await style(card, 'backgroundColor'));
  expect(bg).not.toBeNull();
  expect(bg.a).toBeGreaterThan(0.03);
  expect(bg.a).toBeLessThan(0.35);
  expect(await style(card, 'backgroundImage')).toContain('gradient');
  expect(await style(card, 'borderTopWidth')).toBe('1px');
  const cardShadow = await style(card, 'boxShadow');
  expect(cardShadow).toContain('inset');
  // zero outer blurred drop-shadows on scrolling grid cards (eliminates Skia RRect blur tile checkerboarding)
  expect(cardShadow.split(/,(?![^(]*\))/).every((part) => part.includes('inset'))).toBe(true);
  expect(['none', '']).toContain(await backdropOf(card));
  expect(['none', '']).toContain(await backdropOf(media));
  expect(await style(media, 'backgroundImage')).toContain('gradient');
  expect(await style(media, 'boxShadow')).toContain('inset');

  // floating capsule dots/nav pill gets layered glass treatment without GPU backdrop-filter
  const dots = page.locator('#dots');
  await expect(dots).toBeVisible();
  expect(await style(dots, 'backgroundImage')).toContain('gradient');
  expect(await style(dots, 'boxShadow')).toContain('inset');
  expect(['none', '']).toContain(await backdropOf(dots));

  // static Tier 0 ambient mesh on body::before where the drawn backdrop isn't (no scroll transform or will-change churn)
  await page.evaluate(() => document.documentElement.classList.add('safe-gfx'));
  await expect(page.locator('#lgScene')).toHaveCount(0);
  const mesh = await page.evaluate(() => {
    const s = getComputedStyle(document.body, '::before');
    return {
      display: s.display,
      opacity: parseFloat(s.opacity),
      bgImage: s.backgroundImage,
      transform: s.transform,
      willChange: s.willChange,
    };
  });
  expect(mesh.display).not.toBe('none');
  expect(mesh.opacity).toBeGreaterThan(0.5);
  expect(mesh.bgImage).toContain('radial-gradient');
  expect(mesh.transform).toBe('none');
  expect(mesh.willChange).toBe('auto');
  await page.evaluate(() => document.documentElement.classList.remove('safe-gfx'));

  // modal overlay (.ap-card) gets Tier 3 frosted glass sheen + specular rim (+ desktop-only modest blur)
  await page.evaluate(() => window.PhoneBoxDemo.ask({
    tool: 'Run command', description: 'Preview liquid glass sheet', project: 'phonebox', cwd: '/work',
    detail: 'git status --short',
  }));
  const apCard = page.locator('#approval .ap-card');
  await expect(apCard).toBeVisible();
  expect(await style(apCard, 'backgroundImage')).toContain('gradient');
  expect(await style(apCard, 'boxShadow')).toContain('inset');
  const finePointer = await page.evaluate(() => window.matchMedia('(hover: hover) and (pointer: fine)').matches);
  if (finePointer) {
    expect(await backdropOf(apCard)).toContain('blur(');
  }
  expect(errors).toEqual([]);
});

test('performance regression guard: no backdrop-filter on scrolling cards/keys/rows/quotas/dots and no swipe/pointermove thrash', async ({ page }) => {
  const errors = attachErrorCollector(page);
  const pages = [
    {
      id: 'perf-1',
      title: 'Perf 1',
      widgets: [
        { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'media', type: 'media', x: 4, y: 0, w: 4, h: 3 },
        { id: 'keys', type: 'shortcuts', x: 8, y: 0, w: 4, h: 3 },
        { id: 'procs', type: 'processes', x: 0, y: 3, w: 6, h: 3 },
        { id: 'quotas', type: 'quotas', x: 6, y: 3, w: 6, h: 3 },
      ],
    },
    {
      id: 'perf-2',
      title: 'Perf 2',
      widgets: [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 3 }],
    },
  ];
  const shortcuts = [
    { id: 'lamp', label: 'Lamp', icon: '💡', color: '#e11d48' },
    { id: 'build', label: 'Build', icon: '🔨', color: '#3898ff' },
  ];
  await show(page, { artTint: false }, null, { pages, shortcuts });

  await expect(page.locator('.w.card').first()).toBeVisible();
  await expect(page.locator('.key').first()).toBeVisible();
  await expect(page.locator('.proc').first()).toBeVisible();
  await expect(page.locator('.q-card').first()).toBeVisible();
  await expect(page.locator('#dots')).toBeVisible();

  // Assert zero GPU backdrop-filter readbacks and zero isolation stacking bottlenecks on all scrolling surfaces
  const audit = await page.evaluate(() => {
    const selectors = ['.w.card', '.key', '.proc', '.q-card', '#dots'];
    const violations = [];
    const counts = {};
    for (const sel of selectors) {
      const nodes = [...document.querySelectorAll(sel)];
      counts[sel] = nodes.length;
      for (const el of nodes) {
        const cs = getComputedStyle(el);
        const bf = cs.backdropFilter || cs.webkitBackdropFilter || 'none';
        if (bf !== 'none' && bf !== '') {
          violations.push(`${sel} backdrop-filter=${bf}`);
        }
        if (cs.isolation === 'isolate') {
          violations.push(`${sel} isolation=isolate`);
        }
      }
    }
    return { counts, violations };
  });
  expect(audit.counts['.w.card']).toBeGreaterThan(0);
  expect(audit.counts['.key']).toBeGreaterThan(0);
  expect(audit.counts['.proc']).toBeGreaterThan(0);
  expect(audit.counts['.q-card']).toBeGreaterThan(0);
  expect(audit.counts['#dots']).toBe(1);
  expect(audit.violations).toEqual([]);

  // Assert NO pointermove CSS custom property thrashing (--lg-px/--lg-py) on cards
  const card = page.locator('.w-stat').first();
  const box = await card.boundingBox();
  await page.mouse.move(box.x + box.width * 0.2, box.y + box.height * 0.2);
  await page.mouse.move(box.x + box.width * 0.5, box.y + box.height * 0.5);
  await page.mouse.move(box.x + box.width * 0.8, box.y + box.height * 0.8);
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));

  // Assert NO scroll CSS custom property thrashing (--lg-ax), lg-swiping class, or grid transform churn during swipe
  const swipeCheck = await page.evaluate(async () => {
    const pager = document.getElementById('pager');
    const samples = [];
    for (const x of [60, 180, 320, 460, 0]) {
      pager.scrollLeft = x;
      pager.dispatchEvent(new Event('scroll'));
      await new Promise((r) => requestAnimationFrame(r));
      samples.push({
        lgSwiping: document.body.classList.contains('lg-swiping'),
        rootLgVars: [...document.documentElement.style].filter((p) => p.startsWith('--lg-')),
        bodyTransform: getComputedStyle(document.body, '::before').transform,
        gridTransforms: [...document.querySelectorAll('#pager > .page > .grid')].map((g) => g.style.transform).filter(Boolean),
      });
    }
    const anyCardLgVars = [...document.querySelectorAll('.w, .key, .proc, .q-card, #dots')]
      .filter((el) => [...el.style].some((p) => p.startsWith('--lg-'))).length;
    return { samples, anyCardLgVars };
  });
  expect(swipeCheck.anyCardLgVars).toBe(0);
  for (const s of swipeCheck.samples) {
    expect(s.lgSwiping).toBe(false);
    expect(s.rootLgVars).toEqual([]);
    expect(s.bodyTransform).toBe('none');
    expect(s.gridTransforms).toEqual([]);
  }
  expect(errors).toEqual([]);
});

test('ambient mesh hides cleanly under wallpaper and album-art tint', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaper: { dim: 40, blur: 0 } }, null, { wallpaperRev: '1' });
  await expect(page.locator('body')).toHaveClass(/has-wallpaper/);
  const underWp = await page.evaluate(() => {
    const s = getComputedStyle(document.body, '::before');
    return { display: s.display, opacity: parseFloat(s.opacity) };
  });
  expect(underWp.display === 'none' || underWp.opacity === 0).toBe(true);

  await show(page, { artTint: 'immersive' });
  await page.evaluate(async () => {
    const c = document.createElement('canvas'); c.width = c.height = 40;
    const g = c.getContext('2d');
    g.fillStyle = '#ff4fa3'; g.fillRect(0, 0, 20, 40);
    g.fillStyle = '#ffd60a'; g.fillRect(20, 0, 20, 40);
    const img = new Image(); img.src = c.toDataURL(); await img.decode();
    const { setArtColor, averageColor } = await import('/panel/main.js');
    setArtColor(averageColor(img), img);
  });
  await expect(page.locator('body')).toHaveClass(/album-tint-on/);
  await expect.poll(() => page.evaluate(() => {
    const s = getComputedStyle(document.body, '::before');
    return s.display === 'none' || parseFloat(s.opacity) === 0;
  })).toBe(true);
});

test('pixel-sampled WCAG >= 4.5:1 contrast holds under default blue and white accents', async ({ page }) => {
  for (const [label, display] of [
    ['default #3898ff accent', { artTint: false }],
    ['worst-case #ffffff accent', { accent: '#ffffff', artTint: false }],
  ]) {
    const widgets = [
      { id: 'tl', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
      { id: 'tr', type: 'media', x: 6, y: 0, w: 6, h: 3 },
      { id: 'br', type: 'stat', x: 6, y: 3, w: 6, h: 3, options: { metric: 'ram' } },
    ];
    await show(page, display, null, { pages: [{ id: 'lit', title: 'Lit', widgets }] });
    for (let i = 0; i < widgets.length; i++) {
      const ratios = await contrastOnCard(page, page.locator('.w').nth(i));
      expect(ratios['--text'], `--text on ${widgets[i].id} (${label})`).toBeGreaterThanOrEqual(4.5);
      expect(ratios['--muted'], `--muted on ${widgets[i].id} (${label})`).toBeGreaterThanOrEqual(4.5);
      expect(ratios['--dim'], `--dim on ${widgets[i].id} (${label})`).toBeGreaterThanOrEqual(4.5);
    }
  }
});

test('Appearance surface overrides, radius, border, gap, and shadow off still win', async ({ page }) => {
  // custom radius, border, gap, and shadow: false on a normal card
  await show(page, { appearance: { gap: 6 } }, { shadow: false, radius: 4, border: true });
  const card = page.locator('.w-stat').first();
  expect(await style(card, 'borderTopLeftRadius')).toBe('4px');
  expect(await style(card, 'borderTopWidth')).toBe('1px');
  expect(await page.locator('.grid').first().evaluate((n) => getComputedStyle(n).rowGap)).toBe('6px');
  // shadow: false drops outer elevation shadow (either none or inset rim only)
  const sh = await style(card, 'boxShadow');
  if (sh !== 'none') {
    expect(sh.split(/,(?![^(]*\))/).every((part) => part.includes('inset'))).toBe(true);
  }

  // flat surface removes glass gradient & backdrop blur
  await show(page, {}, { style: 'flat' });
  const flat = page.locator('.w-stat').first();
  expect(await style(flat, 'backgroundImage')).toBe('none');
  expect(['none', '']).toContain(await backdropOf(flat));

  // borderless surface is transparent with no background image
  await show(page, {}, { style: 'borderless' });
  const borderless = page.locator('.w-stat').first();
  expect(await style(borderless, 'backgroundColor')).toBe('rgba(0, 0, 0, 0)');
  expect(await style(borderless, 'backgroundImage')).toBe('none');

  // glass surface with shadow: false on a shortcut key clears its shadow cleanly
  const plain = { id: 'plain', type: 'button', x: 0, y: 0, w: 4, h: 3, options: { id: 'lamp' }, appearance: { shadow: false } };
  const glass = { id: 'glass', type: 'button', x: 4, y: 0, w: 4, h: 3, options: { id: 'lamp' }, appearance: { style: 'glass', shadow: false } };
  await show(page, {}, null, {
    pages: [{ id: 'keys', title: 'Keys', widgets: [plain, glass] }],
    shortcuts: [{ id: 'lamp', label: 'Lamp', icon: '💡', color: '#e11d48' }],
  });
  const keys = page.locator('.w-button .key');
  await expect(keys).toHaveCount(2);
  expect(await style(keys.nth(1), 'boxShadow')).toBe('none');
});

test('resilience modes: no-shadows, e-ink, safe-gfx, and prefers-reduced-motion', async ({ page }) => {
  // no-shadows: no box-shadow (once 180ms transition settles), visible 1px hairline border
  await show(page, { noShadows: true });
  const noShCard = page.locator('.w-stat').first();
  await expect.poll(() => style(noShCard, 'boxShadow')).toBe('none');
  expect(await style(noShCard, 'borderTopWidth')).toBe('1px');
  expect(await style(noShCard, 'borderTopColor')).not.toBe('rgba(0, 0, 0, 0)');

  // e-ink: opaque solid background, no shadows, no backdrop-filter, no gradient sheen
  await show(page, { eInk: true });
  const einkCard = page.locator('.w-stat').first();
  expect(await style(einkCard, 'boxShadow')).toBe('none');
  expect(await style(einkCard, 'backgroundImage')).toBe('none');
  expect(['none', '']).toContain(await backdropOf(einkCard));
  expect(parseRgba(await style(einkCard, 'backgroundColor')).a).toBe(1);
  expect(await style(einkCard, 'borderTopWidth')).toBe('1px');

  // safe-gfx: backdrop-filter stripped, card stays legible with >= 4.5:1 contrast
  await show(page, { artTint: false });
  await page.evaluate(() => document.documentElement.classList.add('safe-gfx'));
  const safeCard = page.locator('.w-stat').first();
  expect(['none', '']).toContain(await backdropOf(safeCard));
  const safeBg = parseRgba(await style(safeCard, 'backgroundColor'));
  expect(safeBg.a).toBeGreaterThanOrEqual(0.35);
  const safeContrast = await contrastOnCard(page, safeCard, ['--text', '--muted']);
  expect(safeContrast['--text']).toBeGreaterThanOrEqual(4.5);
  expect(safeContrast['--muted']).toBeGreaterThanOrEqual(4.5);

  // prefers-reduced-motion: disables transitions/animations and interactive tap highlight
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await show(page, {}, null, {
    pages: [{ id: 'rm', title: 'RM', widgets: [{ id: 'btn', type: 'button', x: 0, y: 0, w: 4, h: 3, options: { id: 'lamp' } }] }],
    shortcuts: [{ id: 'lamp', label: 'Lamp', icon: '💡', color: '#e11d48' }],
  });
  const rmKey = page.locator('.w-button .key').first();
  const box = await rmKey.boundingBox();
  await page.mouse.move(box.x + box.width * 0.4, box.y + box.height * 0.4);
  await page.mouse.down();
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const rmState = await rmKey.evaluate((el) => ({
    active: el.classList.contains('lg-active'),
    transition: getComputedStyle(el).transitionDuration,
  }));
  await page.mouse.up();
  expect(rmState.active).toBe(false);
  expect(rmState.transition).toBe('0s');
  await page.emulateMedia({ reducedMotion: 'no-preference' });
});

test('zero-jank tap highlight activates on interactive controls only and cleans up on theme switch', async ({ page }) => {
  const errors = attachErrorCollector(page);
  await show(page, {}, null, {
    pages: [{
      id: 'tap',
      title: 'Tap',
      widgets: [
        { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'btn', type: 'button', x: 4, y: 0, w: 4, h: 3, options: { id: 'lamp' } },
      ],
    }],
    shortcuts: [{ id: 'lamp', label: 'Lamp', icon: '💡', color: '#e11d48' }],
  });

  // Pressing a static card does NOT trigger .lg-active or inline --lg-* vars (zero swipe-start DOM churn)
  const card = page.locator('.w-stat').first();
  const cardBox = await card.boundingBox();
  await page.mouse.move(cardBox.x + cardBox.width * 0.5, cardBox.y + cardBox.height * 0.5);
  await page.mouse.down();
  expect(await card.evaluate((el) => el.classList.contains('lg-active'))).toBe(false);
  await page.mouse.up();

  // Pressing an interactive shortcut key toggles .lg-active and visibly brightens its border to --lg-edge-hi, then restores on release
  const key = page.locator('.w-button .key').first();
  const keyBox = await key.boundingBox();
  const expectedHi = await page.evaluate(() => {
    const probe = document.createElement('div');
    probe.style.borderColor = 'var(--lg-edge-hi)';
    document.body.appendChild(probe);
    const c = getComputedStyle(probe).borderTopColor;
    probe.remove();
    return c;
  });
  const borderBefore = await style(key, 'borderTopColor');
  expect(borderBefore).not.toBe(expectedHi);

  await page.mouse.move(keyBox.x + keyBox.width * 0.5, keyBox.y + keyBox.height * 0.5);
  await page.mouse.down();
  const pressed = await key.evaluate((el) => ({
    active: el.classList.contains('lg-active'),
    border: getComputedStyle(el).borderTopColor,
    lgInlineVars: [...el.style].filter((p) => p.startsWith('--lg-')),
  }));
  expect(pressed).toEqual({ active: true, border: expectedHi, lgInlineVars: [] });
  await page.mouse.up();
  const released = await key.evaluate((el) => ({
    active: el.classList.contains('lg-active'),
    border: getComputedStyle(el).borderTopColor,
  }));
  expect(released).toEqual({ active: false, border: borderBefore });

  // Switch away from liquid-glass -> tap feedback tears down completely
  await page.evaluate(async () => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config'));
    cfg.display.theme = 'default';
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
    localStorage.setItem('pb-demo-version', JSON.stringify(JSON.parse(localStorage.getItem('pb-demo-version') || '1') + 1));
    await (await import('/panel/main.js')).loadConfig();
  });
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'default');

  // Pressing interactive controls after leaving liquid-glass must NOT re-add .lg-active or any --lg-* vars
  await page.mouse.move(keyBox.x + keyBox.width * 0.5, keyBox.y + keyBox.height * 0.5);
  await page.mouse.down();
  const activeAfterSwitch = await key.evaluate((el) => el.classList.contains('lg-active'));
  await page.mouse.up();
  expect(activeAfterSwitch).toBe(false);

  const leaked = await page.evaluate(() => {
    const hasLgStyle = (el) => [...el.style].some((p) => p.startsWith('--lg-'));
    const els = [document.documentElement, document.body, ...document.querySelectorAll('.w, .key, #pager, #dots')];
    return {
      activeClasses: els.filter((el) => [...el.classList].some((c) => c.startsWith('lg-'))).length,
      lgInlineVars: els.filter(hasLgStyle).length,
    };
  });
  expect(leaked).toEqual({ activeClasses: 0, lgInlineVars: 0 });
  expect(errors).toEqual([]);
});

test('clean theme switching and rollback: default -> liquid-glass -> depth -> white -> default', async ({ page }) => {
  const errors = attachErrorCollector(page);
  await show(page, { theme: 'default' });
  const switchTo = async (theme) => {
    await page.evaluate(async (t) => {
      const cfg = JSON.parse(localStorage.getItem('pb-demo-config'));
      cfg.display.theme = t;
      localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
      await (await import('/panel/main.js')).loadConfig();
    }, theme);
    await expect(page.locator('html')).toHaveAttribute('data-theme', theme);
    await expect(page.locator('body')).toHaveAttribute('data-theme', theme);
  };

  await switchTo('liquid-glass');
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent').trim())).toBe('rgb(56, 152, 255)');

  await switchTo('depth');
  await switchTo('white');
  expect(await page.evaluate(() => getComputedStyle(document.body).backgroundColor)).toBe('rgb(255, 255, 255)');

  await switchTo('default');
  expect(await page.evaluate(() => getComputedStyle(document.body).backgroundColor)).toBe('rgb(6, 8, 11)');
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent').trim())).toBe('rgb(45, 212, 191)');
  expect(await page.locator('body').getAttribute('data-palette')).toBeNull();
  expect(errors).toEqual([]);
});

test('Settings page exposes Liquid Glass with localized en/vi labels and updates live preview', async ({ page }) => {
  const errors = attachErrorCollector(page);
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto('/settings/#general');
  const themeSel = page.locator('select[data-bind="display.theme"]');
  const opt = themeSel.locator('option[value="liquid-glass"]');
  await expect(opt).toHaveCount(1);
  await expect(opt).toHaveText('Liquid Glass');

  // Open live appearance preview and switch theme to liquid-glass
  await page.locator('#appearanceSettings').getByRole('button', { name: /live appearance preview/i }).click();
  const frame = page.frameLocator('iframe[title="Live appearance preview"]');
  await expect(frame.locator('.w').first()).toBeVisible({ timeout: 15_000 });
  await themeSel.selectOption('liquid-glass');
  await expect(frame.locator('html')).toHaveAttribute('data-theme', 'liquid-glass', { timeout: 10_000 });
  await expect(frame.locator('body')).toHaveAttribute('data-theme', 'liquid-glass', { timeout: 10_000 });

  // Switch settings UI language to Vietnamese and verify localized label has Vietnamese diacritics
  await page.evaluate(async () => {
    const r = await fetch('/api/settings');
    const cfg = await r.json();
    cfg.display = { ...(cfg.display || {}), language: 'vi' };
    await fetch('/api/settings', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cfg) });
  });
  await page.reload();
  await expect(page.locator('#langSel')).toHaveValue('vi', { timeout: 15_000 });
  const viLabel = (await page.locator('select[data-bind="display.theme"] option[value="liquid-glass"]').textContent() || '').trim();
  expect(viLabel).toMatch(/[\u00c0-\u1ef9]/);
  expect(errors).toEqual([]);
});
