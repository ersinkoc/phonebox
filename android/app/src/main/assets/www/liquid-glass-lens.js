// The lens of the Liquid Glass theme:
// - Tier 1 (live WebGL1, liquid-glass-gl.js): single-pass GPU refraction over the stationary backdrop with real-time
//   scroll tracking, Apple iOS 26 squircle optics, touch specular bloom, passive tilt light, and 2-pass GPU blur.
// - Tier 2 (2D Canvas fallback, below): CPU-baked optical lens per page when WebGL is unavailable, context is lost,
//   reduced-motion is requested, or the FPS/frame-time watchdog degrades for low-end GPUs.
// - Tier 3 (pure CSS, theme-liquid-glass.css): automatic fallback for safe-gfx, e-ink, no-shadows, album-tint-on,
//   card-edit, or prefers-reduced-transparency: reduce.
// Chromium 80+ compatible.

import { paintScene, ambientColour } from './liquid-glass-scene.js';
import { createLiquidGlassGL } from './liquid-glass-gl.js';

const RIM = 16;          // CSS px of the refined optical meniscus that bends the picture
const BEND = 38;         // how far in from the very edge the refracted sample comes from, CSS px
const DISPERSION = 0.09; // blue bends slightly more than red
const MAX_LIGHT = 0.095; // brightest the card middle may be (relative luminance), so --dim stays >= 4.5:1
const TINT = [11, 16, 30]; // deep optical sapphire glass tint
const BLUR_STEP = 6;     // the frosted copy has one pixel for this many CSS px
const BUDGET_MS = 9;     // work per turn before the panel gets a break
const CARDS = '.w.card:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"])'
  + ':not([data-widget-surface="glass"]):not(.w-shortcuts):not(.w-processes):not(.w-quotas):not(.w-note):not(.w-image)'
  + ':not(.w-discord-bar):not(.bare-html)';
// Unified Tier 1 WebGL selector: covers standard cards, [data-widget-surface="glass"], .w-note, theme Discord bar,
// plus inner AI Quota cards (.q-grid > .q-card), shortcut/button keys (.key:not(.k-cover)), and process rows (.proc),
// while skipping opaque/special surfaces (flat, borderless, bare-html, .w-image, .pet-screen-box, .k-cover).
const GL_CARDS = [
  '.w.card:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"]):not(.w-shortcuts):not(.w-processes):not(.w-quotas):not(.w-note):not(.w-image):not(.w-discord-bar):not(.bare-html):not(.pet-screen-box)',
  '.w.w-note:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"]):not(.bare-html)',
  '.w.card.w-discord-bar[data-discord-bar-background="theme"]:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"])',
  '.w.w-quotas:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"]) .q-grid > .q-card',
  '.w:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"]) .key:not(.k-cover)',
  '.w.w-processes:not([data-widget-surface="flat"]):not([data-widget-surface="borderless"]) .proc',
].join(', ');
const INNER_CONTAINERS = '.w-quotas, .w-processes, .w-shortcuts, .w-button';

let pager = null, back = null, backKey = '', timer = 0, run = 0, movedAt = 0;
let pageWatch = null, sizeWatch = null, rootWatch = null, innerWatch = null;
let wallWatched = null, albumWatched = null;
let sized = new WeakSet(); // cards sizeWatch follows
let watchedContainers = new WeakSet(); // quota/process/shortcut containers innerWatch follows
const drawn = new Map();   // page -> what its Tier 2 canvas was drawn from

// Tier 1 WebGL state
let glEngine = null;
let glFallbackReason = null; // non-null once WebGL fails, loses context, trips watchdog, or is forced off
let glRetryTimer = 0;
let glRetryAt = 0;
let glSlowRetries = 0;
let lastEnvKey = '';
const cardSizes = new WeakMap(); // el -> "w,h" to ignore no-op ResizeObserver firings

const canvasOf = (w, h) => { const c = document.createElement('canvas'); c.width = w; c.height = h; return c; };
// A canvas whose pixels are read is kept in memory, not on the GPU: reading it back from there takes a phone most of a second.
const penOf = (c) => c.getContext('2d', { willReadFrequently: true });
const lin = new Float32Array(256);
for (let i = 0; i < 256; i++) { const v = i / 255; lin[i] = v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }

const clearQuery = window.matchMedia ? window.matchMedia('(prefers-reduced-transparency: reduce)') : null;
const motionQuery = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
const lightOf = (r, g, b) => 0.2126 * lin[r] + 0.7152 * lin[g] + 0.0722 * lin[b];

// A phone with little memory or few cores gets one pixel per CSS px: the picture is soft there, the light on the rim not.
function scaleFor() {
  const small = (navigator.deviceMemory && navigator.deviceMemory <= 2) || (navigator.hardwareConcurrency || 8) <= 4;
  return Math.min(window.devicePixelRatio || 1, small ? 1 : 1.5);
}

// Tier 2 2D Canvas usability (keeps album-tint-on excluded for upstream liquid-glass-lens.spec.js parity)
function usable() {
  const b = document.body.classList;
  return !document.documentElement.classList.contains('safe-gfx') && !b.contains('e-ink') && !b.contains('album-tint-on')
    && !b.contains('card-edit') && !b.contains('no-shadows')
    && !(clearQuery && clearQuery.matches);
}

