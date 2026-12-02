const { test, expect } = require('@playwright/test');

// The panel's wallpaper layer, against the demo (which passes a config's wallpaperRev through; the picture is mocked).
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAEklEQVR4nGN4Zij9Hx9mGBkKAE+gjEEB+jX3AAAAAElFTkSuQmCC', 'base64');
const BLUE = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAEklEQVR4nGPgjX72Hx9mGBkKAIZNk0E72G3hAAAAAElFTkSuQmCC', 'base64');
const TRANSPARENT = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAE0lEQVR4nGO4plrLgA/jlRw+CgDBGF4BIBqGtwAAAABJRU5ErkJggg==', 'base64');
const LANDSCAPE_PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAFElEQVR4nGM4GuNEEmIY1TAoNAAAVJXHsX+L+WMAAAAASUVORK5CYII=', 'base64');

async function show(page, config = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((config) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'note', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Wallpaper sample' } }] }],
      ...config, display: { idleReturnSec: 0, ...(config.display || {}) } }));
  }, config);
  await page.goto('/panel/');
  await expect(page.locator('.w-note').first()).toBeVisible();
}

function updateWallpaper(page, rev, autoAccent = true, stateOnly = false) {
  return page.evaluate(async ({ rev, autoAccent, stateOnly }) => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    config.wallpaperRev = rev;
    config.display.wallpaper.autoAccent = autoAccent;
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
    if (stateOnly) {
      const panel = await import('/panel/main.js');
      panel.applyState({ ...panel.D.state, ts: Date.now(), wallpaperRev: rev });
    } else {
      window.PhoneBoxDemo.emit('refresh');
    }
  }, { rev, autoAccent, stateOnly });
}

test('without a wallpaper there is no layer and the album glow stays', async ({ page }) => {
  await show(page);
  await expect(page.locator('#wallpaper')).toHaveCount(0);
  await expect(page.locator('body')).not.toHaveClass(/has-wallpaper/);
});

test('a wallpaper is drawn behind the pages with its revision, darkening and blur', async ({ page }) => {
  const asked = [];
  await page.route('**/agent/api/wallpaper*', (route) => { asked.push(route.request().url()); route.fulfill({ body: PNG, contentType: 'image/png' }); });
  // a revision past 2^53: as a JavaScript number its last digits would be lost and two pictures could share a URL
  await show(page, { wallpaperRev: '9019088123725100162', display: { wallpaper: { dim: 60, blur: 4 } } });
  const layer = page.locator('#wallpaper');
  await expect(layer).toBeVisible();
  await expect(page.locator('body')).toHaveClass(/has-wallpaper/);
  await expect(layer.locator('img')).toHaveAttribute('src', '/agent/api/wallpaper?v=9019088123725100162');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.6');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-blur'))).toBe('4px');
  expect(asked).toHaveLength(1);
  // the layer sits under the pages and takes no taps
  expect(await layer.evaluate((el) => getComputedStyle(el).pointerEvents)).toBe('none');
});

test('out-of-range darkening and blur are clamped', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaperRev: '1', display: { wallpaper: { dim: 500, blur: -3 } } });
  const layer = page.locator('#wallpaper');
  await expect(layer).toHaveCount(1);
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.9');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-blur'))).toBe('0px');
});

test('the same Bing wallpaper covers the panel in portrait and landscape', async ({ page }) => {
  const portrait = { width: 360, height: 780 };
  const landscape = { width: 780, height: 360 };
  await page.route('**/agent/api/wallpaper?v=daily', (route) =>
    route.fulfill({ body: LANDSCAPE_PNG, contentType: 'image/png' }));

  await show(page, { wallpaperRev: 'daily', display: { theme: 'bing', orientation: 'auto' } });
  const image = page.locator('#wallpaper img');
  for (const viewport of [landscape, portrait, landscape]) {
    await page.setViewportSize(viewport);
    await expect(image).toHaveAttribute('src', '/agent/api/wallpaper?v=daily');
    await expect.poll(() => image.evaluate((el) => [el.naturalWidth, el.naturalHeight])).toEqual([16, 9]);
    await expect.poll(() => image.boundingBox()).toEqual({ x: 0, y: 0, ...viewport });
    await expect(image).toHaveCSS('object-fit', 'cover');
  }
});

