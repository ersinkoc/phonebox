// The Dot matrix theme: black glass, a dot-grid backdrop, dot-matrix numerals and graphs.
const { test, expect } = require('@playwright/test');

async function show(page, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((display) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      display: { idleReturnSec: 0, theme: 'dotmatrix', ...display },
      pages: [{ id: 'theme', title: 'Theme', widgets: [
        { id: 'cpu', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        { id: 'chart', type: 'chart', x: 4, y: 0, w: 4, h: 3, options: { metrics: ['cpu'] } },
        { id: 'gauge', type: 'gauge', x: 8, y: 0, w: 4, h: 3, options: { metric: 'ram' } },
      ] }] }));
  }, display);
  await page.goto('/panel/');
  await expect(page.locator('.w-chart canvas')).toBeVisible();
}

test('the Dot matrix theme reaches <html> and draws its dot grid and red accent', async ({ page }) => {
  await show(page);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dotmatrix');
  await expect(page.locator('body')).toHaveAttribute('data-theme', 'dotmatrix');
  expect(await page.evaluate(() => document.documentElement.style.getPropertyValue('--accent'))).toBe('rgb(215, 25, 33)');
  expect(await page.evaluate(() => getComputedStyle(document.body, '::before').backgroundImage)).toContain('radial-gradient');
});

test('the Dot matrix theme draws charts as a dot matrix and reuses the background grid', async ({ page }) => {
  await show(page);
  const drawn = await page.evaluate(async () => {
    const { chart } = await import('/panel/main.js');
    const order = [], backgrounds = [], dots = [];
    let path = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '',
      clearRect() {}, beginPath() { path = []; }, moveTo() {}, arc(x, y, r) { order.push('arc'); path.push({ x, y, r }); },
      fill() { order.push('fill'); dots.push(...path.map((d) => ({ ...d, color: String(context.fillStyle) }))); },
      stroke() { order.push('stroke'); },
      drawImage(bg) { backgrounds.push(bg); },
    };
    const canvas = { clientWidth: 200, clientHeight: 100, getContext: () => context };
    const data = Array.from({ length: 90 }, (_, i) => 20 + Math.sin(i / 8) * 20 + i * 0.4);
    const series = [{ key: 'cpu', data, color: '#f2f2f2', max: 100 }];
    chart(canvas, series);
    chart(canvas, series);
    const before = backgrounds[0];
    canvas.clientWidth = 220;
    chart(canvas, series);
    return {
      strokes: order.filter((x) => x === 'stroke').length,
      arcs: order.filter((x) => x === 'arc').length,
      fills: order.filter((x) => x === 'fill').length,
      copies: backgrounds.length,
      reused: backgrounds[0] === backgrounds[1],
      resized: backgrounds[2] !== before && backgrounds[2].width,
      colors: [...new Set(dots.map((d) => d.color))],
    };
  });
  expect(drawn.strokes).toBe(0);
  expect(drawn.arcs).toBeGreaterThan(10);
  expect(drawn.fills).toBe(3 * 3); // the area, the curve and the newest value of three drawings: not one fill per dot
  expect(drawn.colors).toEqual(['#f2f2f2', '#d71921']);
  expect(drawn.copies).toBe(3);
  expect(drawn.reused).toBe(true);
  expect(drawn.resized).toBe(220);
});

test('the Dot matrix theme draws multi-series charts as coloured lines over the dot grid', async ({ page }) => {
  await show(page);
  const drawn = await page.evaluate(async () => {
    const { chart } = await import('/panel/main.js');
    const strokes = [], dots = [];
    let last = null, dash = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '', lineWidth: 0, lineJoin: '', lineCap: '',
      clearRect() {}, beginPath() {}, moveTo() {}, lineTo() {}, quadraticCurveTo() {},
      setLineDash(next) { dash = next; },
      stroke() { strokes.push({ color: String(context.strokeStyle), dash: [...dash], width: context.lineWidth }); },
      arc(x, y, r) { last = { x, y, r }; },
      fill() { dots.push({ ...last, color: String(context.fillStyle) }); },
      drawImage() {},
    };
    const canvas = { clientWidth: 400, clientHeight: 160, getContext: () => context };
    const data = Array.from({ length: 90 }, (_, i) => 20 + Math.sin(i / 8) * 20 + i * 0.4);
    chart(canvas, [
      { data, color: '#f2f2f2', max: 100 },
      { data, color: '#d9d9d9', max: 100 },
      { data, color: '#f2f2f2', max: 100 },
    ]);
    return {
      strokes,
      dots: dots.map((d) => d.color),
    };
  });
  expect(drawn.strokes.map((s) => s.color)).toEqual(['#f2f2f2', '#9a9a9a', '#d71921']);
  expect(drawn.strokes.every((s) => s.dash.length === 0 && s.width > 0)).toBe(true);
  expect(drawn.dots).toEqual(['#f2f2f2', '#9a9a9a', '#d71921']);
});