// Tier 1 WebGL usability: STAYS ACTIVE during Vivid & Immersive album-tint (body.album-tint-on)
// so glass cards refract live album-art gradients consistently with Off/Subtle modes!
function usableForWebGL() {
  const b = document.body.classList;
  return !document.documentElement.classList.contains('safe-gfx') && !b.contains('e-ink')
    && !b.contains('card-edit') && !b.contains('no-shadows')
    && !(clearQuery && clearQuery.matches);
}

function wantsReducedMotion() {
  return Boolean(motionQuery && motionQuery.matches);
}

function canUseWebGL() {
  return Boolean(pager) && usableForWebGL() && !wantsReducedMotion() && !glFallbackReason && !window.__pbLiquidGlassForceCanvas;
}

/** Reads the active Vivid/Immersive .album-tint layer's normalized backgroundImage + backgroundColor. */
function activeAlbumTintBg() {
  const layer = document.querySelector('body > .album-tint > .at-layer.on')
    || document.querySelector('body > .album-tint > .at-layer');
  if (!layer || !layer.style) return '';
  const img = layer.style.backgroundImage || '';
  const col = layer.style.backgroundColor || '';
  if ((!img || img === 'none') && (!col || col === 'transparent' || col === 'initial')) return '';
  return `${img}||${col}`;
}

/** Paints main.js's Vivid/Immersive .album-tint CSS radial-gradient layers + Immersive base color onto a canvas. */
export function paintAlbumTint(c, w, h, spec) {
  const g = c.getContext('2d');
  if (!g) return false;
  g.setTransform(c.width / w, 0, 0, c.height / h, 0, 0);
  g.fillStyle = getComputedStyle(document.body).backgroundColor || '#070b14';
  g.fillRect(0, 0, w, h);
  if (!spec) return true;

  const sep = spec.indexOf('||');
  const bgImg = sep >= 0 ? spec.slice(0, sep).trim() : spec.trim();
  const bgCol = sep >= 0 ? spec.slice(sep + 2).trim() : '';
  let drewAny = false;

  // Paint Immersive base color first (underneath all radial glow layers)
  if (bgCol && bgCol !== 'transparent' && bgCol !== 'initial' && bgCol !== 'none') {
    g.fillStyle = bgCol;
    g.fillRect(0, 0, w, h);
    drewAny = true;
  }

  // Split top-level comma-separated radial-gradient() layers (ignoring commas inside parentheses)
  const layers = [];
  if (bgImg && bgImg !== 'none') {
    let depth = 0, start = 0;
    for (let i = 0; i < bgImg.length; i++) {
      const ch = bgImg[i];
      if (ch === '(') depth++;
      else if (ch === ')') depth = Math.max(0, depth - 1);
      else if (ch === ',' && depth === 0) {
        layers.push(bgImg.slice(start, i).trim());
        start = i + 1;
      }
    }
    const tail = bgImg.slice(start).trim();
    if (tail) layers.push(tail);
  }

  // CSS paints background layers bottom-to-top (last layer first)
  for (let i = layers.length - 1; i >= 0; i--) {
    const layer = layers[i];
    if (!layer) continue;
    const rg = /^radial-gradient\((.*)\)$/i.exec(layer);
    if (!rg) {
      const col = /(?:rgba?\([^)]+\)|#[0-9a-f]{3,8})/i.exec(layer);
      if (col) {
        g.fillStyle = col[0];
        g.fillRect(0, 0, w, h);
        drewAny = true;
      }
      continue;
    }
    const inner = rg[1];
    // Chromium omits default "ellipse" keyword when serializing style.backgroundImage -> match both forms!
    const geom = /(?:ellipse\s+)?([\d.]+)%\s+([\d.]+)%\s+at\s+([\d.]+)%\s+([\d.]+)%/i.exec(inner);
    const rx = geom ? (parseFloat(geom[1]) / 100) * w : w * 0.45;
    const ry = geom ? (parseFloat(geom[2]) / 100) * h : h * 0.72;
    const cx = geom ? (parseFloat(geom[3]) / 100) * w : w * 0.5;
    const cy = geom ? (parseFloat(geom[4]) / 100) * h : h * 0.5;

    const stopRe = /(rgba?\([^)]+\)|#[0-9a-f]{3,8})(?:\s+([\d.]+)%)?/gi;
    const stops = [];
    let m;
    while ((m = stopRe.exec(inner))) {
      stops.push([m[1], m[2] !== undefined ? Math.min(1, Math.max(0, parseFloat(m[2]) / 100)) : null]);
    }
    if (!stops.length || rx <= 0 || ry <= 0) continue;

    g.save();
    g.translate(cx, cy);
    g.scale(rx, ry);
    const grad = g.createRadialGradient(0, 0, 0, 0, 0, 1);
    for (let s = 0; s < stops.length; s++) {
      const pos = stops[s][1] !== null ? stops[s][1] : (stops.length === 1 ? 0 : s / (stops.length - 1));
      grad.addColorStop(pos, stops[s][0]);
    }
    g.fillStyle = grad;
    g.fillRect(-1.5, -1.5, 3, 3);
    g.restore();
    drewAny = true;
  }

  if (!drewAny) paintScene(c, w, h, ambientColour());
  return true;
}