test('the settings live preview shows the wallpaper with the darkening being edited', async ({ page }) => {
  // The demo has no picture. Give it a revision for the panel and mock the upload thumbnail in the settings page.
  await page.route('**/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await page.evaluate(async (b64) => {
    const config = await (await fetch('/api/settings')).json();
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...config, wallpaperRev: 'preview-picture' }));
    const original = window.fetch;
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    window.fetch = (url, options) => url === '/api/settings/wallpaper'
      ? Promise.resolve(new Response(bytes, { headers: { 'Content-Type': 'image/png' } })) : original(url, options);
    return refreshWallpaper();
  }, PNG.toString('base64'));
  await expect(page.locator('#wallpaperPreview')).toHaveAttribute('src', /^blob:/);
  await expect(page.locator('[data-bind="display.wallpaper.autoAccent"]')).toBeVisible();
  await page.locator('#appearanceSettings').getByRole('button', { name: 'Show live appearance preview', exact: true }).click();
  const frame = page.frameLocator('iframe[title="Live appearance preview"]');
  await expect(frame.locator('#wallpaper')).toHaveCount(1);
  await page.locator('[data-bind="display.wallpaper.dim"]').fill('20');
  await page.locator('[data-bind="display.wallpaper.dim"]').dispatchEvent('input');
  await expect.poll(() => frame.locator('#wallpaper').evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.2');
  await page.locator('[data-bind="display.wallpaper.filter"]').selectOption('grayscale');
  await page.locator('[data-bind="display.wallpaper.filterAmount"]').fill('75');
  await expect(frame.locator('#wallpaper img')).toHaveCSS('filter', 'blur(0px) grayscale(0.75)');
  await page.getByLabel('Theme', { exact: true }).selectOption('bing');
  await expect(frame.locator('body')).toHaveAttribute('data-theme', 'bing');
  await expect(frame.locator('#wallpaper')).toHaveCount(0);
});