test('the Dot matrix theme shows matching dot swatches for a multi-series chart', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      display: { idleReturnSec: 0, theme: 'dotmatrix' },
      pages: [{ id: 'theme', title: 'Theme', widgets: [
        { id: 'chart', type: 'chart', x: 0, y: 0, w: 8, h: 4, options: { metrics: ['cpu', 'ram', 'net', 'gputemp'] } },
      ] }] }));
  });
  await page.goto('/panel/');
  const swatches = page.locator('.w-chart .multi .chart-swatch');
  await expect(swatches).toHaveCount(4);
  const styles = await swatches.evaluateAll((all) => all.map((s) => {
    const line = s.querySelector('path');
    return { color: getComputedStyle(s).color, dash: line.getAttribute('stroke-dasharray') };
  }));
  expect(styles.map((s) => s.color)).toEqual(['rgb(242, 242, 242)', 'rgb(154, 154, 154)', 'rgb(215, 25, 33)', 'rgb(242, 242, 242)']);
  expect(styles.map((s) => s.dash)).toEqual([null, null, null, '0.1 4']);
});

test('the Dot matrix theme marks the newest sample rather than the column peak', async ({ page }) => {
  await show(page);
  const drawn = await page.evaluate(async () => {
    const { chart } = await import('/panel/main.js');
    const dots = [];
    let path = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '',
      clearRect() {}, beginPath() { path = []; }, moveTo() {}, arc(x, y, r) { path.push({ x, y, r }); },
      fill() { dots.push(...path.map((d) => ({ ...d, color: String(context.fillStyle) }))); },
      stroke() {}, drawImage() {},
    };
    const canvas = { clientWidth: 200, clientHeight: 100, getContext: () => context };
    const data = new Array(88).fill(0).concat([100, 0]);
    chart(canvas, [{ data, color: '#f2f2f2', max: 100 }]);
    const red = dots.filter((d) => /^#d71921$/i.test(d.color));
    return {
      red: red.map(({ y }) => y),
      newestY: (Math.floor(100 / 6) - 0.5) * (100 / Math.floor(100 / 6)),
    };
  });
  expect(drawn.red).toHaveLength(1);
  expect(drawn.red[0]).toBeCloseTo(drawn.newestY, 1);
});

test('the Dot matrix theme preserves chosen card surfaces and colours', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      display: { idleReturnSec: 0, theme: 'dotmatrix' },
      pages: [{ id: 'cards', title: 'Cards', widgets: [
        { id: 'glass', type: 'stat', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' }, appearance: { style: 'glass' } },
        { id: 'note', type: 'note', x: 4, y: 0, w: 4, h: 3, options: { text: 'Colour note', color: '#22c55e' } },
      ] }] }));
  });
  await page.goto('/panel/');
  const stat = page.locator('.w-stat');
  await expect(stat).toHaveAttribute('data-widget-surface', 'glass');
  expect(await stat.evaluate((el) => getComputedStyle(el).backgroundImage)).toContain('linear-gradient(145deg');
  expect(await stat.evaluate((el) => getComputedStyle(el).boxShadow)).toContain('inset');
  const note = page.locator('.w-note');
  expect(await note.evaluate((el) => getComputedStyle(el).backgroundImage)).not.toBe('none');
});