// ---------- what is behind the glass ----------

/** The wallpaper as style.css draws it: its crop and zoom, its blur, and the shade over it. Exported for the test. */
export function paintWallpaper(c, w, h, img, el) {
  const s = getComputedStyle(el), g = c.getContext('2d');
  const read = (name, or) => { const v = parseFloat(s.getPropertyValue(name)); return Number.isFinite(v) ? v : or; };
  const crop = (s.getPropertyValue('--wp-crop') || '50% 50%').trim().split(/\s+/).map((v) => parseFloat(v) / 100);
  const zoom = read('--wp-zoom', 1), blur = read('--wp-blur', 0), dim = read('--wp-dim', 0.45);
  const W = w + 4 * blur, H = h + 4 * blur; // it reaches past the screen by twice the blur
  const cover = Math.max(W / img.naturalWidth, H / img.naturalHeight);
  const iw = img.naturalWidth * cover, ih = img.naturalHeight * cover;
  const x = (W - iw) * crop[0], y = (H - ih) * crop[1], ox = W * crop[0], oy = H * crop[1];
  const k = c.width / w;
  g.fillStyle = getComputedStyle(document.body).backgroundColor; g.fillRect(0, 0, c.width, c.height); // a picture can be clear in places
  // blurred by making it small and large again: a step of twice the radius spreads an edge as far as blur() does
  const soft = blur > 1 ? canvasOf(Math.max(8, Math.round(w / (2 * blur))), Math.max(8, Math.round(h / (2 * blur)))) : c;
  const p = soft.getContext('2d');
  p.imageSmoothingQuality = 'high';
  p.setTransform(soft.width / w, 0, 0, soft.height / h, 0, 0);
  p.drawImage(img, ox + (x - ox) * zoom - 2 * blur, oy + (y - oy) * zoom - 2 * blur, iw * zoom, ih * zoom);
  if (soft !== c) { g.imageSmoothingQuality = 'high'; g.drawImage(soft, 0, 0, c.width, c.height); }
  g.setTransform(k, 0, 0, k, 0, 0);
  g.fillStyle = `rgba(0, 0, 0, ${dim})`; g.fillRect(0, 0, w, h);
}

let picture = null; // the wallpaper on screen, for drawing it: { url, img }
/** The picture of the wallpaper, or null while it loads. It comes from the browser's cache: it is on screen already. */
function pictureOf(el) {
  const m = /url\("?([^")]+)"?\)/.exec(el.style.backgroundImage || '');
  if (!m) return null;
  if (!picture || picture.url !== m[1]) {
    const img = new Image();
    picture = { url: m[1], img };
    img.onload = () => plan();
    img.onerror = () => { if (picture && picture.img === img) picture = null; };
    img.src = m[1];
  }
  return picture.img.complete && picture.img.naturalWidth ? picture.img : null;
}

/** A box blur, three times over, of the small copy. */
function soften(data, w, h, r) {
  const px = data.data, tmp = new Float32Array(Math.max(w, h) * 3);
  const line = (start, step, n) => {
    for (let c = 0; c < 3; c++) {
      let sum = 0;
      for (let i = -r; i <= r; i++) sum += px[start + Math.min(n - 1, Math.max(0, i)) * step + c];
      for (let i = 0; i < n; i++) {
        tmp[i] = sum / (2 * r + 1);
        sum += px[start + Math.min(n - 1, i + r + 1) * step + c] - px[start + Math.max(0, i - r) * step + c];
      }
      for (let i = 0; i < n; i++) px[start + i * step + c] = tmp[i];
    }
  };
  for (let pass = 0; pass < 3; pass++) {
    for (let y = 0; y < h; y++) line(y * w * 4, 4, w);
    for (let x = 0; x < w; x++) line(x * 4, w * 4, h);
  }
}

const rest = () => new Promise((done) => setTimeout(done, 0));

/** The picture behind the pages at the lens's scale, and its frosted copy. Null when something changed meanwhile or there is
 * no memory for it. Its steps take a slow phone tens of ms each, so the panel gets a turn between them. */
async function backdrop(mine) {
  const w = window.innerWidth, h = window.innerHeight, k = scaleFor();
  const colour = ambientColour();
  const wall = document.body.classList.contains('has-wallpaper') ? document.getElementById('wallpaper') : null;
  const key = [w, h, k, wall ? wall.style.cssText : colour].join('|');
  if (back && key === backKey) return back;
  const img = wall && pictureOf(wall);
  if (wall && !img) return null; // the picture's load draws it
  const paint = (c) => { if (wall) paintWallpaper(c, w, h, img, wall); else paintScene(c, w, h, colour); };
  const small = canvasOf(Math.max(8, Math.round(w / BLUR_STEP)), Math.max(8, Math.round(h / BLUR_STEP)));
  // the rim's copy, at two thirds of the size: bent and stretched, a sharper one shows its pixels
  const rim = canvasOf(Math.round(w * k / 1.5), Math.round(h * k / 1.5));
  try {
    const g = penOf(small), q = penOf(rim);
    paint(small);
    const soft = g.getImageData(0, 0, small.width, small.height);
    soften(soft, small.width, small.height, 1);
    g.putImageData(soft, 0, 0);
    await rest();
    paint(rim);
    const sharp = q.getImageData(0, 0, rim.width, rim.height);
    await rest();
    if (mine !== run || !pager) return null;
    back = { w, h, k, key, small, soft, sharp };
  } catch (e) { return null; } // no memory for it: the cards keep the plain glass
  backKey = key;
  return back;
}