test('automatic accent colours panel surfaces for the displayed revision and restores their original styles', async ({ page }) => {
  const asked = [];
  await page.route('**/agent/api/wallpaper?*', (route) => {
    const rev = new URL(route.request().url()).searchParams.get('v');
    asked.push(rev);
    return route.fulfill({ body: { warm: PNG, cool: BLUE, clear: TRANSPARENT, 'warm-again': PNG }[rev], contentType: 'image/png' });
  });
  await show(page, {
    display: { theme: 'bing', accent: '#00ff00', pageBar: 'bar', wallpaper: { autoAccent: true } },
    pages: [
      { id: 'p', title: 'P', widgets: [
        { id: 'note', type: 'note', x: 0, y: 0, w: 3, h: 2, options: { text: 'Wallpaper sample', color: '#d97706' } },
        { id: 'calendar', type: 'calendar', x: 3, y: 0, w: 3, h: 2, appearance: { style: 'glass' } },
        { id: 'world', type: 'worldclock', x: 0, y: 2, w: 6, h: 2, options: { zones: ['Tokyo=Asia/Tokyo'] } },
        { id: 'sessions', type: 'sessions', x: 0, y: 4, w: 6, h: 2 },
        { id: 'media', type: 'media', x: 6, y: 0, w: 6, h: 4 },
        { id: 'quotas', type: 'quotas', x: 6, y: 4, w: 6, h: 2 },
      ] },
      { id: 'other', title: 'Other', widgets: [] },
    ],
  });
  const bar = page.locator('#dots');
  await expect(bar).toHaveClass(/\bpagebar\b/);
  await expect(page.locator('.w-media .m-progress .fill')).toBeVisible();
  await expect(page.locator('.w-calendar')).toHaveAttribute('data-widget-surface', 'glass');
  await expect(page.locator('.sess.busy').first()).toBeVisible();
  await expect(page.locator('.q-card').first()).toBeVisible();
  const note = page.locator('.w-note');
  const noteColour = await note.evaluate((el) => getComputedStyle(el).backgroundImage);
  const surfaces = {
    card: ['.w-media.card', 'background-color'],
    cardBorder: ['.w-media.card', 'border-top-color'],
    pageBar: ['#dots', 'background-color'],
    menu: ['#overview', 'background-color'],
    play: ['.w-media .ic.play', 'background-color'],
    progress: ['.w-media .m-progress .fill', 'background-color'],
    scrub: ['.w-media .scrub-tip', 'background-color'],
    worldTime: ['.wc-t', 'color'],
    calendarTitle: ['.w-calendar .w-title', 'color'],
    glass: ['.w-calendar', 'background-image'],
    session: ['.sess.busy', 'background-color'],
    quota: ['.q-card', 'background-color'],
    quotaTrack: ['.q-card .q-dial .bg', 'stroke'],
    approval: ['.ap-card', 'background-color'],
    approvalBorder: ['.ap-card', 'border-top-color'],
    approve: ['#apAllow', 'background-color'],
    always: ['#apAlways', 'background-color'],
    deny: ['#apDeny', 'background-color'],
  };
  const colours = () => page.evaluate(async (surfaces) => {
    const read = () => Object.fromEntries(Object.entries(surfaces).map(([name, [selector, property]]) => [
      name, getComputedStyle(document.querySelector(selector)).getPropertyValue(property),
    ]));
    const current = read();
    const transitions = document.querySelector('.w-media .ic.play').getAnimations();
    if (!transitions.length) return current;
    await Promise.allSettled(transitions.map((animation) => animation.finished));
    return read();
  }, surfaces);
  const original = await colours();
  const expectRecoloured = (...previous) => expect.poll(async () => {
    const current = await colours();
    return Object.keys(current).filter((name) => previous.some((colours) => current[name] === colours[name]));
  }).toEqual([]);
  const accent = () => page.locator('html').evaluate((el) => el.style.getPropertyValue('--accent'));
  const hue = async () => {
    const rgb = (await accent()).match(/\d+/g).map(Number);
    return rgb.indexOf(Math.max(...rgb));
  };
  await updateWallpaper(page, 'warm');
  await expect.poll(hue).toBe(0);
  await expectRecoloured(original);
  const warm = await colours();
  await page.evaluate(async () => (await import('/panel/main.js')).setAmbient('47, 62, 70'));
  await expect(page.locator('.w-media .m-app')).toHaveCSS('color', await accent());
  await expect(page.locator('.cal-d.today')).toHaveCSS('background-color', await accent());
  await updateWallpaper(page, 'cool', true, true);
  await expect.poll(hue).toBe(2);
  await expectRecoloured(original, warm);
  const cool = await colours();
  await expect(page.locator('.sess.waiting').first()).toHaveCSS('background-color', 'rgba(239, 68, 68, 0.1)');
  await expect(note).toHaveCSS('background-image', noteColour);
  await expect(page.locator('#apAllow')).toHaveCSS('background-color', await accent());
  await expect(page.locator('#apRisk')).toHaveCSS('color', 'rgb(252, 165, 165)');
  await updateWallpaper(page, 'cool', false);
  await expect.poll(accent).toBe('rgb(0, 255, 0)');
  await expect.poll(colours).toEqual(original);
  await expect(page.locator('#wallpaper img')).toHaveAttribute('src', /v=cool$/);
  await updateWallpaper(page, 'cool');
  await expect.poll(hue).toBe(2);
  await expect.poll(colours).toEqual(cool);
  await updateWallpaper(page, 'clear');
  await expect.poll(accent).toBe('rgb(0, 255, 0)');
  await expect.poll(colours).toEqual(original);
  await expect(page.locator('#wallpaper img')).toHaveAttribute('src', /v=clear$/);

  await updateWallpaper(page, 'warm-again');
  await expect.poll(colours).toEqual(warm);
  const pause = bar.locator('.page-pause');
  await pause.click();
  await expect(pause).toHaveAttribute('aria-pressed', 'true');
  await expect(bar).toHaveCSS('background-color', 'rgba(20, 16, 8, 0.78)');
  await expect(bar).toHaveCSS('border-top-color', 'rgba(245, 158, 11, 0.55)');
  await pause.click();
  await updateWallpaper(page, null);
  await expect(page.locator('#wallpaper')).toHaveCount(0);
  await expect.poll(accent).toBe('rgb(0, 255, 0)');
  await expect.poll(colours).toEqual(original);
  expect(asked).toEqual(['warm', 'cool', 'clear', 'warm-again']);
});