test('the Dot matrix theme gives a sub-page gauge its own mask id', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false },
      shortcuts: [{ id: 'open-sub', label: 'Open', icon: '⚙️', color: '#6b7280', cmd: 'open.exe', subPage: 'sub' }],
      display: { idleReturnSec: 0, theme: 'dotmatrix' },
      pages: [
        { id: 'main', title: 'Main', widgets: [
          { id: 'g-main', type: 'gauge', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
          { id: 'keys', type: 'shortcuts', x: 4, y: 0, w: 4, h: 3, options: { ids: ['open-sub'], columns: 1 } },
        ] },
        { id: 'sub', title: 'Sub', subPage: true, widgets: [
          { id: 'g-sub', type: 'gauge', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
        ] },
      ] }));
  });
  await page.goto('/panel/');
  const key = page.locator('.w-shortcuts .key');
  await expect(key).toBeVisible();
  await key.click();
  const pager = page.locator('#pager');
  await expect(pager).toHaveClass(/sub-open/);
  const sub = pager.locator(':scope > .page').nth(1);
  await expect(sub).toBeVisible();
  const owned = await sub.evaluate((el) => {
    const dots = el.querySelector('.w-gauge .g-dial .fg-dots');
    const id = dots.getAttribute('mask').replace(/^url\(#|\)$/g, '');
    return document.getElementById(id)?.closest('.page') === el;
  });
  expect(owned).toBe(true);
});

test('the Dot matrix theme: twelve series of one chart never look the same, whatever their metrics are', async ({ page }) => {
  await show(page);
  const styles = await page.evaluate(async () => {
    const { dotSeriesStyle } = await import('/panel/main.js');
    return Array.from({ length: 12 }, (_, i) => dotSeriesStyle(i));
  });
  expect(new Set(styles.map((style) => JSON.stringify(style))).size).toBe(12);
});

test('the Dot matrix theme keeps multi-series styling when one series has no samples', async ({ page }) => {
  await show(page);
  const drawn = await page.evaluate(async () => {
    const { chart, dotSeriesStyle } = await import('/panel/main.js');
    const strokes = [], fills = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '', lineWidth: 0, lineJoin: '', lineCap: '',
      clearRect() {}, drawImage() {}, beginPath() {}, moveTo() {}, lineTo() {}, quadraticCurveTo() {}, setLineDash() {},
      arc() {},
      stroke() { strokes.push(String(context.strokeStyle)); },
      fill() { fills.push(String(context.fillStyle)); },
    };
    const canvas = { clientWidth: 200, clientHeight: 100, getContext: () => context };
    const data = Array.from({ length: 90 }, (_, i) => 20 + i * 0.4);
    chart(canvas, [
      { data: [], color: '#f2f2f2', max: 100 },
      { data, color: '#f2f2f2', max: 100 },
    ]);
    return { strokes, fills, style: dotSeriesStyle(1) };
  });
  expect(drawn.strokes).toEqual([drawn.style.color]);
  expect(drawn.fills).toEqual([drawn.style.color]);
});

test('the Dot matrix theme draws short FPS histories', async ({ page }) => {
  await show(page);
  const arcs = await page.evaluate(async () => {
    const { gameChart } = await import('/panel/main.js');
    const cv = document.createElement('canvas');
    cv.style.cssText = 'position:absolute;left:-9999px;width:200px;height:100px';
    Object.defineProperty(cv, 'clientWidth', { value: 200 });
    Object.defineProperty(cv, 'clientHeight', { value: 100 });
    document.body.append(cv);
    const drawn = [];
    const context = {
      globalAlpha: 1, fillStyle: '', strokeStyle: '', lineWidth: 0,
      setTransform() {}, clearRect() {}, drawImage() {}, beginPath() {}, moveTo() {}, lineTo() {}, stroke() {}, setLineDash() {},
      arc(x, y) { drawn.push({ x, y }); },
      fill() {},
    };
    cv.getContext = () => context;
    gameChart(cv, [60], null, null);
    const one = drawn.length;
    drawn.length = 0;
    gameChart(cv, [60, 60, 60, 60, 60, 60], null, null);
    const six = drawn.length;
    drawn.length = 0;
    gameChart(cv, [0, 0, 0, 0, 0, 0, 100], null, null);
    const top = Math.min(...drawn.map((d) => d.y));
    cv.remove();
    return { one, six, top };
  });
  expect(arcs.top).toBeLessThan(50); // the newest value, though most columns hold the zeros before it
  expect(arcs.one).toBeGreaterThan(0);
  expect(arcs.six).toBeGreaterThan(0);
});