// ---------- one card (Tier 2 2D Canvas fallback) ----------

/** How dark the glass over this part has to be: the tint that brings its brightest spot down to MAX_LIGHT. */
function tintFor(b, x, y, w, h) {
  const { soft } = b, kx = soft.width / b.w, ky = soft.height / b.h, d = soft.data;
  const x1 = Math.min(soft.width, Math.ceil((x + w) * kx)), y1 = Math.min(soft.height, Math.ceil((y + h) * ky));
  let top = -1, spot = 0;
  for (let j = Math.max(0, Math.floor(y * ky)); j < y1; j++) {
    for (let i = Math.max(0, Math.floor(x * kx)); i < x1; i++) {
      const p = (j * soft.width + i) * 4;
      const light = lightOf(d[p], d[p + 1], d[p + 2]);
      if (light > top) { top = light; spot = p; }
    }
  }
  // tried on that spot, as the tint is a colour of its own and not black
  for (let t = 0.05; t < 0.9; t += 0.01) {
    if (lightOf(...TINT.map((v, i) => Math.ceil(d[spot + i] * (1 - t) + v * t))) <= MAX_LIGHT) return t;
  }
  return 0.9;
}

const round = (g, x, y, w, h, r) => {
  g.beginPath(); g.moveTo(x + r, y);
  g.arcTo(x + w, y, x + w, y + h, r); g.arcTo(x + w, y + h, x, y + h, r); g.arcTo(x, y + h, x, y, r); g.arcTo(x, y, x + w, y, r);
  g.closePath();
};

/** Draws one card's glass, shadow and rim. Exported for the test. */
export async function drawCard(g, b, card, turn) {
  // ox, oy: where the page starts on the screen, as the picture behind it is the screen's (a docked page bar moves the pages)
  const { x, y, w, h, r, ox = 0, oy = 0, shadow = true, fill = 1 } = card, k = b.k, tint = tintFor(b, x + ox, y + oy, w, h);
  // the shadow it casts, the frosted middle and its tint
  g.setTransform(k, 0, 0, k, 0, 0);
  g.save();
  if (shadow) { g.shadowColor = 'rgba(0, 0, 0, .38)'; g.shadowBlur = 16 * k; g.shadowOffsetY = 5 * k; }
  g.fillStyle = '#0b101e'; round(g, x + 0.5, y + 0.5, w - 1, h - 1, r); g.fill();
  g.restore();
  if (fill < 1) { // seen through: nothing of the shadow's own shape may stay under the glass
    g.save(); g.globalCompositeOperation = 'destination-out'; round(g, x, y, w, h, r); g.fill(); g.restore();
  }
  g.save();
  round(g, x, y, w, h, r); g.clip();
  g.globalAlpha = fill;
  g.imageSmoothingQuality = 'high';
  g.drawImage(b.small, -ox, -oy, b.w, b.h);
  g.globalAlpha = 1; g.globalCompositeOperation = 'source-atop'; // the tint colours the picture and leaves its fill as it is
  g.fillStyle = `rgba(${TINT.join()}, ${tint})`; g.fillRect(x, y, w, h);
  g.restore();

  // the rim: refined Apple optical meniscus with smooth refraction and crisp dual-edge Fresnel specular catchlight
  const rim = Math.min(RIM, w * 0.3, h * 0.3), bend = BEND * rim / RIM;
  const pw = Math.ceil(w * k), ph = Math.ceil(h * k), out = g.createImageData(pw, ph), o = out.data;
  const { data: src, width: sw, height: sh } = b.sharp;
  const hx = w / 2, hy = h / 2, keep = 1 - tint;
  const fx = sw / b.w, fy = sh / b.h;
  // one channel of the picture at a place between its pixels
  const at = (px, py, channel) => {
    const u = Math.min(sw - 1.001, Math.max(0, px * fx - 0.5)), v = Math.min(sh - 1.001, Math.max(0, py * fy - 0.5));
    const iu = u | 0, iv = v | 0, du = u - iu, dv = v - iv, q = (iv * sw + iu) * 4 + channel, n = q + sw * 4;
    return (src[q] * (1 - du) + src[q + 4] * du) * (1 - dv) + (src[n] * (1 - du) + src[n + 4] * du) * dv;
  };
  const row = (j) => {
    const cy = (j + 0.5) / k - hy, inRow = Math.abs(cy) < hy - Math.max(rim, r);
    for (let i = 0; i < pw; i++) {
      const cx = (i + 0.5) / k - hx;
      if (inRow && Math.abs(cx) < hx - rim) { i = Math.max(i, Math.floor((hx + hx - rim) * k) - 1); if (i >= pw) break; continue; }
      // the distance to the edge of the rounded card, and the way out to it
      const qx = Math.abs(cx) - hx + r, qy = Math.abs(cy) - hy + r;
      let depth, nx, ny;
      if (qx > 0 && qy > 0) { const l = Math.sqrt(qx * qx + qy * qy); depth = r - l; nx = qx / l; ny = qy / l; }
      else if (qx > qy) { depth = r - qx; nx = 1; ny = 0; }
      else { depth = r - qy; nx = 0; ny = 1; }
      if (depth <= -0.5 / k || depth >= rim) continue;
      if (cx < 0) nx = -nx;
      if (cy < 0) ny = -ny;
      const t = Math.max(0, depth) / rim, curve = 1 - t;
      const push = bend * curve * curve * Math.sqrt(curve);
      const px = x + ox + hx + cx, py = y + oy + hy + cy;
      const red = at(px - nx * push * (1 - DISPERSION), py - ny * push * (1 - DISPERSION), 0);
      const mid = at(px - nx * push, py - ny * push, 1);
      const blu = at(px - nx * push * (1 + DISPERSION), py - ny * push * (1 + DISPERSION), 2);
      // crisp directional Fresnel catchlight on outer 0..2.2px + subtle inner meniscus sheen
      const facing = -(nx * 0.52 + ny * 0.854);
      const line = Math.max(0, 1 - Math.abs(depth - 0.85) / 1.05);
      const glow = curve * curve * curve * curve * curve;
      const light = line * (0.18 + 0.68 * (facing > 0 ? facing * facing : 0.56 * facing * facing)) + glow * 0.08 * Math.abs(facing);
      const add = 255 * light, p = (j * pw + i) * 4;
      o[p] = red * keep + TINT[0] * tint + add * 0.94;
      o[p + 1] = mid * keep + TINT[1] * tint + add * 0.97;
      o[p + 2] = blu * keep + TINT[2] * tint + add;
      const fade = t < 0.52 ? 1 : 1 - (t - 0.52) / 0.48;
      o[p + 3] = 255 * fade * Math.min(1, Math.max(0, depth * k + 0.5));
    }
  };
  for (let j = 0; j < ph; j++) { row(j); if (j % 8 === 7 && !(await turn())) return false; }
  const tile = canvasOf(pw, ph);
  tile.getContext('2d').putImageData(out, 0, 0);
  g.setTransform(1, 0, 0, 1, 0, 0);
  g.drawImage(tile, Math.round(x * k), Math.round(y * k));
  return true;
}