test('every catalog widget receives both wallpaper palettes and restores its original appearance', async ({ page }) => {
  await page.route('**/agent/api/wallpaper?*', (route) => route.fulfill({
    body: new URL(route.request().url()).searchParams.get('v') === 'warm' ? PNG : BLUE,
    contentType: 'image/png',
  }));
  await page.goto('/panel/style.css');
  const catalog = await page.evaluate(() => fetch('../widgets.json').then((r) => r.json()));
  await show(page, {
    display: { theme: 'bing', idleReturnSec: 0, wallpaper: { autoAccent: false } },
    wallpaperRev: 'warm',
    pages: catalog.map((w) => ({ id: w.type, title: w.name, widgets: [{
      ...w, id: w.type, x: 0, y: 0, options: Object.fromEntries((w.options || []).map((o) => [o.key, o.default])),
    }] })),
  });
  const widgets = page.locator('#pager > .page > .grid > .w');
  await expect(widgets).toHaveCount(catalog.length);
  const styles = () => widgets.evaluateAll((nodes) => nodes.map((widget) => {
    const style = getComputedStyle(widget);
    return [style.color, style.backgroundColor, style.backgroundImage, style.borderTopColor];
  }));
  const original = await styles();
  const unchanged = async (...before) => (await styles()).flatMap((value, index) =>
    before.some((sample) => value.every((colour, i) => colour === sample[index][i])) ? [catalog[index].type] : []);

  await updateWallpaper(page, 'warm');
  await expect(page.locator('body')).toHaveClass(/wallpaper-theme/);
  await expect.poll(() => unchanged(original)).toEqual([]);
  const warm = await styles();
  await updateWallpaper(page, 'cool');
  await expect.poll(() => unchanged(original, warm)).toEqual([]);
  await updateWallpaper(page, 'cool', false);
  await expect(page.locator('body')).not.toHaveClass(/wallpaper-theme/);
  await expect.poll(styles).toEqual(original);
});

test('wallpaper colours deck surfaces and shortcut defaults while preserving configured colours and signal levels', async ({ page }) => {
  await page.route('**/agent/api/wallpaper?*', (route) => route.fulfill({
    body: new URL(route.request().url()).searchParams.get('v') === 'warm' ? PNG : BLUE,
    contentType: 'image/png',
  }));
  await show(page, {
    wallpaperRev: 'warm',
    display: { theme: 'bing', wallpaper: { autoAccent: false } },
    shortcuts: [
      { id: 'plain', label: 'Default colour', cmd: 'demo' },
      { id: 'custom', label: 'Custom colour', cmd: 'demo', color: '#60a5fa' },
    ],
    pages: [{ id: 'controls', title: 'Controls', widgets: [
      { id: 'note', type: 'note', x: 0, y: 0, w: 2, h: 2, options: { text: 'Controls' } },
      { id: 'shortcuts', type: 'shortcuts', x: 2, y: 0, w: 4, h: 2, appearance: { style: 'glass' }, options: { ids: ['plain', 'custom'], columns: 2 } },
      { id: 'trackpad', type: 'trackpad', x: 0, y: 2, w: 6, h: 4 },
      { id: 'mixer', type: 'audio-mixer', x: 6, y: 0, w: 6, h: 6 },
    ] }],
  });
  const meter = page.locator('.w-audio-mixer .deck-meter i').first();
  const computed = (locator, property) => locator.evaluate((el, property) => getComputedStyle(el).getPropertyValue(property).trim(), property);
  await expect(meter).toBeVisible();
  const level = await computed(meter, 'background-image');
  const custom = page.locator('.key[data-id="custom"]');
  const samples = () => Promise.all([
    computed(page.locator('.w-audio-mixer .deck-channel').first(), 'background-color'),
    computed(page.locator('.w-audio-mixer .deck-button').first(), 'background-color'),
    computed(page.locator('.deck-trackpad'), 'border-top-color'),
    computed(page.locator('.key[data-id="plain"]'), '--k'),
    computed(custom, 'background-image'),
  ]);
  const original = await samples();
  await updateWallpaper(page, 'warm');
  await expect.poll(async () => (await samples()).every((value, i) => value !== original[i])).toBe(true);
  const warm = await samples();
  await updateWallpaper(page, 'cool');
  await expect.poll(async () => (await samples()).every((value, i) => value !== warm[i])).toBe(true);
  await expect.poll(() => computed(custom, '--k')).toBe('#60a5fa');
  await expect(meter).toHaveCSS('background-image', level);
  await updateWallpaper(page, 'cool', false);
  await expect.poll(samples).toEqual(original);
});

