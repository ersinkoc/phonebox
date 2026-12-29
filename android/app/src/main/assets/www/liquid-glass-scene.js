// The backdrop of the Liquid Glass theme: a few wide folds of light, on one canvas behind the pages. Glass shows by what is
// behind it, and an even glow gives it nothing to show. It is drawn once, and again when the screen or the colour changes,
// so it costs nothing while the panel is used. The first fold has the panel's ambient colour, which follows the album art.
// With a wallpaper, with album art colours behind the pages, with safe graphics or on e-ink it is not drawn.
// Chromium 80 like the rest of the panel.

const MAX_LIGHT = 0.07; // the brightest a fold gets (relative luminance): text stays readable on it, and on the clear cards over it

const linear = (v) => { v /= 255; return v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };

/** This colour ("r, g, b"), darkened as far as MAX_LIGHT asks. */
function quiet(colour) {
  const c = colour.split(',').map(Number);
  let part = 1;
  while (part > 0.05 && 0.2126 * linear(c[0] * part) + 0.7152 * linear(c[1] * part) + 0.0722 * linear(c[2] * part) > MAX_LIGHT) part -= 0.02;
  return c.map((v) => Math.round(v * part)).join(', ');
}

/** Draws it, w x h CSS px, on a canvas of any size. False when the browser gives no 2D context. */
export function paintScene(c, w, h, accent) {
  const g = c.getContext('2d');
  if (!g) return false;
  g.setTransform(c.width / w, 0, 0, c.height / h, 0, 0);
  const sky = g.createLinearGradient(0, 0, w * 0.5, h);
  sky.addColorStop(0, '#0a1230'); sky.addColorStop(0.55, '#0b0d24'); sky.addColorStop(1, '#05070f');
  g.fillStyle = sky; g.fillRect(0, 0, w, h);
  // [left, first bend, second bend, right] of the upper edge in parts of the height, thickness, the colours across it
  const folds = [
    [0.62, -0.22, 0.34, -0.42, 0.62, [accent, accent]],
    [0.96, 0.14, 0.66, -0.12, 0.54, ['124, 92, 255', '94, 60, 220']],
    [1.24, 0.52, 0.92, 0.20, 0.48, ['255, 98, 146', '214, 60, 150']],
    [1.50, 0.88, 1.12, 0.54, 0.44, ['255, 170, 92', '255, 120, 90']],
  ];
  for (const [a, b, d, e, thick, colours] of folds) {
    const edge = (y) => { g.moveTo(-10, (a + y) * h); g.bezierCurveTo(w * 0.34, (b + y) * h, w * 0.62, (d + y) * h, w + 10, (e + y) * h); };
    const fill = g.createLinearGradient(w * 0.42, h * Math.min(b, d) , w * 0.58, h * (Math.max(b, d) * 0.72 + thick));
    const [lit, deep] = colours.map(quiet);
    fill.addColorStop(0, `rgba(${lit}, .95)`); fill.addColorStop(0.55, `rgba(${deep}, .66)`); fill.addColorStop(1, `rgba(${deep}, 0)`);
    g.beginPath(); edge(0);
    g.lineTo(w + 10, (e + thick) * h);
    g.bezierCurveTo(w * 0.62, (d + thick) * h, w * 0.34, (b + thick) * h, -10, (a + thick) * h);
    g.closePath(); g.fillStyle = fill; g.fill();
    g.beginPath(); edge(0); g.lineWidth = 1.2; g.strokeStyle = 'rgba(255, 255, 255, .10)'; g.stroke();
  }
  return true;
}

/** The panel's ambient colour as "r, g, b". */
export function ambientColour() {
  const c = getComputedStyle(document.documentElement).getPropertyValue('--ambient').trim();
  return /^\d+\s*,\s*\d+\s*,\s*\d+$/.test(c) ? c : '56, 152, 255';
}

let canvas = null, drawn = '', timer = 0, watcher = null;

function clear() {
  // removing a class that is not there still writes the attribute, and the watcher would draw again for that
  if (document.body.classList.contains('lg-scene')) document.body.classList.remove('lg-scene');
  if (canvas) canvas.remove();
  canvas = null;
  drawn = '';
}

function draw() {
  const body = document.body.classList;
  const show = watcher !== null && !document.documentElement.classList.contains('safe-gfx') && !body.contains('e-ink')
    && !body.contains('has-wallpaper') && !body.contains('album-tint-on');
  if (!show) { clear(); return; }
  const w = window.innerWidth, h = window.innerHeight, k = Math.min(window.devicePixelRatio || 1, 1.5), colour = ambientColour();
  const key = [w, h, k, colour].join('|');
  if (key === drawn) return;
  if (!canvas) {
    canvas = document.createElement('canvas');
    canvas.id = 'lgScene';
    canvas.setAttribute('aria-hidden', 'true');
  }
  canvas.width = Math.round(w * k); canvas.height = Math.round(h * k);
  if (!paintScene(canvas, w, h, colour)) { clear(); return; }
  if (!canvas.isConnected) document.body.prepend(canvas);
  body.add('lg-scene'); // the theme's own glow makes room for it (theme-liquid-glass-scene.css)
  drawn = key;
}

const later = () => { clearTimeout(timer); timer = setTimeout(draw, 40); };

export function setLiquidGlassScene(on) {
  if (on === (watcher !== null)) return;
  if (on) {
    watcher = new MutationObserver(later);
    watcher.observe(document.documentElement, { attributes: true, attributeFilter: ['class', 'style'] });
    watcher.observe(document.body, { attributes: true, attributeFilter: ['class'] });
    window.addEventListener('resize', later);
  } else {
    watcher.disconnect();
    watcher = null;
    window.removeEventListener('resize', later);
    clearTimeout(timer);
  }
  draw();
}