// ---------- the pages (Tier 2 fallback) ----------

function cardsOf(page) {
  // pixel shift moves the grid, and the canvas with it (theme-liquid-glass-lens.css): the places without it
  const grid = page.querySelector(':scope > .grid'), moved = grid ? getComputedStyle(grid).transform : 'none';
  const by = moved === 'none' ? { e: 0, f: 0 } : new DOMMatrix(moved);
  const o = page.getBoundingClientRect(), out = [], ox = pager.offsetLeft, oy = pager.offsetTop;
  for (const el of page.querySelectorAll(CARDS)) {
    const b = el.getBoundingClientRect();
    if (b.width < 24 || b.height < 24) continue;
    const s = getComputedStyle(el), fill = parseFloat(s.getPropertyValue('--tile-fill'));
    const r = Math.min(parseFloat(s.borderTopLeftRadius) || 0, b.width / 2, b.height / 2);
    out.push({ el, x: b.left - o.left - by.e, y: b.top - o.top - by.f, w: b.width, h: b.height, r: Math.max(1, r), ox, oy, shadow: el.dataset.widgetShadow !== 'false', fill: Number.isFinite(fill) ? Math.min(1, Math.max(0, fill)) : 1 });
  }
  return out;
}

function clear(page) {
  drawn.delete(page);
  page.classList.remove('lg-lens-on');
  const c = page.querySelector(':scope > .lg-lens');
  if (c) c.remove();
}

function clearAllCanvas() {
  for (const p of [...drawn.keys()]) clear(p);
  back = null;
  backKey = '';
}

/** The page on screen first, then the ones beside it; the rest give their canvases back. */
function near() {
  const pages = [...pager.children].filter((p) => p.classList.contains('page'));
  const down = document.body.classList.contains('pages-vertical');
  const w = (down ? pager.clientHeight : pager.clientWidth) || 1, x = down ? pager.scrollTop : pager.scrollLeft;
  const far = (p) => (p.classList.contains('sub-page') ? (p.classList.contains('sub-on') ? 0 : 9) : Math.abs((down ? p.offsetTop : p.offsetLeft) - x) / w);
  const keep = pages.filter((p) => far(p) < 1.5 && !p.classList.contains('later') && !p.querySelector(':scope > .page-bg'));
  for (const p of [...drawn.keys()]) if (!keep.includes(p)) clear(p);
  return keep.sort((a, b) => far(a) - far(b));
}