test('metric labels, gauge strokes, meters and canvas plots repaint for the active accent', async ({ page }) => {
  await page.route('**/agent/api/wallpaper?*', (route) => route.fulfill({
    body: new URL(route.request().url()).searchParams.get('v') === 'warm' ? PNG : BLUE,
    contentType: 'image/png',
  }));
  await show(page, {
    wallpaperRev: 'warm',
    display: { theme: 'bing', accent: '#2dd4bf', wallpaper: { autoAccent: false } },
    pages: [{ id: 'metrics', title: 'Metrics', widgets: [
      { id: 'note', type: 'note', x: 0, y: 0, w: 2, h: 2, options: { text: 'Metrics' } },
      { id: 'stat', type: 'stat', x: 2, y: 0, w: 3, h: 2, options: { metric: 'cpu' } },
      { id: 'gauge', type: 'gauge', x: 5, y: 0, w: 3, h: 2, options: { metric: 'cpu' } },
      { id: 'temperature', type: 'gauge', x: 8, y: 0, w: 4, h: 2, options: { metric: 'cputemp' } },
      { id: 'chart', type: 'chart', x: 0, y: 2, w: 8, h: 4, options: { metrics: ['cpu', 'gpu', 'ram', 'down', 'up'] } },
      { id: 'meters', type: 'meters', x: 8, y: 2, w: 4, h: 4 },
    ] }],
  });
  await expect(page.locator('.w-chart .multi')).toHaveCount(5);
  await expect(page.locator('.w-gauge .g-dial .fg')).toHaveCount(2);
  await page.evaluate(async () => {
    const { emit, hist } = await import('/panel/main.js');
    for (const name of ['cpu', 'gpu', 'ram', 'down', 'up']) hist[name].push(30, 34);
    emit('state');
  });
  const read = () => page.evaluate(() => {
    const style = (selector) => getComputedStyle(document.querySelector(selector));
    const stroke = (selector) => document.querySelector(selector).getContext('2d').strokeStyle;
    return {
      tile: style('.w-stat').getPropertyValue('--c').trim(),
      tileStroke: stroke('.w-stat canvas'),
      ring: style('.w-gauge .fg').stroke,
      meter: style('.w-meters .track i').backgroundColor,
      legends: [...document.querySelectorAll('.w-chart .multi')].map((el) => getComputedStyle(el).color),
      chartStroke: stroke('.w-chart canvas'),
    };
  });
  const original = await read();
  expect(original.tileStroke).toBe('#2dd4bf');
  const recoloured = async (before) => {
    const after = await read();
    return after.tile !== before.tile && after.tileStroke === after.tile && after.ring !== before.ring &&
      after.meter !== before.meter && after.chartStroke !== before.chartStroke &&
      after.legends.every((legend, i) => legend !== before.legends[i]) && new Set(after.legends).size === after.legends.length;
  };

  for (const name of ['warm', 'cool']) {
    const before = await read();
    await updateWallpaper(page, name);
    await expect.poll(() => recoloured(before)).toBe(true);
  }
  const picture = page.locator('#wallpaper img');
  const beforeSrc = await picture.getAttribute('src');
  const styles = new Set([(await read()).tile]);
  const toast = page.locator('#toast');
  await page.evaluate(() => window.PhoneBoxDemo.emit('notify', {
    title: 'Build complete', text: 'Succeeded', level: 'ok', seconds: 20, vibrate: false,
  }));
  await expect(toast).toContainText('Build complete');
  const toastSurface = () => toast.evaluate((el) => {
    const style = getComputedStyle(el);
    return [style.backgroundColor, style.borderColor];
  });
  for (const accentScheme of ['vibrant', 'neutral', 'monochrome']) {
    const before = await read();
    const beforeToast = await toastSurface();
    await page.evaluate((scheme) => {
      const config = JSON.parse(localStorage.getItem('pb-demo-config'));
      config.display.wallpaper.accentScheme = scheme;
      localStorage.setItem('pb-demo-config', JSON.stringify(config));
      window.PhoneBoxDemo.emit('refresh');
    }, accentScheme);
    await expect.poll(() => recoloured(before)).toBe(true);
    await expect(picture).toHaveAttribute('src', beforeSrc);
    const accent = await page.locator('html').evaluate((html) => html.style.getPropertyValue('--accent'));
    await expect(page.locator('#apAllow')).toHaveCSS('background-color', accent);
    await expect(toast.locator('b')).toHaveCSS('color', accent);
    const afterToast = await toastSurface();
    expect(afterToast[0]).not.toBe(beforeToast[0]);
    expect(afterToast[1]).not.toBe(beforeToast[1]);
    await expect(toast.locator('.ico')).toHaveCSS('color', 'rgb(187, 247, 208)');
    styles.add((await read()).tile);
  }
  expect(styles.size).toBe(4);
  await updateWallpaper(page, 'cool', false);
  await expect.poll(read).toEqual(original);

  await page.evaluate(() => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    config.display.accent = '#15182a';
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await updateWallpaper(page, 'cool', false);
  await expect.poll(() => recoloured(original)).toBe(true);
  await expect(page.locator('#apAllow')).toHaveCSS('background-color', 'rgb(21, 24, 42)');
  await expect(page.locator('#apAllow')).toHaveCSS('color', 'rgb(255, 255, 255)');
  const warning = await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    D.state.pc.cpuTemp = 96;
    emit('state');
    return getComputedStyle(document.querySelectorAll('.w-gauge .g-dial .fg')[1]).stroke;
  });
  expect(warning).toBe('rgb(239, 68, 68)');
});