test('the Dot matrix theme draws gauges as dotted rings', async ({ page }) => {
  await show(page);
  const dial = page.locator('.w-gauge .g-dial');
  await expect(dial.locator('svg')).toBeVisible();
  const styles = await dial.evaluate((el) => {
    const cs = (sel) => getComputedStyle(el.querySelector(sel));
    return {
      dotsDisplay: cs('.fg-dots').display,
      dotsDash: cs('.fg-dots').strokeDasharray,
      bgDash: cs('.bg').strokeDasharray,
      fgVisibility: cs('.fg').visibility,
      clipOffset: el.querySelector('.fg-clip').getAttribute('stroke-dashoffset'),
      fgOffset: el.querySelector('.fg').getAttribute('stroke-dashoffset'),
    };
  });
  expect(styles.dotsDisplay).not.toBe('none');
  expect(styles.dotsDash).not.toBe('none');
  expect(styles.bgDash).not.toBe('none');
  expect(styles.fgVisibility).toBe('hidden');
  expect(styles.clipOffset).toBe(styles.fgOffset);
});

test('the Dot matrix theme keeps the Play icon apart from its disc', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      display: { idleReturnSec: 0, theme: 'dotmatrix' },
      pages: [{ id: 'm', title: 'M', widgets: [{ id: 'media', type: 'media', x: 0, y: 0, w: 6, h: 3, options: {} }] }] }));
  });
  await page.goto('/panel/');
  const play = page.locator('.w-media .ic.play');
  await expect(play).toHaveCSS('background-color', 'rgb(242, 242, 242)');
  await expect(play).toHaveCSS('color', 'rgb(11, 13, 16)');
});

async function openAod(page, extra = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((extra) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false, ...(extra.night || {}) }, shortcuts: [],
      weather: { city: '', unit: 'celsius', model: '' },
      display: { idleReturnSec: 0, theme: 'dotmatrix', ...(extra.display || {}) },
      pages: [{ id: 'night', title: 'Night', widgets: [{ id: 'n', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Night' } }] }] }));
  }, extra);
  await page.goto('/panel/');
  await expect(page.locator('.w-note')).toBeVisible();
  await page.evaluate(async () => { (await import('/panel/main.js')).setAod(true); });
  await expect(page.locator('body')).toHaveClass(/(^|\s)night($|\s)/);
}

test('the Dot matrix theme styles the night screen and AOD', async ({ page }) => {
  await openAod(page);
  const night = page.locator('#night');
  await expect(night).toHaveCSS('color', 'rgb(242, 242, 242)');
  expect(await night.evaluate((el) => getComputedStyle(el).backgroundImage)).toContain('radial-gradient');
  await expect(page.locator('#nClock')).toHaveCSS('font-family', /PB Dot/);
  await expect(page.locator('#nClock .n-colon')).toHaveCSS('color', 'rgb(215, 25, 33)');
  await expect(page.locator('#nClock .n-colon')).toHaveCSS('animation-name', 'none'); // nothing blinks in a dark room
  await expect(page.locator('#nDate')).toHaveCSS('text-transform', 'uppercase');
  await expect(page.locator('#nAodExit')).toHaveCSS('border-color', 'rgb(215, 25, 33)');
  await expect(page.locator('#nClock')).toHaveText(/^\d{1,2}:\d{2}(?: [AP]M)?$/);
});

test('the Dot matrix night screen keeps an explicit night text colour', async ({ page }) => {
  for (const [night, display, expected] of [
    [{ textColor: 'white' }, {}, 'rgb(212, 212, 216)'],
    [{ textColor: 'accent' }, { accent: '#3366ff' }, 'rgb(51, 102, 255)'],
  ]) {
    await openAod(page, { night, display });
    await expect(page.locator('#night')).toHaveCSS('color', expected);
  }
});

test('the Dot matrix theme draws yesterday\'s close once, as a row of dots', async ({ page }) => {
  await show(page);
  const strokes = await page.evaluate(async () => {
    const { stockChart } = await import('/panel/main.js');
    const cv = document.createElement('canvas');
    Object.defineProperty(cv, 'clientWidth', { value: 200 });
    Object.defineProperty(cv, 'clientHeight', { value: 100 });
    cv.getBoundingClientRect = () => ({ width: 200, height: 100 });
    const real = cv.getContext('2d');
    let n = 0;
    const stroke = real.stroke.bind(real);
    real.stroke = () => { n++; stroke(); };
    stockChart(cv, { code: 'usaapl', prevClose: 100, points: [['a', 100], ['b', 110], ['c', 105]] });
    return { n, painted: real.getImageData(0, 0, cv.width, cv.height).data.some((v) => v > 0) };
  });
  expect(strokes).toEqual({ n: 0, painted: true });
});