async function draw() {
  if (glEngine) return;
  const mine = ++run;
  const b = await backdrop(mine);
  if (mine !== run || !pager || glEngine) return;
  if (!b) { for (const p of [...drawn.keys()]) clear(p); return; }
  for (const page of near()) {
    const cards = cardsOf(page);
    const key = b.key + cards.map((c) => [c.x, c.y, c.w, c.h, c.r, c.ox, c.oy, +c.shadow, c.fill * 100].map((v) => Math.round(v * 2)).join()).join(';');
    if (drawn.get(page) === key) continue;
    const next = canvasOf(Math.round(b.w * b.k), Math.round(b.h * b.k)), g = next.getContext('2d');
    if (!g) return;
    next.className = 'lg-lens'; next.setAttribute('aria-hidden', 'true');
    let since = performance.now();
    // gives the panel a break when this turn is over; false when something changed meanwhile, and that run draws it
    const turn = async () => {
      if (performance.now() - since < BUDGET_MS) return true;
      await rest();
      since = performance.now();
      return mine === run && pager !== null && !glEngine;
    };
    for (const card of cards) if (!(await drawCard(g, b, card, turn)) || !(await turn())) return;
    if (shifting()) { plan(); return; } // it began while this was drawn
    const old = page.querySelector(':scope > .lg-lens');
    if (old) old.replaceWith(next); else page.prepend(next);
    drawn.set(page, key);
    page.classList.add('lg-lens-on');
  }
}

/** Whether a pixel shift is under way. A canvas put in now would start where the cards only arrive two seconds later. */
function shifting() {
  const grid = document.body.classList.contains('shifted-grid') && pager.querySelector(':scope > .page > .grid');
  if (!grid) return false;
  const now = getComputedStyle(grid).transform, at = now === 'none' ? { e: 0, f: 0 } : new DOMMatrix(now);
  const to = (name) => parseFloat(document.documentElement.style.getPropertyValue(name)) || 0;
  return Math.abs(at.e - to('--shift-x')) > 0.05 || Math.abs(at.f - to('--shift-y')) > 0.05;
}

// ---------- Tier 1 WebGL lifecycle & seamless fallback ----------

function armSlowRetry() {
  clearTimeout(glRetryTimer);
  glRetryTimer = 0;
  if (!pager || glFallbackReason !== 'slow-fps' || !glRetryAt) return;
  const wait = glRetryAt - Date.now();
  if (wait <= 0) {
    glRetryAt = 0;
    glFallbackReason = null;
    return;
  }
  glRetryTimer = setTimeout(() => {
    glRetryTimer = 0;
    if (!pager || glFallbackReason !== 'slow-fps') return;
    glRetryAt = 0;
    glFallbackReason = null;
    syncMode();
  }, wait);
}

function handleGlFallback(reason) {
  glFallbackReason = reason || 'fallback';
  glEngine = null;
  // Transient slow-fps spike (e.g. cold boot with 8 heavy widgets) recovers once after 30s cooldown
  // instead of permanently killing dynamic WebGL for the entire session.
  clearTimeout(glRetryTimer);
  glRetryTimer = 0;
  glRetryAt = 0;
  if (glFallbackReason === 'slow-fps' && glSlowRetries < 1) {
    glSlowRetries++;
    glRetryAt = Date.now() + 30000;
    armSlowRetry();
  }
  if (pager && usable()) {
    movedAt = 0; // draw Tier 2 immediately without waiting for scroll cooldown
    plan();
  }
}

function startWebGL() {
  if (glEngine || !canUseWebGL()) return Boolean(glEngine);
  clearAllCanvas();
  run++;
  glEngine = createLiquidGlassGL({
    pager,
    cardsSelector: GL_CARDS,
    paintWallpaper,
    paintScene,
    paintAlbumTint,
    getAlbumTintBg: activeAlbumTintBg,
    ambientColour,
    getWallpaperImage: pictureOf,
    onFallback: handleGlFallback,
  });
  return Boolean(glEngine);
}

function stopWebGL() {
  if (!glEngine) return;
  const eng = glEngine;
  glEngine = null;
  eng.dispose();
}

function syncMode() {
  if (!pager) return;
  watch();
  if (!usableForWebGL()) {
    run++;
    if (glEngine) stopWebGL();
    clearAllCanvas();
    return;
  }

  // Reduced motion dynamically steps down from WebGL to crisp static Tier 2 Canvas (and can restore when turned off)
  if (wantsReducedMotion()) {
    if (glEngine) stopWebGL();
    if (!usable()) { run++; clearAllCanvas(); return; }
    if (shifting()) { run++; plan(); } else draw();
    return;
  }

  if (canUseWebGL()) {
    if (glEngine) {
      glEngine.sync();
      return;
    }
    if (startWebGL()) return;
  }

  // Tier 2 static 2D Canvas fallback
  if (glEngine) stopWebGL();
  if (!usable()) {
    run++;
    clearAllCanvas();
    return;
  }
  if (shifting()) { run++; plan(); } else draw();
}

/** Draws what changed once nothing has moved for a moment. main.js calls it when it moves or adds cards. */
export function plan() {
  if (!pager) return;
  clearTimeout(timer);
  // In Tier 1 WebGL mode we still debounce DOM mutations slightly (40ms) so external class inspection isn't fought
  // synchronously, and skip the 200ms scroll wait because WebGL tracks scroll natively at 60fps.
  const delay = glEngine ? 40 : 60;
  timer = setTimeout(() => {
    if (!pager) return;
    if (!glEngine && performance.now() - movedAt < 200) { plan(); return; }
    syncMode();
  }, delay);
}