test('wallpaper filters affect the picture without changing the sampled accent', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaperRev: 'warm', display: { accent: '#00ff00', wallpaper: { autoAccent: true } } });
  const layer = page.locator('#wallpaper');
  const accent = () => page.locator('html').evaluate((el) => el.style.getPropertyValue('--accent'));
  await expect.poll(accent).not.toBe('rgb(0, 255, 0)');
  const sampled = await accent();
  async function applyFilter(filter) {
    await page.evaluate((filter) => {
      const config = JSON.parse(localStorage.getItem('pb-demo-config'));
      Object.assign(config.display.wallpaper, { filter, filterAmount: 80 });
      localStorage.setItem('pb-demo-config', JSON.stringify(config));
      window.PhoneBoxDemo.emit('refresh');
    }, filter);
    await expect(layer).toHaveAttribute('data-filter', filter);
  }
  const imageFilter = () => layer.locator('img').evaluate((el) => getComputedStyle(el).filter);
  const tint = () => layer.evaluate((el) => getComputedStyle(el, '::before').backgroundColor);
  await applyFilter('grayscale');
  expect(await imageFilter()).toBe('blur(0px) grayscale(0.8)');
  await applyFilter('frosted');
  expect(await imageFilter()).toBe('blur(16px) grayscale(0)');
  expect(await tint()).toBe('rgb(255, 255, 255)');
  await applyFilter('blue');
  expect(await tint()).toBe('rgb(48, 110, 246)');
  expect(await accent()).toBe(sampled);
});

test('the displayed wallpaper stays in place while a failed refresh is retried', async ({ page }) => {
  let requests = 0;
  await page.route('**/agent/api/wallpaper?v=warm', route => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await page.route('**/agent/api/wallpaper?v=cool', route => ++requests === 1
    ? route.fulfill({ status: 503 })
    : route.fulfill({ body: BLUE, contentType: 'image/png' }));
  await show(page, { wallpaperRev: 'warm' });
  const image = page.locator('#wallpaper img');
  await expect(image).toHaveAttribute('src', /v=warm$/);
  const failed = page.waitForResponse(response => response.url().endsWith('/wallpaper?v=cool') && response.status() === 503);
  await page.evaluate(() => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    config.wallpaperRev = 'cool';
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
    window.PhoneBoxDemo.emit('refresh');
  });
  await failed;
  await expect(image).toHaveAttribute('src', /v=warm$/);
  await expect.poll(async () => {
    await page.evaluate(async () => (await import('/panel/main.js')).loadConfig());
    return image.getAttribute('src');
  }).toMatch(/v=cool$/);
  expect(requests).toBe(2);
});

test('the Bing theme offers and saves each resolution', async ({ page }) => {
  await page.goto('/settings/#general');
  const theme = page.getByLabel('Theme', { exact: true });
  const resolution = page.locator('[data-bind="display.wallpaper.bingResolution"]');
  const save = page.locator('#save');

  await expect(theme).toHaveValue('default');
  await expect(resolution).toBeHidden();
  await theme.selectOption('bing');
  await expect(resolution).toBeVisible();
  await expect(resolution).toHaveValue('1080p');

  for (const value of ['2k', '4k', '1080p']) {
    await resolution.selectOption(value);
    await save.click();
    await expect(save).toBeDisabled();
    await page.reload();
    await expect(theme).toHaveValue('bing');
    await expect(resolution).toHaveValue(value);
  }

  await theme.selectOption('graphite');
  await expect(resolution).toBeHidden();
  await expect(page.locator('#wallpaperUpload')).toBeVisible();
  await save.click();
  await expect(save).toBeDisabled();
  await page.reload();
  await expect(theme).toHaveValue('graphite');
  await expect(resolution).toBeHidden();
});

test('the Bing theme exposes and saves Material 3 schemes and filter controls', async ({ page }) => {
  await page.goto('/settings/#general');
  const theme = page.getByLabel('Theme', { exact: true });
  const autoAccent = page.locator('[data-bind="display.wallpaper.autoAccent"]');
  const scheme = page.getByLabel('Material 3 colour scheme');
  const filter = page.locator('[data-bind="display.wallpaper.filter"]');
  const strength = page.locator('[data-bind="display.wallpaper.filterAmount"]');
  await expect(theme).toHaveValue('default');
  await expect(autoAccent).toBeHidden();
  await expect(autoAccent).not.toBeChecked();
  await expect(filter).toHaveValue('none');
  await theme.selectOption('bing');
  await expect(page.locator('#wallpaperUpload')).toBeHidden();
  await expect(page.locator('#wallpaperBingHint')).toBeVisible();
  await expect(autoAccent).toBeVisible();
  await expect(scheme).toBeHidden();
  await autoAccent.check();
  await expect(scheme).toBeVisible();
  await expect(scheme).toHaveValue('tonal-spot');
  await expect(scheme.locator('optgroup')).toHaveCount(0);
  const options = scheme.locator('option');
  await expect(options).toHaveText([
    'Tonal Spot', 'Vibrant', 'Neutral', 'Expressive', 'Monochrome', 'Fidelity', 'Content', 'Rainbow', 'Fruit Salad',
  ]);
  await scheme.selectOption('fidelity');
  await autoAccent.uncheck();
  await expect(scheme).toBeHidden();
  await autoAccent.check();
  await filter.selectOption('blue');
  await strength.fill('40');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await page.reload();
  await expect(theme).toHaveValue('bing');
  const display = await page.evaluate(async () => (await (await fetch('/api/settings')).json()).display);
  expect(display.theme).toBe('bing');
  expect(display.wallpaper).not.toHaveProperty('source');
  await expect(autoAccent).toBeChecked();
  await expect(scheme).toHaveValue('fidelity');
  expect(display.wallpaper.accentScheme).toBe('fidelity');
  await expect(filter).toHaveValue('blue');
  await expect(strength).toHaveValue('40');

  const thumbnail = page.locator('#wallpaperPreview');
  await page.route('**/api/wallpaper?v=bing-picture', route => route.fulfill({ body: PNG, contentType: 'image/png' }));
  const preview = (bingWallpaperRev) => page.evaluate(async (bingWallpaperRev) => {
    const original = window.fetch;
    window.fetch = (url, options) => url === '/api/config' ? Promise.resolve(Response.json({
      bingWallpaperRev, config: { wallpaperRev: bingWallpaperRev ?? 'custom-picture' }
    })) : original(url, options);
    try { await refreshWallpaper(); } finally { window.fetch = original; }
  }, bingWallpaperRev);
  await preview(null);
  await expect(thumbnail).toBeHidden();
  await preview('bing-picture');
  await expect(thumbnail).toHaveAttribute('src', '/api/wallpaper?v=bing-picture');
});