const onScroll = () => {
  if (glEngine) return; // Tier 1 tracks scroll directly via its passive rAF listener
  movedAt = performance.now();
  run++;
  plan();
};

/** Snapshot of only the root/body/wallpaper/album-tint state that affects Liquid Glass (ignores unrelated toasts/widgets). */
function envKey() {
  const de = document.documentElement, b = document.body.classList;
  const wall = document.getElementById('wallpaper');
  const albumBg = b.contains('album-tint-on') ? activeAlbumTintBg() : '';
  return [
    de.classList.contains('safe-gfx') ? 1 : 0,
    de.getAttribute('data-theme') || '',
    de.style.getPropertyValue('--ambient'),
    de.style.getPropertyValue('--shift-x'),
    de.style.getPropertyValue('--shift-y'),
    b.contains('e-ink') ? 1 : 0,
    b.contains('album-tint-on') ? 1 : 0,
    b.contains('card-edit') ? 1 : 0,
    b.contains('no-shadows') ? 1 : 0,
    b.contains('has-wallpaper') ? 1 : 0,
    b.contains('pages-vertical') ? 1 : 0,
    b.contains('pagebar-docked') ? 1 : 0,
    b.contains('pagebar-left') ? 1 : 0,
    b.contains('pagebar-right') ? 1 : 0,
    b.contains('shifted-grid') ? 1 : 0,
    b.contains('night') ? 1 : 0,
    b.contains('night-on') ? 1 : 0,
    wall ? wall.style.cssText : '',
    albumBg,
  ].join('|');
}

/** Follows the pages there are now: their turn to be drawn, a sub page opening, cards that change size or go away. */
function watch() {
  const wall = document.getElementById('wallpaper');
  if (wall && wall !== wallWatched) rootWatch.observe(wall, { attributes: true, attributeFilter: ['style'] });
  wallWatched = wall;
  const album = document.querySelector('body > .album-tint');
  if (album && album !== albumWatched) {
    rootWatch.observe(album, { subtree: true, attributes: true, attributeFilter: ['class', 'style'] });
  }
  albumWatched = album;
  // Observe eligible glass cards (including inner .q-card, .key, .proc) for size changes
  if (sizeWatch) {
    for (const el of pager.querySelectorAll(glEngine ? GL_CARDS : CARDS)) {
      if (!sized.has(el)) { sized.add(el); sizeWatch.observe(el); }
    }
  }
  // Observe inner-card containers (.w-quotas, .w-processes, .w-shortcuts, .w-button) so dynamic .q-card/.proc/.key updates refresh VBO
  if (innerWatch) {
    for (const box of pager.querySelectorAll(INNER_CONTAINERS)) {
      if (!watchedContainers.has(box)) {
        watchedContainers.add(box);
        innerWatch.observe(box, { childList: true, subtree: true });
      }
    }
  }
  for (const page of pager.children) {
    if (!page.classList.contains('page') || page.lgWatched) continue;
    page.lgWatched = true;
    pageWatch.observe(page, { attributes: true, attributeFilter: ['class', 'style'], attributeOldValue: true });
  }
}

/** Whether the theme's lens is switched on, also before it has drawn anything. */
export const lensOn = () => pager !== null;

export function setLiquidGlassLens(on) {
  if (on === (pager !== null)) { if (on) plan(); return; }
  if (on) {
    pager = document.getElementById('pager');
    if (!pager) return;
    lastEnvKey = envKey();
    pageWatch = new MutationObserver((list) => {
      // Ignore #lgGl attaching/re-ordering itself inside #pager and ignore our own class toggles when synced
      if (glEngine) {
        const relevant = list.some((m) => {
          if (m.type === 'childList') {
            const touched = [...m.addedNodes, ...m.removedNodes];
            return touched.some((n) => n.id !== 'lgGl');
          }
          if (m.attributeName === 'style') return m.target.classList.contains('page');
          const hadLater = (m.oldValue || '').split(/\s+/).includes('later');
          return m.target === pager || m.target.classList.contains('sub-page') || m.target.classList.contains('later') || hadLater;
        });
        if (relevant) plan();
        return;
      }
      if (list.some((m) => m.type === 'childList' || (m.target.classList.contains('page') && drawn.has(m.target) !== m.target.classList.contains('lg-lens-on')) || !drawn.has(m.target) || m.target.classList.contains('sub-page'))) plan();
    });
    pageWatch.observe(pager, { childList: true, attributes: true, attributeFilter: ['class'] });
    sizeWatch = window.ResizeObserver ? new ResizeObserver((entries) => {
      let changed = false;
      for (const entry of entries) {
        const w = Math.round(entry.contentRect.width * 2);
        const h = Math.round(entry.contentRect.height * 2);
        const k = w + 'x' + h;
        if (cardSizes.get(entry.target) !== k) {
          cardSizes.set(entry.target, k);
          changed = true;
        }
      }
      if (changed) plan();
    }) : null;
    rootWatch = new MutationObserver(() => {
      const next = envKey();
      if (next === lastEnvKey) return;
      lastEnvKey = next;
      plan();
    });
    innerWatch = new MutationObserver((list) => {
      // Only replan when quota/process/shortcut card elements are actually added or removed (ignore text/progress ticks!)
      for (const m of list) {
        for (const n of m.addedNodes) {
          if (n.nodeType === 1 && (n.matches('.q-card, .proc, .key, .q-grid, .p-grid, .deck-grid') || n.querySelector('.q-card, .proc, .key'))) { plan(); return; }
        }
        for (const n of m.removedNodes) {
          if (n.nodeType === 1 && (n.matches('.q-card, .proc, .key, .q-grid, .p-grid, .deck-grid') || n.querySelector('.q-card, .proc, .key'))) { plan(); return; }
        }
      }
    });
    rootWatch.observe(document.documentElement, { attributes: true, attributeFilter: ['class', 'style'] });
    rootWatch.observe(document.body, { attributes: true, attributeFilter: ['class'], childList: true });
    pager.addEventListener('scroll', onScroll, { passive: true });
    window.addEventListener('resize', plan);
    if (clearQuery) {
      if (clearQuery.addEventListener) clearQuery.addEventListener('change', plan);
      else if (clearQuery.addListener) clearQuery.addListener(plan);
    }
    if (motionQuery) {
      if (motionQuery.addEventListener) motionQuery.addEventListener('change', plan);
      else if (motionQuery.addListener) motionQuery.addListener(plan);
    }
    // Re-arm any pending slow-fps recovery whose cooldown survived a theme switch, then start Tier 1 WebGL immediately
    armSlowRetry();
    watch();
    if (canUseWebGL()) {
      startWebGL();
    } else {
      plan();
    }
    return;
  }
  clearTimeout(timer);
  clearTimeout(glRetryTimer);
  glRetryTimer = 0;
  run++;
  stopWebGL();
  pager.removeEventListener('scroll', onScroll);
  window.removeEventListener('resize', plan);
  if (clearQuery) {
    if (clearQuery.removeEventListener) clearQuery.removeEventListener('change', plan);
    else if (clearQuery.removeListener) clearQuery.removeListener(plan);
  }
  if (motionQuery) {
    if (motionQuery.removeEventListener) motionQuery.removeEventListener('change', plan);
    else if (motionQuery.removeListener) motionQuery.removeListener(plan);
  }
  pageWatch.disconnect(); rootWatch.disconnect();
  if (innerWatch) innerWatch.disconnect();
  if (sizeWatch) sizeWatch.disconnect();
  sized = new WeakSet();
  watchedContainers = new WeakSet();
  clearAllCanvas();
  for (const p of pager.children) {
    p.classList.remove('lg-lens-on');
    p.lgWatched = false;
  }
  document.body.classList.remove('lg-gl-on');
  pager = back = pageWatch = sizeWatch = rootWatch = innerWatch = null;
  backKey = '';
  lastEnvKey = '';
  picture = wallWatched = albumWatched = null;
}

// Debug / verification hook for live device profiling and automated fallback tests
window.__pbLiquidGlass = {
  get mode() {
    if (!pager) return 'off';
    if (glEngine) return 'webgl';
    if (!usable()) return 'css';
    return 'canvas';
  },
  get fallbackReason() {
    if (wantsReducedMotion() && !glFallbackReason) return 'reduced-motion';
    if (window.__pbLiquidGlassForceCanvas && !glFallbackReason) return 'forced-canvas';
    return glFallbackReason;
  },
  get renderer() { return glEngine ? glEngine.stats().renderer : null; },
  get lowEnd() { return glEngine ? glEngine.stats().lowEnd : null; },
  get compositorLocked() { return glEngine ? glEngine.stats().compositorLocked : false; },
  get stampCount() { return glEngine ? glEngine.stats().stampCount : 0; },
  get backdropKind() { return glEngine ? glEngine.stats().backdropKind : null; },
  get dpr() { return glEngine ? glEngine.stats().dpr : scaleFor(); },
  get fps() { return glEngine ? glEngine.stats().fps : 0; },
  get activeFrames() { return glEngine ? glEngine.stats().activeFrames : 0; },
  get cardCount() { return glEngine ? glEngine.stats().cardCount : 0; },
  get rafActive() { return glEngine ? glEngine.stats().rafActive : false; },
  forceFallback(reason = 'manual') {
    clearTimeout(glRetryTimer);
    glRetryTimer = 0;
    glRetryAt = 0;
    glFallbackReason = String(reason || 'manual');
    if (glEngine) stopWebGL();
    if (pager && usable()) {
      movedAt = 0;
      syncMode();
    }
    return this.mode;
  },
  restoreWebGL() {
    clearTimeout(glRetryTimer);
    glRetryTimer = 0;
    glRetryAt = 0;
    glFallbackReason = null;
    glSlowRetries = 0;
    if (window.__pbLiquidGlassForceCanvas) delete window.__pbLiquidGlassForceCanvas;
    if (pager) syncMode();
    return this.mode;
  },
};
