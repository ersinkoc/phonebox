/* Full-featured PWA Lyrics Pic / Card Studio: pick song lines, style with studio backgrounds, and export in Vertical, Horizontal, or Square sizes. */
import { API, api, h, haptic, icon, media, mediaPosMs } from '../main.js';

import { parseLrc, lyricAt, addWordTimes, parsePlayerOffsets, offsetFor } from './lyric-timing.js';
import { hasWords, instrumentalGap, breakContext } from './lyric-breaks.js';

const ORIENTATIONS = {
  vertical: {
    label: 'Vertical',
    presets: [
      { id: 'story-hd', name: 'Story / Reels', ratio: '9:16', w: 1080, h: 1920 },
      { id: 'post-45', name: 'Portrait Post', ratio: '4:5', w: 1080, h: 1350 },
      { id: 'wallpaper', name: 'Phone Wallpaper', ratio: '9:19.5', w: 1170, h: 2532 },
      { id: 'poster-23', name: 'Poster', ratio: '2:3', w: 1200, h: 1800 },
      { id: 'story-4k', name: 'Story 4K', ratio: '9:16', w: 2160, h: 3840 },
    ],
  },
  horizontal: {
    label: 'Horizontal',
    presets: [
      { id: 'fhd-169', name: 'Full HD', ratio: '16:9', w: 1920, h: 1080 },
      { id: 'uhd-4k', name: '4K UHD', ratio: '16:9', w: 3840, h: 2160 },
      { id: 'wide-219', name: 'Ultrawide', ratio: '21:9', w: 2560, h: 1080 },
      { id: 'photo-32', name: 'Landscape', ratio: '3:2', w: 1800, h: 1200 },
      { id: 'banner-31', name: 'Header Banner', ratio: '3:1', w: 1500, h: 500 },
    ],
  },
  square: {
    label: 'Square',
    presets: [
      { id: 'sq-hd', name: 'Square HD', ratio: '1:1', w: 1080, h: 1080 },
      { id: 'sq-2k', name: 'Square 2K', ratio: '1:1', w: 2048, h: 2048 },
    ],
  },
};

const LAYOUTS = [
  { id: 'poster', name: 'Poster', sub: 'Full bleed' },
  { id: 'glass', name: 'Glass Card', sub: 'Frosted box' },
  { id: 'spotify', name: 'Share Card', sub: 'Color card' },
  { id: 'vinyl', name: 'Vinyl', sub: 'Cover showcase' },
  { id: 'editorial', name: 'Editorial', sub: 'Magazine frame' },
];

const BG_MODES = [
  { id: 'video', name: 'Canvas still' },
  { id: 'ambient', name: 'Cover Blur' },
  { id: 'cover', name: 'Cover Art' },
  { id: 'collage', name: '3-Photo' },
  { id: 'gradient', name: 'Adaptive' },
  { id: 'solid', name: 'Color / Grad' },
  { id: 'custom', name: 'My Photo' },
];

const FONTS = [
  { id: 'display', name: 'Display', family: 'Impact, "Arial Black", sans-serif', weight: '900' },
  { id: 'hand', name: 'Hand', family: '"Segoe Script", "Bradley Hand", cursive', weight: '600' },
  { id: 'condensed', name: 'Condensed', family: '"Arial Narrow", "Roboto Condensed", sans-serif', weight: '800' },
  { id: 'modern', name: 'Modern', family: 'Manrope, "Segoe UI", system-ui, sans-serif', weight: '800', upper: false, tracking: -0.02 },
  { id: 'editorial', name: 'Serif', family: 'Georgia, "Times New Roman", serif', weight: '700', upper: false, tracking: 0 },
  { id: 'brat', name: 'Brat', family: '"Arial Narrow", "Helvetica Neue", Arial, sans-serif', weight: '900', upper: true, tracking: -0.04 },
  { id: 'rounded', name: 'Rounded', family: '"SF Pro Rounded", Nunito, "Trebuchet MS", system-ui, sans-serif', weight: '800', upper: false, tracking: -0.01 },
  { id: 'mono', name: 'Mono', family: '"Cascadia Mono", Consolas, Menlo, monospace', weight: '700', upper: false, tracking: 0 },
];

const TEXT_SWATCHES = ['#ffffff', '#f5efe6', '#a5ead7', '#8ace00', '#fda4af', '#fde047', '#09090b'];
const WORD_SWATCHES = ['#ffffff', '#a5ead7', '#fde047', '#fda4af', '#8ace00', '#93c5fd', '#f97316'];

function contrastTextFor(color) {
  const s = String(color || '').trim();
  let r = 255, g = 255, b = 255;
  if (/^#[0-9a-f]{6}$/i.test(s)) {
    r = parseInt(s.slice(1, 3), 16);
    g = parseInt(s.slice(3, 5), 16);
    b = parseInt(s.slice(5, 7), 16);
  } else {
    const m = /^rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$/i.exec(s);
    if (m) { r = +m[1]; g = +m[2]; b = +m[3]; }
  }
  const lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
  return lum > 0.58 ? '#09090b' : '#ffffff';
}

function fontForToken(px, fontSpec, ws) {
  const style = ws?.italic ? 'italic ' : '';
  const weight = ws?.bold ? '900' : fontSpec.weight;
  return `${style}${weight} ${px}px ${fontSpec.family}`;
}

function isRtlText(text) {
  return /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]/.test(String(text || ''));
}

function artUrlFor(m) {
  if (!m?.hasArt && !m?.artRev && !m?.title) return '';
  const tag = encodeURIComponent(String(m.artRev || `${m.app || ''}:${m.title || ''}:${m.artist || ''}`));
  return `${API}/art?t=${tag}`;
}

function loadImage(src) {
  return new Promise((resolve) => {
    if (!src) { resolve(null); return; }
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = () => resolve(img);
    img.onerror = () => resolve(null);
    img.src = src;
  });
}

function extractPalette(img) {
  const fallback = ['#1e293b', '#3b2667', '#0f172a'];
  if (!img || !img.naturalWidth) return fallback;
  try {
    const c = document.createElement('canvas');
    c.width = 24; c.height = 24;
    const g = c.getContext('2d', { willReadFrequently: true });
    g.drawImage(img, 0, 0, 24, 24);
    const data = g.getImageData(0, 0, 24, 24).data;
    const buckets = [];
    for (let i = 0; i < data.length; i += 16) {
      const r = data[i], gr = data[i + 1], b = data[i + 2];
      const max = Math.max(r, gr, b), min = Math.min(r, gr, b);
      const sat = max === 0 ? 0 : (max - min) / max;
      const lum = (0.299 * r + 0.587 * gr + 0.114 * b) / 255;
      buckets.push({ r, g: gr, b, score: sat * 1.4 + (lum > 0.16 && lum < 0.78 ? 0.8 : 0.15) });
    }
    buckets.sort((a, b) => b.score - a.score);
    const picked = [];
    for (const p of buckets) {
      if (picked.every((q) => Math.hypot(p.r - q.r, p.g - q.g, p.b - q.b) > 55)) {
        picked.push(p);
        if (picked.length === 3) break;
      }
    }
    while (picked.length < 3) picked.push(buckets[picked.length] || { r: 24, g: 30, b: 48 });
    return picked.map((p) => `rgb(${p.r},${p.g},${p.b})`);
  } catch (_) {
    return fallback;
  }
}

function roundRectPath(ctx, x, y, w, h, r) {
  const rad = Math.max(0, Math.min(r, w / 2, h / 2));
  ctx.beginPath();
  ctx.moveTo(x + rad, y);
  ctx.arcTo(x + w, y, x + w, y + h, rad);
  ctx.arcTo(x + w, y + h, x, y + h, rad);
  ctx.arcTo(x, y + h, x, y, rad);
  ctx.arcTo(x, y, x + w, y, rad);
  ctx.closePath();
}

function drawCoverImage(ctx, img, x, y, w, h, zoom = 1) {
  const width = img?.naturalWidth || img?.width, height = img?.naturalHeight || img?.height;
  if (!width || !height) return;
  const ir = width / height;
  const tr = w / h;
  let dw = w, dh = h;
  if (ir > tr) { dh = h * zoom; dw = dh * ir; }
  else { dw = w * zoom; dh = dw / ir; }
  const dx = x + (w - dw) / 2;
  const dy = y + (h - dh) / 2;
  ctx.drawImage(img, dx, dy, dw, dh);
}

function wrapParagraph(ctx, text, maxW) {
  const clean = String(text || '').trim();
  if (!clean) return [''];
  const words = clean.split(/\s+/);
  const lines = [];
  let cur = '';
  for (const word of words) {
    const test = cur ? cur + ' ' + word : word;
    if (ctx.measureText(test).width <= maxW || !cur) {
      cur = test;
    } else {
      lines.push(cur);
      cur = word;
    }
  }
  if (cur) lines.push(cur);
  // Hard-wrap any single overlong token
  const finalLines = [];
  for (const ln of lines) {
    if (ctx.measureText(ln).width <= maxW) { finalLines.push(ln); continue; }
    let chunk = '';
    for (const ch of Array.from(ln)) {
      if (ctx.measureText(chunk + ch).width > maxW && chunk) { finalLines.push(chunk); chunk = ch; }
      else chunk += ch;
    }
    if (chunk) finalLines.push(chunk);
  }
  return finalLines;
}

let grainTile = null;
function getGrainTile() {
  if (grainTile) return grainTile;
  const c = document.createElement('canvas');
  c.width = 128; c.height = 128;
  const g = c.getContext('2d');
  const img = g.createImageData(128, 128);
  for (let i = 0; i < img.data.length; i += 4) {
    const v = (Math.random() * 255) | 0;
    img.data[i] = v; img.data[i + 1] = v; img.data[i + 2] = v; img.data[i + 3] = 28;
  }
  g.putImageData(img, 0, 0);
  return (grainTile = c);
}

// Render a still of the selected motion inside the layout's actual text bounds.
function drawBreak(ctx, st, font, x, y, w, h) {
  const { waveStyle, waveColor, waveSize, textStyle } = st;
  const [before, after] = st.rest;
  const cx = x + w / 2, cy = y + h / 2;
  const size = waveSize / 100;
  const width = Math.min(w * (['cinema', 'focus', 'vinyl'].includes(textStyle) ? .32 : .52), h * 1.1) * size;
  const height = h * .19 * size;
  ctx.save();
  ctx.beginPath(); ctx.rect(x, y, w, h); ctx.clip();
  ctx.fillStyle = ctx.strokeStyle = waveColor;
  if (waveStyle === 'orbit') {
    const radius = Math.min(width * .32, height / 2);
    ctx.lineWidth = Math.max(1, radius * .035);
    for (const r of [1, .74, .48]) {
      ctx.beginPath(); ctx.arc(cx, cy, radius * r, 0, Math.PI * 2); ctx.stroke();
    }
  } else {
    for (let i = 0; i < 31; i++) {
      const amp = .22 + .78 * Math.sin(Math.PI * i / 30);
      const phase = waveStyle === 'equalizer' ? Math.abs(i - 15) * .71 : i * .49;
      const px = cx + (i - 15) * width / 32;
      const t = Math.max(.6, width * .0175);
      if (waveStyle === 'dots') {
        ctx.beginPath(); ctx.arc(px, cy + Math.sin(phase) * amp * t * 2, t / 2, 0, Math.PI * 2); ctx.fill();
      } else {
        const ripple = waveStyle === 'ripple';
        const dy = ripple ? Math.sin(phase) * height * .23 : 0;
        const length = height * (ripple ? .18 : amp * (.62 + .36 * Math.cos(phase)));
        ctx.fillRect(px - t / 2, cy + dy - length / 2, t, length);
      }
    }
  }
  ctx.textAlign = st.align;
  ctx.textBaseline = 'middle';
  ctx.shadowColor = '#0008'; ctx.shadowBlur = ctx.getTransform().a * h * .012;
  const tx = st.align === 'left' ? x : st.align === 'right' ? x + w : cx;
  [before, after].forEach((line, i) => {
    if (!line || (!i && ['focus','flash'].includes(textStyle))) return;
    ctx.direction = isRtlText(line) ? 'rtl' : 'ltr';
    ctx.fillStyle = i && ['karaoke','sing','thread'].includes(textStyle) ? st.accentColor : st.textColor;
    ctx.globalAlpha = i ? .96 : .52;
    const text = cardCase(line, st, font);
    const px = Math.min(w * .055, h * .075) * st.fontSize / 100;
    ctx.font = font.weight + ' ' + px + 'px ' + font.family;
    const rows = wrapParagraph(ctx, text, w);
    const shown = rows.length > 2 ? [rows[0], rows.slice(1).join(' ')] : rows;
    shown.forEach((row, j) => ctx.fillText(row, tx, cy + (i ? 1 : -1) * h * .24 + (j - (shown.length - 1) / 2) * px * 1.18, w));
  });
  ctx.restore();
}

function cardCase(text, st, font) {
  if (st.textCase === 'lower') return text.toLowerCase();
  return font.upper || st.textCase === 'upper' ? text.toUpperCase() : text;
}

// Fixed positions keep these still versions of the stage effects reproducible at any size.
function drawOverlay(ctx, fx, accent, w, h) {
  if (!fx || fx === 'none' || fx === 'grain') return;
  const unit = Math.min(w, h);
  ctx.save();
  ctx.strokeStyle = accent;
  ctx.lineWidth = unit / 750;
  ctx.globalAlpha = .22;
  if (fx === 'grid' || fx === 'vhs') {
    const step = unit / (fx === 'grid' ? 14 : 110);
    ctx.beginPath();
    for (let y = 0; y < h; y += step) { ctx.moveTo(0, y); ctx.lineTo(w, y); }
    if (fx === 'grid') for (let x = 0; x < w; x += step) { ctx.moveTo(x, 0); ctx.lineTo(x, h); }
    ctx.stroke();
  } else if (fx === 'rain' || fx === 'sparkle') {
    ctx.globalAlpha = .5;
    ctx.beginPath();
    for (let i = 1; i <= 130; i++) {
      const x = w * ((i * .618034) % 1), y = h * ((i * .414214) % 1);
      const r = unit * (.002 + (i % 5) * .001);
      ctx.moveTo(x, y);
      if (fx === 'rain') ctx.lineTo(x - r, y + r * 6);
      else {
        ctx.moveTo(x - r, y); ctx.lineTo(x + r, y);
        ctx.moveTo(x, y - r); ctx.lineTo(x, y + r);
      }
    }
    ctx.stroke();
  } else {
    const vignette = fx === 'vignette';
    const g = vignette ? ctx.createRadialGradient(w/2,h/2,0,w/2,h/2,Math.hypot(w,h)/2)
      : ctx.createLinearGradient(0,h,w,0);
    ctx.globalAlpha = vignette ? .85 : .38;
    g.addColorStop(0, vignette ? 'transparent' : accent);
    g.addColorStop(.45, 'transparent');
    g.addColorStop(1, vignette ? '#000' : fx === 'aurora' ? '#42ffd7' : '#bb72ff');
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, w, h);
  }
  ctx.restore();
}

function renderLyricsCard(canvas, st, assets, size) {
  // Lay out both views in export pixels so preview wrapping matches the file.
  const W = size.w, H = size.h;
  const scale = canvas.width / W;
  const ctx = canvas.getContext('2d');
  const minDim = Math.min(W, H);
  const isWide = W > H * 1.18;
  const isUltraWide = W > H * 2.1;
  const fontSpec = FONTS.find((f) => f.id === st.font) || FONTS[0];
  const palette = assets.palette || ['#1e293b', '#3b2667', '#0f172a'];
  const still = st.bgMode === 'video' && assets.still;
  const bgImg = still || (st.bgMode === 'custom' && assets.customImg ? assets.customImg : assets.coverImg);

  ctx.save();
  ctx.scale(scale, canvas.height / H);
  ctx.clearRect(0, 0, W, H);
  ctx.fillStyle = '#070709';
  ctx.fillRect(0, 0, W, H);

  // 1. Background Layer
  const zoom = Math.max(1, (st.zoom || 100) / 100);
  const blurPx = Math.round(((st.blur ?? 0) / 1080) * minDim);

  if (still && st.collageLayout === 'triptych') {
    for (let i = 0; i < 3; i++) {
      ctx.save();
      ctx.beginPath();
      ctx.rect(i * W / 3, 0, W / 3, H);
      ctx.clip();
      drawCoverImage(ctx, still, i * W / 3, 0, W / 3, H, zoom);
      ctx.restore();
    }
  } else if (st.bgMode === 'solid') {
    const grad = st.backdrop === 'spotlight' || st.backdrop === 'mesh'
      ? ctx.createRadialGradient(W * .32, H * .24, 0, W * .32, H * .24, Math.max(W,H) * .88)
      : ctx.createLinearGradient(0, 0, W, H);
    grad.addColorStop(0, st.bgColor1);
    grad.addColorStop(1, st.bgColor2);
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, W, H);
  } else if (st.bgMode === 'gradient' || (!bgImg && st.bgMode !== 'collage')) {
    const base = ctx.createLinearGradient(0, 0, W, H);
    base.addColorStop(0, palette[0]);
    base.addColorStop(0.55, palette[1]);
    base.addColorStop(1, palette[2]);
    ctx.fillStyle = base;
    ctx.fillRect(0, 0, W, H);
    const r1 = ctx.createRadialGradient(W * 0.2, H * 0.22, 0, W * 0.2, H * 0.22, Math.max(W, H) * 0.72);
    r1.addColorStop(0, palette[0]);
    r1.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.globalAlpha = 0.65;
    ctx.fillStyle = r1;
    ctx.fillRect(0, 0, W, H);
    const r2 = ctx.createRadialGradient(W * 0.85, H * 0.82, 0, W * 0.85, H * 0.82, Math.max(W, H) * 0.65);
    r2.addColorStop(0, palette[1]);
    r2.addColorStop(1, 'rgba(0,0,0,0)');
    ctx.fillStyle = r2;
    ctx.fillRect(0, 0, W, H);
    ctx.globalAlpha = 1;
  } else if (st.bgMode === 'collage') {
    const photos = [0, 1, 2].map((i) => assets.studioImgs[i] || assets.coverImg).filter(Boolean);
    if (st.collageLayout === 'triptych') {
      const panelW = W / 3;
      for (let i = 0; i < 3; i++) {
        const im = photos[i % Math.max(1, photos.length)];
        const px = Math.floor(i * panelW);
        const pw = i === 2 ? W - px : Math.ceil(panelW);
        if (im) {
          ctx.save();
          ctx.beginPath();
          ctx.rect(px, 0, pw, H);
          ctx.clip();
          if (blurPx > 0) ctx.filter = `blur(${scale * (Math.round(blurPx * 0.45))}px) saturate(1.12)`;
          drawCoverImage(ctx, im, px, 0, pw, H, zoom);
          ctx.restore();
        }
        if (i > 0) {
          ctx.save();
          ctx.fillStyle = 'rgba(255,255,255,0.16)';
          ctx.fillRect(px, 0, Math.max(1, Math.round(minDim * 0.0018)), H);
          ctx.restore();
        }
      }
    } else {
      if (photos[0]) {
        ctx.save();
        ctx.filter = `blur(${scale * (Math.max(18, Math.round(minDim * 0.045)))}px) saturate(1.3) brightness(0.58)`;
        drawCoverImage(ctx, photos[0], -W * 0.1, -H * 0.1, W * 1.2, H * 1.2, 1.15);
        ctx.restore();
      }
      const specs = isWide
        ? [
            { x: W * 0.04, y: H * 0.08, s: minDim * 0.62, rot: -0.1 },
            { x: W * 0.62, y: H * 0.12, s: minDim * 0.56, rot: 0.11 },
            { x: W * 0.34, y: H * 0.42, s: minDim * 0.52, rot: -0.05 },
          ]
        : [
            { x: W * 0.05, y: H * 0.06, s: minDim * 0.54, rot: -0.11 },
            { x: W * 0.48, y: H * 0.24, s: minDim * 0.52, rot: 0.1 },
            { x: W * 0.14, y: H * 0.56, s: minDim * 0.5, rot: -0.06 },
          ];
      specs.forEach((sp, i) => {
        const im = photos[i % Math.max(1, photos.length)];
        if (!im) return;
        ctx.save();
        ctx.translate(sp.x + sp.s / 2, sp.y + sp.s / 2);
        ctx.rotate(sp.rot);
        ctx.shadowColor = 'rgba(0,0,0,0.65)';
        ctx.shadowBlur = scale * (minDim * 0.05);
        ctx.shadowOffsetY = scale * (minDim * 0.018);
        roundRectPath(ctx, -sp.s / 2, -sp.s / 2, sp.s, sp.s, sp.s * 0.08);
        ctx.fillStyle = '#000';
        ctx.fill();
        ctx.shadowColor = 'transparent';
        ctx.clip();
        drawCoverImage(ctx, im, -sp.s / 2, -sp.s / 2, sp.s, sp.s, Math.max(1.02, zoom));
        ctx.strokeStyle = 'rgba(255,255,255,0.18)';
        ctx.lineWidth = Math.max(2, minDim * 0.003);
        ctx.stroke();
        ctx.restore();
      });
    }
  } else if (bgImg) {
    ctx.save();
    if (blurPx > 0 || st.bgMode === 'ambient') {
      const sat = st.bgMode === 'ambient' ? 1.32 : 1.08;
      ctx.filter = `blur(${scale * (blurPx)}px) saturate(${sat})`;
    }
    const pad = blurPx * 2.2;
    drawCoverImage(ctx, bgImg, -pad, -pad, W + pad * 2, H + pad * 2, zoom);
    ctx.restore();
  }

  // Dim + subtle radial vignette
  const dimAlpha = Math.max(0, Math.min(0.88, (st.dim ?? 38) / 100));
  if (dimAlpha > 0) {
    const vig = ctx.createRadialGradient(W * 0.5, H * 0.48, minDim * 0.12, W * 0.5, H * 0.5, Math.max(W, H) * 0.78);
    vig.addColorStop(0, `rgba(0,0,0,${(dimAlpha * 0.68).toFixed(3)})`);
    vig.addColorStop(1, `rgba(0,0,0,${Math.min(0.94, dimAlpha + 0.22).toFixed(3)})`);
    ctx.fillStyle = vig;
    ctx.fillRect(0, 0, W, H);
  }

  drawOverlay(ctx, st.fx, st.accentColor, W, H);

  // Optional film grain
  if ((st.grain || 0) > 0) {
    ctx.save();
    ctx.globalAlpha = (st.grain / 100) * 0.9;
    const pat = ctx.createPattern(getGrainTile(), 'repeat');
    if (pat) {
      ctx.fillStyle = pat;
      ctx.fillRect(0, 0, W, H);
    }
    ctx.restore();
  }

  // 2. Prepare Lyrics & Metadata
  const rawLines = (st.linesText || '')
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean);
  const displayLines = rawLines.length ? rawLines : ['Pick lines from your song', 'to design a lyrics pic'];
  const titleText = (st.customTitle || assets.track?.title || 'Song Title').trim();
  const artistText = (st.customArtist || assets.track?.artist || 'Artist').trim();
  const showMeta = st.showMeta !== false;
  const showArt = st.showArt !== false && !!assets.coverImg;
  const align = st.align || 'left';
  const textColor = st.textColor || '#ffffff';
  const accentColor = st.accentColor || palette[0] || '#a5ead7';

  // Helper to draw wrapped lyric lines (with per-word styling & highlight pills) inside (bx, by, bw, bh)
  const drawLyricsBlock = (bx, by, bw, bh, opts = {}) => {
    if (st.rest && st.waveStyle !== 'off') return drawBreak(ctx, st, fontSpec, bx, by, bw, bh);
    const scaleFactor = (st.fontSize || 100) / 100;
    const lineHeightMult = st.lineHeight || 1.28;
    const basePx = Math.round(
      minDim * (isUltraWide ? 0.088 : isWide ? 0.066 : 0.076) * scaleFactor * (opts.sizeMult || 1)
    );
    const maxPx = Math.max(1, Math.min(Math.round(minDim * 0.14), basePx));
    const minPx = Math.max(1, Math.round(minDim * 0.012));
    const wordStyles = st.wordStyles || {};

    let chosenPx = maxPx;
    let wrapped = [];
    for (let px = maxPx; px >= minPx; px -= Math.max(1, Math.round(px * 0.06))) {
      const baseFont = `${fontSpec.weight} ${px}px ${fontSpec.family}`;
      ctx.font = baseFont;
      const spaceW = ctx.measureText(' ').width;
      const pillPadX = Math.round(px * 0.22);
      const out = [];

      displayLines.forEach((p, lineIdx) => {
        const words = String(p || '').trim().split(/\s+/).filter(Boolean);
        const rtlLine = isRtlText(p);
        let curTokens = [];
        let curW = 0;
        let lineStyled = false;

        const flushLine = () => {
          if (!curTokens.length) return;
          out.push({
            tokens: curTokens,
            lineIdx, width: curW,
            rtl: rtlLine,
            styled: lineStyled,
            plainText: curTokens.map((tk) => tk.text).join(' '),
          });
          curTokens = [];
          curW = 0;
          lineStyled = false;
        };

        words.forEach((rawWord, wordIdx) => {
          const ws = wordStyles[`${lineIdx}:${wordIdx}`] || null;
          const hasWs = !!(ws && (ws.color || ws.bg || ws.bold || ws.italic || ws.upper));
          const text = ws?.upper ? rawWord.toUpperCase() : cardCase(rawWord, st, fontSpec);
          ctx.font = hasWs ? fontForToken(px, fontSpec, ws) : baseFont;
          const tw = ctx.measureText(text).width;
          const pad = ws?.bg ? pillPadX * 2 : 0;
          const tokenW = tw + pad;
          const addW = curTokens.length ? spaceW + tokenW : tokenW;
          if (curTokens.length && curW + addW > bw) {
            flushLine();
          }
          if (curTokens.length) curW += spaceW;
          curTokens.push({ text, width: tw, padX: ws?.bg ? pillPadX : 0, style: ws });
          curW += tokenW;
          if (hasWs) lineStyled = true;
        });
        flushLine();
        out.push({ gap: true });
      });

      if (out.length && out[out.length - 1].gap) out.pop();
      const totalH = out.reduce((acc, item) => acc + (item.gap ? px * 0.36 : px * lineHeightMult), 0);
      chosenPx = px;
      wrapped = out;
      if (totalH <= bh) break;
    }

    const totalH = wrapped.reduce((acc, item) => acc + (item.gap ? chosenPx * 0.36 : chosenPx * lineHeightMult), 0);
    let y = opts.vAlign === 'top' ? by : by + Math.max(0, (bh - totalH) / 2);
    const baseFont = `${fontSpec.weight} ${chosenPx}px ${fontSpec.family}`;

    ctx.save();
    ctx.font = baseFont;
    ctx.fillStyle = opts.color || textColor;
    ctx.textBaseline = 'top';
    const applyShadow = () => {
      if (st.textFx === 'shadow3d') {
        ctx.shadowColor = accentColor;
        ctx.shadowBlur = 0;
        ctx.shadowOffsetX = ctx.shadowOffsetY = scale * (chosenPx * .075);
      } else if (st.textStyle === 'neon' || st.glow > 0 && st.shadow) {
        ctx.shadowColor = accentColor;
        ctx.shadowBlur = scale * (chosenPx * (st.glow || 80) / 180);
        ctx.shadowOffsetY = 0;
      } else if (st.shadow !== false) {
        ctx.shadowColor = 'rgba(0,0,0,0.58)';
        ctx.shadowBlur = scale * (Math.round(chosenPx * 0.38));
        ctx.shadowOffsetY = scale * (Math.round(chosenPx * 0.08));
      } else {
        ctx.shadowColor = 'transparent';
        ctx.shadowBlur = 0;
        ctx.shadowOffsetY = 0;
      }
    };
    applyShadow();

    if (st.quotes) {
      ctx.save();
      ctx.globalAlpha = 0.28;
      ctx.font = `900 ${Math.round(chosenPx * 2.1)}px Georgia, serif`;
      ctx.fillStyle = accentColor;
      const qx = align === 'center' ? bx + bw / 2 : align === 'right' ? bx + bw : bx;
      ctx.textAlign = align;
      ctx.fillText('“', qx, Math.max(by - chosenPx * 0.9, y - chosenPx * 1.15));
      ctx.restore();
    }

    ctx.font = baseFont;
    const spaceW = ctx.measureText(' ').width;
    const pillPadY = Math.round(chosenPx * 0.08);
    const pillR = Math.round(chosenPx * 0.24);

    function drawText(text, x, width, color, custom) {
      ctx.save();
      ctx.fillStyle = color;
      if (st.textFx === 'gradient' && !custom) {
        const ink = ctx.createLinearGradient(bx, y, bx + bw, y);
        ink.addColorStop(0, color);
        ink.addColorStop(1, accentColor);
        ctx.fillStyle = ink;
      }
      if (st.textFx === 'outline') {
        ctx.strokeStyle = color;
        ctx.lineWidth = chosenPx * .035;
        ctx.strokeText(text, x, y, width);
      } else ctx.fillText(text, x, y, width);
      ctx.restore();
    }
    for (const item of wrapped) {
      if (item.gap) { y += chosenPx * 0.36; continue; }
      const pill = st.textFx === 'pill';
      const lineColor = pill ? contrastTextFor(accentColor)
        : item.lineIdx === 0 && ['sing','karaoke','thread','poster'].includes(st.textStyle) ? accentColor : opts.color || textColor;
      if (pill) {
        const width = Math.min(bw, item.width);
        const left = bx + (bw - width) * (align === 'center' ? .5 : align === 'right' ? 1 : 0);
        ctx.save();
        roundRectPath(ctx, left - chosenPx * .16, y - pillPadY, width + chosenPx * .32, chosenPx * 1.16, pillR);
        ctx.fillStyle = accentColor;
        ctx.fill();
        ctx.restore();
      }
      if (!item.styled) {
        ctx.font = baseFont;
        applyShadow();
        ctx.direction = item.rtl ? 'rtl' : 'ltr';
        ctx.textAlign = align;
        const x = align === 'center' ? bx + bw / 2 : align === 'right' ? bx + bw : bx;
        drawText(item.plainText, x, bw, lineColor);
      } else {
        const ordered = item.rtl ? [...item.tokens].reverse() : item.tokens;
        const drawW = Math.min(bw, item.width);
        let curX = align === 'center'
          ? bx + Math.max(0, (bw - drawW) / 2)
          : align === 'right'
            ? bx + Math.max(0, bw - drawW)
            : bx;
        const scaleX = item.width > bw && item.width > 0 ? bw / item.width : 1;
        ctx.save();
        if (scaleX < 1) {
          ctx.translate(curX, 0);
          ctx.scale(scaleX, 1);
          curX = 0;
        }
        ctx.textAlign = 'left';
        for (let i = 0; i < ordered.length; i++) {
          const tk = ordered[i];
          const ws = tk.style;
          ctx.font = ws ? fontForToken(chosenPx, fontSpec, ws) : baseFont;
          ctx.direction = isRtlText(tk.text) ? 'rtl' : 'ltr';
          if (ws?.bg) {
            const pillColor = ws.color || accentColor || '#a5ead7';
            const pw = tk.width + tk.padX * 2;
            const ph = chosenPx * 1.14 + pillPadY;
            ctx.save();
            ctx.shadowColor = 'rgba(0,0,0,0.38)';
            ctx.shadowBlur = scale * (Math.round(chosenPx * 0.24));
            ctx.shadowOffsetY = scale * (Math.round(chosenPx * 0.06));
            roundRectPath(ctx, curX, y - pillPadY * 0.6, pw, ph, pillR);
            ctx.fillStyle = pillColor;
            ctx.fill();
            ctx.restore();

            ctx.save();
            ctx.shadowColor = 'transparent';
            ctx.fillStyle = contrastTextFor(pillColor);
            ctx.textAlign = 'left';
            ctx.fillText(tk.text, curX + tk.padX, y);
            ctx.restore();
            curX += pw + spaceW;
          } else {
            applyShadow();
            drawText(tk.text, curX, tk.width, ws?.color || lineColor, ws?.color);
            curX += tk.width + spaceW;
          }
        }
        ctx.restore();
      }
      y += chosenPx * lineHeightMult;
    }
    ctx.restore();
    return { endY: y, chosenPx };
  };

  // Helper to draw track header / footer strip
  const drawTrackRow = (x, y, maxW, artSize, alignMode = 'left', fg = '#ffffff') => {
    const gap = Math.round(artSize * 0.32);
    const titlePx = Math.max(1, Math.round(artSize * 0.38));
    const artistPx = Math.max(1, Math.round(artSize * 0.30));

    let blockW = maxW;
    if (alignMode === 'center') {
      ctx.font = `800 ${titlePx}px Manrope, system-ui, sans-serif`;
      const tw = ctx.measureText(titleText).width;
      ctx.font = `600 ${artistPx}px Manrope, system-ui, sans-serif`;
      const aw = ctx.measureText(artistText).width;
      blockW = Math.min(maxW, (showArt ? artSize + gap : 0) + Math.max(tw, aw));
    }
    const startX = alignMode === 'center' ? x + (maxW - blockW) / 2 : alignMode === 'right' ? x + maxW - blockW : x;

    if (showArt) {
      ctx.save();
      roundRectPath(ctx, startX, y, artSize, artSize, artSize * 0.18);
      ctx.shadowColor = 'rgba(0,0,0,0.45)';
      ctx.shadowBlur = scale * (artSize * 0.25);
      ctx.fillStyle = '#111';
      ctx.fill();
      ctx.shadowColor = 'transparent';
      ctx.clip();
      drawCoverImage(ctx, assets.coverImg, startX, y, artSize, artSize, 1);
      ctx.strokeStyle = 'rgba(255,255,255,0.22)';
      ctx.lineWidth = Math.max(1.5, artSize * 0.025);
      ctx.stroke();
      ctx.restore();
    }

    if (showMeta) {
      const tx = showArt ? startX + artSize + gap : startX;
      const tw = Math.max(40, blockW - (showArt ? artSize + gap : 0));
      ctx.save();
      ctx.textAlign = 'left';
      ctx.textBaseline = 'middle';
      ctx.fillStyle = fg;
      ctx.font = `800 ${titlePx}px Manrope, system-ui, sans-serif`;
      ctx.fillText(titleText, tx, y + artSize * 0.34, tw);
      ctx.globalAlpha = 0.72;
      ctx.font = `600 ${artistPx}px Manrope, system-ui, sans-serif`;
      ctx.fillText(artistText, tx, y + artSize * 0.72, tw);
      ctx.restore();
    }
  };

  const drawWatermark = (x, y, alignMode = 'right') => {
    if (!st.watermark) return;
    ctx.save();
    const px = Math.max(13, Math.round(minDim * 0.02));
    ctx.font = `700 ${px}px Manrope, system-ui, sans-serif`;
    ctx.fillStyle = textColor;
    ctx.globalAlpha = 0.45;
    ctx.textAlign = alignMode;
    ctx.textBaseline = 'bottom';
    ctx.fillText('♪ PhoneBox', x, y);
    ctx.restore();
  };

  // 3. Layout Composition
  const padX = Math.round(W * (isUltraWide ? 0.055 : isWide ? 0.075 : 0.085));
  const padY = Math.round(H * (isUltraWide ? 0.11 : 0.075));

  if (st.layout === 'glass') {
    const cardW = W - padX * 2;
    const cardH = H - padY * 2;
    const cardR = Math.round(minDim * 0.045);
    ctx.save();
    roundRectPath(ctx, padX, padY, cardW, cardH, cardR);
    ctx.shadowColor = 'rgba(0,0,0,0.55)';
    ctx.shadowBlur = scale * (Math.round(minDim * 0.06));
    ctx.shadowOffsetY = scale * (Math.round(minDim * 0.02));
    ctx.fillStyle = 'rgba(12, 14, 18, 0.56)';
    ctx.fill();
    ctx.shadowColor = 'transparent';
    ctx.strokeStyle = 'rgba(255,255,255,0.22)';
    ctx.lineWidth = Math.max(2, Math.round(minDim * 0.0025));
    ctx.stroke();
    ctx.restore();

    const inPadX = Math.round(cardW * 0.075);
    const inPadY = Math.round(cardH * 0.085);
    const artSize = Math.round(minDim * (isUltraWide ? 0.14 : 0.095));
    const headH = (showArt || showMeta) ? artSize + Math.round(inPadY * 0.7) : 0;
    if (showArt || showMeta) {
      drawTrackRow(padX + inPadX, padY + inPadY, cardW - inPadX * 2, artSize, align === 'center' ? 'center' : 'left', textColor);
    }
    const lyTop = padY + inPadY + headH;
    const lyH = Math.max(60, cardH - inPadY * 2 - headH - (st.watermark ? minDim * 0.035 : 0));
    drawLyricsBlock(padX + inPadX, lyTop, cardW - inPadX * 2, lyH, { sizeMult: 0.92 });
    drawWatermark(padX + cardW - inPadX, padY + cardH - Math.round(inPadY * 0.55), 'right');
  } else if (st.layout === 'spotify') {
    const cardW = W - padX * 2;
    const cardH = H - padY * 2;
    const cardR = Math.round(minDim * 0.045);
    ctx.save();
    roundRectPath(ctx, padX, padY, cardW, cardH, cardR);
    ctx.shadowColor = 'rgba(0,0,0,0.55)';
    ctx.shadowBlur = scale * (Math.round(minDim * 0.06));
    ctx.shadowOffsetY = scale * (Math.round(minDim * 0.02));
    const cg = ctx.createLinearGradient(padX, padY, padX + cardW, padY + cardH);
    cg.addColorStop(0, st.bgMode === 'solid' ? st.bgColor1 : palette[0]);
    cg.addColorStop(1, st.bgMode === 'solid' ? st.bgColor2 : palette[1]);
    ctx.fillStyle = cg;
    ctx.fill();
    ctx.shadowColor = 'transparent';
    ctx.strokeStyle = 'rgba(255,255,255,0.16)';
    ctx.lineWidth = Math.max(2, Math.round(minDim * 0.002));
    ctx.stroke();
    ctx.restore();

    const inPadX = Math.round(cardW * 0.075);
    const inPadY = Math.round(cardH * 0.085);
    const artSize = Math.round(minDim * (isUltraWide ? 0.14 : 0.095));
    const headH = (showArt || showMeta) ? artSize + Math.round(inPadY * 0.65) : 0;
    if (showArt || showMeta) {
      drawTrackRow(padX + inPadX, padY + inPadY, cardW - inPadX * 2, artSize, 'left', textColor);
    }
    const lyTop = padY + inPadY + headH;
    const lyH = Math.max(60, cardH - inPadY * 2 - headH - (st.watermark ? minDim * 0.035 : 0));
    drawLyricsBlock(padX + inPadX, lyTop, cardW - inPadX * 2, lyH, { sizeMult: 0.94 });
    drawWatermark(padX + cardW - inPadX, padY + cardH - Math.round(inPadY * 0.55), 'right');
  } else if (st.layout === 'vinyl') {
    if (isWide) {
      // Two-column landscape vinyl showcase
      const artSize = Math.round(Math.min(H - padY * 2.2, W * 0.34));
      const artX = padX;
      const artY = Math.round((H - artSize) / 2);
      if (showArt) {
        // Peeking vinyl record disc
        const discR = artSize * 0.45;
        const discCx = artX + artSize * 0.88;
        const discCy = artY + artSize * 0.5;
        ctx.save();
        ctx.beginPath();
        ctx.arc(discCx, discCy, discR, 0, Math.PI * 2);
        ctx.fillStyle = '#0d0d10';
        ctx.fill();
        ctx.strokeStyle = 'rgba(255,255,255,0.14)';
        ctx.lineWidth = Math.max(1.5, artSize * 0.006);
        for (const f of [0.85, 0.72, 0.58]) {
          ctx.beginPath(); ctx.arc(discCx, discCy, discR * f, 0, Math.PI * 2); ctx.stroke();
        }
        ctx.beginPath(); ctx.arc(discCx, discCy, discR * 0.28, 0, Math.PI * 2);
        ctx.fillStyle = accentColor; ctx.fill();
        ctx.beginPath(); ctx.arc(discCx, discCy, discR * 0.06, 0, Math.PI * 2);
        ctx.fillStyle = '#0d0d10'; ctx.fill();
        ctx.restore();

        ctx.save();
        roundRectPath(ctx, artX, artY, artSize, artSize, artSize * 0.07);
        ctx.shadowColor = 'rgba(0,0,0,0.65)';
        ctx.shadowBlur = scale * (artSize * 0.16);
        ctx.fillStyle = '#111';
        ctx.fill();
        ctx.shadowColor = 'transparent';
        ctx.clip();
        drawCoverImage(ctx, assets.coverImg, artX, artY, artSize, artSize, 1);
        ctx.restore();
      }
      const rightX = showArt ? artX + artSize * 1.42 : padX;
      const rightW = Math.max(160, W - rightX - padX);
      const footH = showMeta ? Math.round(minDim * 0.095) : 0;
      drawLyricsBlock(rightX, padY, rightW, H - padY * 2 - footH, { sizeMult: 0.92 });
      if (showMeta) {
        const px = Math.max(16, Math.round(minDim * 0.032));
        ctx.save();
        ctx.textAlign = align;
        ctx.textBaseline = 'bottom';
        const mx = align === 'center' ? rightX + rightW / 2 : align === 'right' ? rightX + rightW : rightX;
        ctx.fillStyle = textColor;
        ctx.font = `800 ${px}px Manrope, system-ui, sans-serif`;
        ctx.fillText(titleText, mx, H - padY - px * 1.15, rightW);
        ctx.globalAlpha = 0.7;
        ctx.font = `600 ${Math.round(px * 0.78)}px Manrope, system-ui, sans-serif`;
        ctx.fillText(artistText, mx, H - padY, rightW);
        ctx.restore();
      }
    } else {
      // Portrait / Square vinyl showcase
      const artSize = Math.round(Math.min(W * 0.44, H * 0.30));
      const artX = Math.round((W - artSize) / 2 - (showArt ? artSize * 0.12 : 0));
      const artY = padY;
      if (showArt) {
        const discR = artSize * 0.44;
        const discCx = artX + artSize * 0.9;
        const discCy = artY + artSize * 0.5;
        ctx.save();
        ctx.beginPath(); ctx.arc(discCx, discCy, discR, 0, Math.PI * 2);
        ctx.fillStyle = '#0d0d10'; ctx.fill();
        ctx.strokeStyle = 'rgba(255,255,255,0.14)';
        ctx.lineWidth = Math.max(1.5, artSize * 0.006);
        for (const f of [0.84, 0.68, 0.52]) {
          ctx.beginPath(); ctx.arc(discCx, discCy, discR * f, 0, Math.PI * 2); ctx.stroke();
        }
        ctx.beginPath(); ctx.arc(discCx, discCy, discR * 0.28, 0, Math.PI * 2);
        ctx.fillStyle = accentColor; ctx.fill();
        ctx.restore();

        ctx.save();
        roundRectPath(ctx, artX, artY, artSize, artSize, artSize * 0.08);
        ctx.shadowColor = 'rgba(0,0,0,0.65)';
        ctx.shadowBlur = scale * (artSize * 0.16);
        ctx.fillStyle = '#111';
        ctx.fill();
        ctx.shadowColor = 'transparent';
        ctx.clip();
        drawCoverImage(ctx, assets.coverImg, artX, artY, artSize, artSize, 1);
        ctx.restore();
      }
      const lyTop = showArt ? artY + artSize + Math.round(H * 0.05) : padY;
      const footH = showMeta ? Math.round(minDim * 0.10) : 0;
      drawLyricsBlock(padX, lyTop, W - padX * 2, Math.max(80, H - lyTop - padY - footH), { sizeMult: 0.92 });
      if (showMeta) {
        const px = Math.max(16, Math.round(minDim * 0.032));
        ctx.save();
        ctx.textAlign = align;
        ctx.textBaseline = 'bottom';
        const mx = align === 'center' ? W / 2 : align === 'right' ? W - padX : padX;
        ctx.fillStyle = textColor;
        ctx.font = `800 ${px}px Manrope, system-ui, sans-serif`;
        ctx.fillText(titleText, mx, H - padY - px * 1.12, W - padX * 2);
        ctx.globalAlpha = 0.7;
        ctx.font = `600 ${Math.round(px * 0.76)}px Manrope, system-ui, sans-serif`;
        ctx.fillText(artistText, mx, H - padY, W - padX * 2);
        ctx.restore();
      }
    }
    drawWatermark(W - padX, H - Math.round(padY * 0.45), 'right');
  } else if (st.layout === 'editorial') {
    const framePad = Math.round(minDim * 0.045);
    ctx.save();
    ctx.strokeStyle = 'rgba(255,255,255,0.28)';
    ctx.lineWidth = Math.max(1.5, Math.round(minDim * 0.002));
    ctx.strokeRect(framePad, framePad, W - framePad * 2, H - framePad * 2);
    ctx.restore();

    const innerX = framePad + Math.round(W * 0.06);
    const innerW = W - innerX * 2;
    const innerTop = framePad + Math.round(H * 0.08);
    const artSize = Math.round(minDim * (isUltraWide ? 0.13 : 0.082));
    const footH = (showArt || showMeta) ? artSize + Math.round(minDim * 0.05) : 0;

    drawLyricsBlock(innerX, innerTop, innerW, Math.max(70, H - innerTop - framePad - Math.round(H * 0.06) - footH), { sizeMult: 0.96 });

    if (showArt || showMeta) {
      const ruleY = H - framePad - Math.round(H * 0.05) - artSize - Math.round(minDim * 0.025);
      ctx.save();
      ctx.strokeStyle = 'rgba(255,255,255,0.24)';
      ctx.lineWidth = Math.max(1, Math.round(minDim * 0.0018));
      ctx.beginPath(); ctx.moveTo(innerX, ruleY); ctx.lineTo(innerX + innerW, ruleY); ctx.stroke();
      ctx.restore();
      drawTrackRow(innerX, ruleY + Math.round(minDim * 0.025), innerW, artSize, 'left', textColor);
    }
    drawWatermark(W - innerX, H - framePad - Math.round(H * 0.05), 'right');
  } else {
    // Default: Full-Bleed Poster
    const artSize = Math.round(minDim * (isUltraWide ? 0.14 : 0.095));
    const footH = (showArt || showMeta) ? artSize + Math.round(minDim * 0.045) : 0;
    drawLyricsBlock(padX, padY, W - padX * 2, Math.max(80, H - padY * 2 - footH));
    if (showArt || showMeta) {
      drawTrackRow(padX, H - padY - artSize, W - padX * 2, artSize, align === 'center' ? 'center' : 'left', textColor);
    }
    drawWatermark(W - padX, H - Math.round(padY * 0.42), 'right');
  }

  if (st.showProgress && st.progress != null) {
    const thickness = minDim * .005;
    ctx.fillStyle = '#ffffff40';
    ctx.fillRect(padX, H - padY * .48, W - padX * 2, thickness);
    ctx.fillStyle = accentColor;
    ctx.fillRect(padX, H - padY * .48, (W - padX * 2) * st.progress, thickness);
  }
  ctx.restore();
}

// Both Studio modes use the same gestures and button geometry.
export function bindToolSwipe(root, move) {
  // Give sliders, text selections and vertical scrolling their native gestures.
  let start;
  root.addEventListener('touchstart', e => {
    start = e.touches.length === 1 && !e.target.closest('input,textarea,select,.lyp-export-row,.lyc-cat-bar,.lyc-pills,.lyc-fs-hud')
      ? e.touches[0] : null;
  }, { passive: true });
  root.addEventListener('touchcancel', () => { start = null; });
  root.addEventListener('touchend', e => {
    if (!start) return;
    const dx = e.changedTouches[0].clientX - start.clientX;
    const dy = e.changedTouches[0].clientY - start.clientY;
    start = null;
    if (Math.abs(dx) < 44 || Math.abs(dx) < Math.abs(dy) * 1.6) return;
    if (e.cancelable) e.preventDefault();
    move(dx < 0 ? 1 : -1);
  }, { passive: false });
}

// The editor owns the available height, which changes when a mobile keyboard opens.
export function dockHandle(panel) {
  const handle = h('button', 'ly-dock-handle');
  handle.type = 'button';
  handle.setAttribute('aria-label', 'Resize tools. Tap to toggle or drag vertically.');
  let start, dragged = false;
  function resize(percent) {
    const value = Math.min(65, Math.max(35, percent));
    panel.style.setProperty('--tool-space', value + '%');
    handle.setAttribute('aria-expanded', String(value > 52));
  }
  handle.onpointerdown = e => {
    if (!e.isPrimary) return;
    handle.setPointerCapture(e.pointerId);
    dragged = false;
    start = { y: e.clientY, height: handle.parentElement.offsetHeight };
  };
  handle.onpointermove = e => {
    if (!start || !handle.hasPointerCapture(e.pointerId)) return;
    const dy = start.y - e.clientY;
    if (!dragged && Math.abs(dy) < 5) return;
    dragged = true;
    resize(100 * (start.height + dy) / panel.clientHeight);
  };
  handle.onlostpointercapture = () => { start = null; };
  handle.onclick = e => {
    if (!dragged || !e.detail) resize(handle.parentElement.offsetHeight > panel.clientHeight * .52 ? 43 : 62);
  };
  return handle;
}

export function toolButton(name, glyph) {
  const button = h('button', '', icon(glyph), h('span', '', name));
  button.type = 'button';
  return button;
}

export function themeSample(style) {
  const st = style || {};
  const ts = st.textStyle || 'classic';
  const bg = st.bg || 'wallpaper';
  const layout = st.canvasLayout === 'triptych' ? 'triptych' : 'drift';
  const fx = st.fx || 'none';
  const sample = h('span', 'ly-sample');
  sample.setAttribute('aria-hidden', 'true');
  sample.dataset.style = ts;
  sample.dataset.bg = bg;
  sample.dataset.layout = layout;
  sample.dataset.font = st.font || 'sans';
  sample.dataset.case = st.textCase || 'normal';
  sample.dataset.tfx = st.textFx || 'solid';
  sample.dataset.effect = fx;
  sample.dataset.sideArt = st.showSideArt ? '1' : '0';
  sample.dataset.progress = st.showProgress ? '1' : '0';
  sample.style.setProperty('--ink', st.accent || '#ffffff');
  sample.style.setProperty('--start', bg === 'black' ? '#050507' : (st.bgColor1 || '#1f2a52'));
  sample.style.setProperty('--end', bg === 'black' ? '#121318' : (st.bgColor2 || '#6a2c70'));

  // Backdrop layer matching actual background + layout
  const bgLayer = h('span', 'lys-bg');
  if (bg === 'canvas' && layout === 'triptych') {
    bgLayer.append(h('span', 'lys-trip', h('i'), h('i'), h('i')));
  } else if (bg === 'canvas') {
    bgLayer.append(h('span', 'lys-drift', h('i'), h('i'), h('i')));
  } else if (bg === 'video' && layout === 'triptych') {
    bgLayer.append(h('span', 'lys-trip is-vid', h('i'), h('i'), h('i')), h('span', 'lys-play'));
  } else if (bg === 'video') {
    bgLayer.append(h('span', 'lys-vid-bg'), h('span', 'lys-play'));
  } else if (bg === 'spotlight') {
    bgLayer.append(h('span', 'lys-beams', h('i'), h('i')));
  } else if (bg === 'mesh') {
    bgLayer.append(h('span', 'lys-orbs', h('i'), h('i')));
  }
  sample.append(bgLayer);

  if (fx && fx !== 'none') sample.append(h('span', 'lys-fx'));

  // Miniature stage reproducing each engine's real visual signature
  const stage = h('span', 'lys-stage');
  const txtWrap = h('span', 'lys-txt');
  const isPill = st.textFx === 'pill';

  if (ts === 'karaoke') {
    txtWrap.append(
      h('span', 'lys-dim', 'Feel the'),
      h('span', 'lys-ka-main', h('span', 'lys-ka-word', 'NIGHT'), h('i', 'lys-kbar')),
      h('span', 'lys-ka-next', 'NEXT'),
    );
  } else if (ts === 'cinema') {
    stage.append(h('span', 'lys-bar top'));
    txtWrap.append(h('span', 'lys-ci-sub', 'Under city lights'));
    stage.append(txtWrap, h('span', 'lys-bar bot'));
  } else if (ts === 'typewriter') {
    txtWrap.append(
      h('span', 'lys-ty-ts', '[01:24]'),
      h('span', 'lys-ty-line', '> lyric', h('i', 'lys-cur')),
    );
  } else if (ts === 'neon') {
    txtWrap.append(
      h('span', 'lys-neon-main', 'GLOW'),
      h('span', 'lys-dim', 'neon lights'),
    );
  } else if (ts === 'vinyl') {
    stage.append(h('span', 'lys-disc'));
    txtWrap.append(
      h('span', 'lys-vy-main', 'Slow spin'),
      h('span', 'lys-dim', 'late night'),
    );
  } else if (ts === 'thread') {
    txtWrap.append(
      h('span', 'lys-bub l', 'Hey you'),
      h('span', 'lys-bub r', 'On my way'),
    );
  } else if (ts === 'poster') {
    txtWrap.append(
      h('span', 'lys-po-top', 'BIG'),
      h('span', 'lys-po-bot', 'SOUND'),
    );
  } else if (ts === 'flash') {
    txtWrap.append(
      h('span', 'lys-fl-main', 'NOW!'),
      h('span', 'lys-dim', 'right here'),
    );
  } else if (ts === 'brat') {
    txtWrap.append(
      h('span', 'lys-brat-row', 'sing it'),
      h('span', 'lys-brat-row', 'loud'),
    );
  } else if (ts === 'sing') {
    if (st.showSideArt) stage.append(h('span', 'lys-sideart'));
    txtWrap.append(
      h('span', 'lys-sing-line', h('b', 'lys-hi', 'Word '), h('span', 'lys-lo', 'by word')),
      h('span', 'lys-dim', 'slow rain'),
    );
  } else if (ts === 'focus') {
    txtWrap.append(
      h('span', isPill ? 'lys-focus-main lys-pill' : 'lys-focus-main', 'Hold on'),
      h('span', 'lys-dim', 'just a beat'),
    );
  } else {
    if (st.showSideArt) stage.append(h('span', 'lys-sideart'));
    txtWrap.append(
      h('span', 'lys-dim', 'Feel the'),
      h('span', isPill ? 'lys-cl-main lys-pill' : 'lys-cl-main', 'In the night'),
      h('span', 'lys-dim', 'Fading out'),
    );
  }

  if (ts !== 'cinema') stage.append(txtWrap);
  sample.append(stage);

  if (st.showProgress) sample.append(h('span', 'lys-prog', h('i')));
  return sample;
}

export function createLyricsCardStudio(ctx, getStudioDraft, { engines, waves, effects, textEffects, presets, findCanvas }) {
  const root = h('div', 'lyp-root');

  const state = {
    orientation: 'vertical',
    presetId: 'story-hd',
    customW: 1080,
    customH: 1920,
    useCustomSize: false,
    layout: 'poster',
    bgMode: 'ambient',
    collageLayout: 'drift',
    font: 'modern',
    align: 'left',
    fontSize: 100,
    lineHeight: 1.28,
    blur: 24,
    dim: 38,
    zoom: 106,
    grain: 8,
    textColor: '#ffffff',
    accentColor: '#a5ead7',
    bgColor1: '#0f172a',
    bgColor2: '#000000',
    shadow: true,
    quotes: false,
    showArt: true,
    showMeta: true,
    watermark: false,
    format: 'png',
    linesText: '',
    wordStyles: {},
    customTitle: '',
    customArtist: '',
    customPhotoUrl: '',
  };

  let track = media;
  const offsets = parsePlayerOffsets(ctx.o?.playerOffsets);
  const songPosition = () => mediaPosMs(track) + offsetFor(offsets, track?.app, (Number(ctx.o?.offset) || 0) + (state.offsetMs || 0));
  let following = true, linked = true, instrumental = false, lastCue = '', requestId = 0;
  let songLines = []; // [{ ms, text }]
  let selectedIdx = new Set();
  let manualEdit = false;
  let activeWord = null; // { lineIdx, wordIdx }
  let loadedTrackKey = '';
  let lyricsLoading = false;
  let rafId = 0;

  const assets = {
    coverUrl: '',
    coverImg: null,
    palette: ['#1e293b', '#3b2667', '#0f172a'],
    studioSrcs: ['', '', ''],
    studioImgs: [null, null, null],
    customImg: null,
  };

  // --- 1. Live Canvas Preview Card ---
  const previewCanvas = document.createElement('canvas');
  previewCanvas.className = 'lyp-canvas';
  const dimBadge = h('span', 'lyp-dim-badge', '1080 × 1920 · 9:16');
  const emptyPreview = h('span', 'lyp-empty-preview', icon('pen'), h('strong', '', 'Add lyrics'), h('span', '', 'Choose a line or type your own'));
  emptyPreview.hidden = true;
  const stageFrame = h('div', 'lyp-stage-frame', previewCanvas, dimBadge, emptyPreview, icon('external-link', 'lyp-expand-mark'));
  stageFrame.title = 'Tap to expand · Swipe to switch tools';
  const statusLine = h('div', 'lyp-status', '');

  const saveBtn = document.createElement('button');
  saveBtn.type = 'button';
  saveBtn.className = 'lyp-btn primary';
  saveBtn.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg><span>Save Image</span>';

  const shareBtn = document.createElement('button');
  shareBtn.type = 'button';
  shareBtn.className = 'lyp-btn';
  shareBtn.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><circle cx="18" cy="5" r="3"/><circle cx="6" cy="12" r="3"/><circle cx="18" cy="19" r="3"/><line x1="8.59" y1="13.51" x2="15.42" y2="17.49"/><line x1="15.41" y1="6.51" x2="8.59" y2="10.49"/></svg><span>Share</span>';

  const copyBtn = document.createElement('button');
  copyBtn.type = 'button';
  copyBtn.className = 'lyp-btn';
  copyBtn.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg><span>Copy</span>';

  const fmtToggle = document.createElement('button');
  fmtToggle.type = 'button';
  fmtToggle.className = 'lyp-btn fmt';
  fmtToggle.textContent = 'PNG';
  fmtToggle.setAttribute('aria-label', 'Switch image format between PNG and JPEG');
  fmtToggle.onclick = () => {
    haptic();
    state.format = state.format === 'png' ? 'jpeg' : 'png';
    fmtToggle.textContent = state.format.toUpperCase();
  };

  const previewCard = h('div', 'lyc-card lyp-preview-card',
    stageFrame,
    h('div', 'lyp-preview-side',
      h('div', 'lyp-export-row', saveBtn, shareBtn, copyBtn, fmtToggle),
      statusLine,
    ),
  );


  // --- 2. Line Picker Card ---
  const pickCount = h('small', '', 'Tap a line to select');
  const followBtn = h('button', 'lyp-mini-btn', 'Following');
  followBtn.type = 'button';
  followBtn.setAttribute('aria-pressed', 'true');
  function setFollowing(value) {
    following = value;
    followBtn.textContent = value ? 'Following' : 'Follow song';
    followBtn.setAttribute('aria-pressed', String(value));
    if (!value && state.rest) { state.rest = null; scheduleRender(); }
  }
  followBtn.onclick = () => {
    setFollowing(!following);
    if (following) {
      manualEdit = false; customTextarea.hidden = true; editToggleBtn.classList.remove('on');
      followPlayback(true);
    }
  };
  const pickCurrentBtn = h('button', 'lyp-mini-btn', 'Current');
  pickCurrentBtn.type = 'button';
  const clearLinesBtn = h('button', 'lyp-mini-btn', 'Clear');
  clearLinesBtn.type = 'button';
  const editToggleBtn = h('button', 'lyp-mini-btn', 'Edit Text');
  editToggleBtn.type = 'button';
  const refreshLyricsBtn = h('button', 'lyp-mini-btn', icon('rotate-ccw'));
  refreshLyricsBtn.setAttribute('aria-label', 'Reload lyrics');
  refreshLyricsBtn.title = 'Reload lyrics';
  refreshLyricsBtn.type = 'button';

  const linesList = h('div', 'lyp-lines-list');
  const customTextarea = document.createElement('textarea');
  customTextarea.className = 'lyp-textarea';
  customTextarea.rows = 4;
  customTextarea.placeholder = 'Type or edit your lyrics lines here…';
  customTextarea.hidden = true;
  customTextarea.oninput = () => {
    activeWord = null;
    state.linesText = customTextarea.value;
    pickCount.textContent = 'Custom text';
    paintWordEditor();
    scheduleRender();
  };

  // Interactive Word-by-Word Editor
  const wordClearStylesBtn = h('button', 'lyp-mini-btn', 'Clear Styles');
  wordClearStylesBtn.type = 'button';
  wordClearStylesBtn.hidden = true;
  wordClearStylesBtn.onclick = () => {
    haptic();
    state.wordStyles = {};
    paintWordEditor();
    scheduleRender();
  };

  const wordInput = document.createElement('input');
  wordInput.type = 'text';
  wordInput.className = 'lyp-word-input';
  wordInput.placeholder = 'Edit word…';
  wordInput.autocomplete = 'off';

  const wordAddBtn = h('button', 'lyp-word-tool', '+ Word');
  wordAddBtn.type = 'button';
  const wordDelBtn = h('button', 'lyp-word-tool danger', 'Delete');
  wordDelBtn.type = 'button';
  const wordDoneBtn = h('button', 'lyp-word-tool on', 'Done');
  wordDoneBtn.type = 'button';

  const mkWordFlagBtn = (label, prop) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyp-word-tool';
    b.textContent = label;
    b.onclick = () => {
      if (!activeWord) return;
      haptic();
      const k = `${activeWord.lineIdx}:${activeWord.wordIdx}`;
      const cur = { ...(state.wordStyles[k] || {}) };
      cur[prop] = !cur[prop];
      if (!cur.color && !cur.bg && !cur.bold && !cur.italic && !cur.upper) delete state.wordStyles[k];
      else state.wordStyles[k] = cur;
      paintWordEditor();
      scheduleRender();
    };
    return { b, prop };
  };
  const wordFlagBtns = [
    mkWordFlagBtn('Highlight', 'bg'),
    mkWordFlagBtn('B', 'bold'),
    mkWordFlagBtn('I', 'italic'),
    mkWordFlagBtn('CAPS', 'upper'),
  ];
  const wordResetBtn = h('button', 'lyp-word-tool', 'Reset');
  wordResetBtn.type = 'button';
  wordResetBtn.onclick = () => {
    if (!activeWord) return;
    haptic();
    delete state.wordStyles[`${activeWord.lineIdx}:${activeWord.wordIdx}`];
    paintWordEditor();
    scheduleRender();
  };

  const wordColorInp = document.createElement('input');
  wordColorInp.type = 'color';
  wordColorInp.value = '#a5ead7';
  wordColorInp.setAttribute('aria-label', 'Word color');
  const setActiveWordColor = (hex) => {
    if (!activeWord) return;
    const k = `${activeWord.lineIdx}:${activeWord.wordIdx}`;
    const cur = { ...(state.wordStyles[k] || {}) };
    if (hex) cur.color = hex;
    else delete cur.color;
    if (!cur.color && !cur.bg && !cur.bold && !cur.italic && !cur.upper) delete state.wordStyles[k];
    else state.wordStyles[k] = cur;
    paintWordEditor();
    scheduleRender();
  };
  wordColorInp.oninput = () => setActiveWordColor(wordColorInp.value);

  const wordColorDefaultBtn = h('button', 'lyp-word-tool', 'Auto');
  wordColorDefaultBtn.type = 'button';
  wordColorDefaultBtn.onclick = () => { haptic(); setActiveWordColor(''); };

  const wordSwatchBtns = WORD_SWATCHES.map((hex) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyp-word-swatch';
    b.style.background = hex;
    b.setAttribute('aria-label', hex);
    b.onclick = () => { haptic(); wordColorInp.value = hex; setActiveWordColor(hex); };
    return { b, hex };
  });

  const wordBar = h('div', 'lyp-word-bar',
    h('div', 'lyp-word-bar-top', wordInput, wordAddBtn, wordDelBtn, wordDoneBtn),
    h('div', 'lyp-word-tools', ...wordFlagBtns.map((x) => x.b), wordResetBtn),
    h('div', 'lyp-word-colors', wordColorDefaultBtn, ...wordSwatchBtns.map((x) => x.b), wordColorInp),
  );
  wordBar.hidden = true;

  const wordRows = h('div', 'lyp-word-rows');
  const wordEditorSec = h('div', 'lyp-word-sec',
    h('div', 'lyc-sec-head', h('span', '', 'Edit Words'), h('div', 'lyp-head-acts', h('small', '', 'Tap a word to edit or style'), wordClearStylesBtn)),
    wordBar,
    wordRows,
  );
  wordEditorSec.hidden = true;

  const pickerCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Song lyrics'), pickCount),
    h('div', 'lyp-mini-row', editToggleBtn, followBtn, pickCurrentBtn, clearLinesBtn, refreshLyricsBtn),
    customTextarea,
    linesList,
  );

  // --- 3. Export Size & Orientation Card (Vertical / Horizontal / Square) ---
  const orientBtns = new Map();
  const orientRow = h('div', 'lyc-pills', ...Object.entries(ORIENTATIONS).map(([key, info]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = info.label;
    b.onclick = () => {
      haptic();
      state.orientation = key;
      state.useCustomSize = false;
      state.presetId = info.presets[0].id;
      paintSizeControls();
      scheduleRender();
    };
    orientBtns.set(key, b);
    return b;
  }));

  const sizeGrid = h('div', 'lyp-size-grid');
  const customWInput = document.createElement('input');
  customWInput.type = 'number'; customWInput.min = '320'; customWInput.max = '4096'; customWInput.value = '1080';
  customWInput.setAttribute('aria-label', 'Width');
  const customHInput = document.createElement('input');
  customHInput.type = 'number'; customHInput.min = '320'; customHInput.max = '4096'; customHInput.value = '1920';
  customHInput.setAttribute('aria-label', 'Height');
  const applyCustomSize = () => {
    state.customW = Math.max(320, Math.min(4096, Math.round(Number(customWInput.value) || 1080)));
    state.customH = Math.max(320, Math.min(4096, Math.round(Number(customHInput.value) || 1920)));
    state.useCustomSize = true;
    paintSizeControls();
    scheduleRender();
  };
  customWInput.onchange = applyCustomSize;
  customHInput.onchange = applyCustomSize;

  const sizeCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Image size'), h('small', '', 'Vertical · Horizontal · Square')),
    orientRow,
    sizeGrid,
    h('div', 'lyp-custom-size',
      h('span', '', 'Custom px'),
      customWInput, h('b', '', '×'), customHInput,
    ),
  );

  // --- 4. Layout & Background Card ---
  const layoutBtns = new Map();
  const layoutGrid = h('div', 'lyp-layout-grid', ...LAYOUTS.map((l) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-tile lyp-ltile';
    b.append(h('strong', '', l.name), h('span', '', l.sub));
    b.onclick = () => {
      haptic();
      unlink(); state.layout = l.id;
      paintStyleControls();
      scheduleRender();
    };
    layoutBtns.set(l.id, b);
    return b;
  }));

  const bgUpload = document.createElement('input');
  bgUpload.type = 'file';
  bgUpload.accept = 'image/*';
  bgUpload.hidden = true;
  bgUpload.onchange = async () => {
    const f = bgUpload.files?.[0];
    if (!f) return;
    const reader = new FileReader();
    reader.onload = async () => {
      state.customPhotoUrl = String(reader.result || '');
      assets.customImg = await loadImage(state.customPhotoUrl);
      unlink(); state.bgMode = 'custom';
      paintStyleControls();
      scheduleRender();
    };
    reader.readAsDataURL(f);
  };

  const bgBtns = new Map();
  const bgRow = h('div', 'lyp-chip-grid', ...BG_MODES.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyp-chip';
    b.textContent = m.name;
    b.onclick = () => {
      haptic();
      if (m.id === 'custom' && !assets.customImg) {
        bgUpload.value = '';
        bgUpload.click();
        return;
      }
      unlink(); state.backdrop = ''; state.bgMode = m.id;
      if (m.id === 'ambient' && state.blur < 12) state.blur = 26;
      else if (m.id === 'cover' && state.blur === 24) state.blur = 0;
      paintStyleControls();
      scheduleRender();
    };
    bgBtns.set(m.id, b);
    return b;
  }));

  const syncStudioBtn = h('button', 'lyp-mini-btn');
  syncStudioBtn.type = 'button';
  const presetGrid = h('div', 'lyp-looks');
  const fxPicker = document.createElement('select');
  const inkPicker = document.createElement('select');
  const themePicker = document.createElement('select');
  const wavePicker = document.createElement('select');
  for (const [select, name, options, key] of [[themePicker,'Theme',engines,'textStyle'],[wavePicker,'Break',waves,'waveStyle'], [fxPicker,'Overlay',effects,'fx'], [inkPicker,'Text effect',textEffects,'textFx']]) {
    select.setAttribute('aria-label', name);
    select.className = 'lyp-mini-btn';
    for (const option of options) {
      const label = ({ orbit: 'Rings', equalizer: 'Mirror EQ' })[option] || option[0].toUpperCase() + option.slice(1);
      select.add(new Option(label, option));
    }
    select.onchange = () => {
      unlink();
      if (key === 'textStyle') {
        const match = presets().find(p => p.style.textStyle === select.value);
        applyStyle(match?.style || { ...getStudioDraft(), textStyle: select.value });
      } else {
        state[key] = select.value;
        if (key === 'fx') state.grain = select.value === 'grain' ? 12 : 0;
        if (key === 'waveStyle') followPlayback(true);
        paintStyleControls();
        scheduleRender();
      }
    };
  }
  function syncStyle(st) {
    syncStudioBtn.textContent = linked ? 'Linked to Studio' : 'Link to Studio';
    syncStudioBtn.setAttribute('aria-pressed', String(linked));
    if (linked) applyStyle(st);
  }
  function applyStyle(st) {
    const theme = st.textStyle;
    const fonts = { serif: 'editorial', sans: 'modern' };
    const defaults = { brat:'brat', cinema:'editorial', typewriter:'mono', poster:'display', flash:'display', sing:'rounded', karaoke:'condensed' };
    const bgMode = ({canvas:'collage', black:'solid', gradient:'solid', mesh:'solid', spotlight:'solid', ambient:'ambient', video:'video'})[st.bg] || 'cover';
    const next = {
      fx: st.fx, glow: st.glow, textFx: st.textFx, showArt: st.showSideArt, showMeta: st.showHeader || st.showSideArt,
      showProgress: st.showProgress, textStyle: theme, textCase: st.textCase, waveStyle: st.waveStyle, waveColor: st.waveColor, waveSize: st.waveSize,
      layout: ({vinyl:'vinyl', cinema:'editorial', thread:'glass'})[theme] || 'poster',
      font: st.font === 'sans' ? defaults[theme] || 'modern' : fonts[st.font] || st.font,
      align: st.align, fontSize: st.fontScale, lineHeight: ({compact:1.1, airy:1.5})[st.lineGap] || 1.28,
      accentColor: st.accent || '#ffffff', bgMode, backdrop: st.bg, collageLayout: st.canvasLayout,
      dim: Math.min(85, st.dim), blur: Math.min(50, st.bgBlur), grain: st.fx === 'grain' ? 12 : 0,
      bgColor1: st.bg === 'black' ? '#000000' : st.bgColor1, bgColor2: st.bg === 'black' ? '#000000' : st.bgColor2,
    };
    if (!Object.keys(next).some(key => state[key] !== next[key]) && state.offsetMs === st.offsetMs) return;
    Object.assign(state, next, { offsetMs: st.offsetMs });
    bgColor1Inp.value = state.bgColor1; bgColor2Inp.value = state.bgColor2;
    paintStyleControls();
    followPlayback(true);
    scheduleRender();
  }
  syncStudioBtn.onclick = () => { presetGrid.querySelector('[aria-pressed]')?.removeAttribute('aria-pressed'); linked = !linked; syncStyle(getStudioDraft()); };
  function renderLooks() {
    const selected = presetGrid.querySelector('[aria-pressed=true]')?.textContent;
    presetGrid.replaceChildren();
    for (const { name, style } of presets()) {
      const button = h('button', 'lyp-look', themeSample(style), h('span', '', name));
      button.type = 'button';
      button.onclick = () => {
        haptic();
        unlink();
        applyStyle(style);
        button.setAttribute('aria-pressed', 'true');
      };
      if (!linked && button.textContent === selected) button.setAttribute('aria-pressed', 'true');
      presetGrid.append(button);
    }
  }
  function unlink() {
    presetGrid.querySelector('[aria-pressed]')?.removeAttribute('aria-pressed');
    if (linked) { linked = false; syncStyle(getStudioDraft()); }
  }

  const pickPhotoBtn = h('button', 'lyp-mini-btn', 'Upload Photo');
  pickPhotoBtn.type = 'button';
  pickPhotoBtn.onclick = () => { bgUpload.value = ''; bgUpload.click(); };

  const mkSlider = (label, min, max, step, val, unit, onChange) => {
    const out = h('span', '', `${val}${unit}`);
    const inp = document.createElement('input');
    inp.type = 'range'; inp.min = String(min); inp.max = String(max); inp.step = String(step); inp.value = String(val);
    const fill = () => {
      const v = Number(inp.value);
      inp.style.setProperty('--p', (max > min ? Math.max(0, Math.min(100, ((v - min) / (max - min)) * 100)) : 0) + '%');
    };
    const stop = (e) => e.stopPropagation();
    inp.addEventListener('touchstart', stop, { passive: true });
    inp.addEventListener('touchmove', stop, { passive: true });
    inp.addEventListener('pointerdown', stop);
    fill();
    inp.oninput = () => {
      const n = Number(inp.value);
      out.textContent = `${n}${unit}`;
      fill();
      unlink(); onChange(n);
      scheduleRender();
    };
    return { row: h('div', 'lyc-row', h('label', '', label, out), inp), inp, out, fill };
  };

  const blurCtrl = mkSlider('Blur', 0, 50, 2, state.blur, 'px', (v) => { state.blur = v; });
  const dimCtrl = mkSlider('Dim', 0, 85, 5, state.dim, '%', (v) => { state.dim = v; });
  const zoomCtrl = mkSlider('Zoom', 100, 170, 2, state.zoom, '%', (v) => { state.zoom = v; });
  const grainCtrl = mkSlider('Grain', 0, 35, 1, state.grain, '%', (v) => { state.grain = v; });

  const bgColor1Inp = document.createElement('input');
  bgColor1Inp.type = 'color'; bgColor1Inp.value = state.bgColor1; bgColor1Inp.setAttribute('aria-label', 'Background color 1');
  bgColor1Inp.oninput = () => { unlink(); state.bgColor1 = bgColor1Inp.value; state.bgMode = 'solid'; paintStyleControls(); scheduleRender(); };
  const bgColor2Inp = document.createElement('input');
  bgColor2Inp.type = 'color'; bgColor2Inp.value = state.bgColor2; bgColor2Inp.setAttribute('aria-label', 'Background color 2');
  bgColor2Inp.oninput = () => { unlink(); state.bgColor2 = bgColor2Inp.value; state.bgMode = 'solid'; paintStyleControls(); scheduleRender(); };
  const bgColorRow = h('div', 'lyc-row lyp-colors-row',
    h('label', '', 'Colors'),
    h('div', 'lyp-color-pair', bgColor1Inp, bgColor2Inp),
  );

  const collageLayoutBtns = new Map();
  const collageLayoutRow = h('div', 'lyc-row',
    h('label', '', '3-Photo'),
    h('div', 'lyc-pills', ...[['drift', 'Floating'], ['triptych', '3 Side-by-Side']].map(([val, lbl]) => {
      const b = document.createElement('button');
      b.type = 'button'; b.textContent = lbl;
      b.onclick = () => { haptic(); unlink(); state.collageLayout = val; paintStyleControls(); scheduleRender(); };
      collageLayoutBtns.set(val, b);
      return b;
    })),
  );

  const bgCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Layout & background'), h('div', 'lyp-head-acts', pickPhotoBtn)),

    layoutGrid,
    bgRow,
    collageLayoutRow,
    bgColorRow,
    blurCtrl.row,
    dimCtrl.row,
    zoomCtrl.row,
    grainCtrl.row,
    bgUpload,
  );

  // --- 5. Typography & Details Card ---
  const fontBtns = new Map();
  const fontRow = h('div', 'lyp-chip-grid', ...FONTS.map((f) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyp-chip';
    b.textContent = f.name;
    b.onclick = () => { haptic(); unlink(); state.font = f.id; paintStyleControls(); scheduleRender(); };
    fontBtns.set(f.id, b);
    return b;
  }));

  const alignBtns = new Map();
  const alignRow = h('div', 'lyc-pills', ...[['left', 'Left'], ['center', 'Center'], ['right', 'Right']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); unlink(); state.align = val; paintStyleControls(); scheduleRender(); };
    alignBtns.set(val, b);
    return b;
  }));

  const sizeCtrl = mkSlider('Text Size', 60, 160, 5, state.fontSize, '%', (v) => { state.fontSize = v; });
  const lhCtrl = mkSlider('Spacing', 105, 165, 5, Math.round(state.lineHeight * 100), '%', (v) => { state.lineHeight = v / 100; });

  const textColorInp = document.createElement('input');
  textColorInp.type = 'color'; textColorInp.value = state.textColor; textColorInp.setAttribute('aria-label', 'Text color');
  textColorInp.oninput = () => { state.textColor = textColorInp.value; paintStyleControls(); scheduleRender(); };

  const swatchBtns = TEXT_SWATCHES.map((hex) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyp-swatch';
    b.style.background = hex;
    b.setAttribute('aria-label', hex);
    b.onclick = () => { haptic(); state.textColor = hex; textColorInp.value = hex; paintStyleControls(); scheduleRender(); };
    return { b, hex };
  });

  const mkToggle = (label, key) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-toggle';
    b.textContent = label;
    b.onclick = () => { haptic(); unlink(); state[key] = !state[key]; paintStyleControls(); scheduleRender(); };
    return { b, key };
  };
  const toggles = [
    mkToggle('Cover Art', 'showArt'),
    mkToggle('Song & Artist', 'showMeta'),
    mkToggle('Progress', 'showProgress'),
    mkToggle('Shadow', 'shadow'),
    mkToggle('Quotes', 'quotes'),
    mkToggle('Watermark', 'watermark'),
  ];

  const titleInput = document.createElement('input');
  titleInput.type = 'text'; titleInput.className = 'lyp-text-inp'; titleInput.placeholder = 'Custom song title (optional)';
  titleInput.oninput = () => { state.customTitle = titleInput.value; scheduleRender(); };
  const artistInput = document.createElement('input');
  artistInput.type = 'text'; artistInput.className = 'lyp-text-inp'; artistInput.placeholder = 'Custom artist (optional)';
  artistInput.oninput = () => { state.customArtist = artistInput.value; scheduleRender(); };

  const typoCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Typography & details')),
    h('div', 'lyc-row', h('label', '', 'Text effect'), inkPicker),
    fontRow,
    h('div', 'lyc-row', h('label', '', 'Align'), alignRow),
    sizeCtrl.row,
    lhCtrl.row,
    h('div', 'lyc-row', h('label', '', 'Text Color'), h('div', 'lyp-swatches', ...swatchBtns.map((x) => x.b), textColorInp)),
    h('div', 'lyp-toggles', ...toggles.map((t) => t.b)),
    h('div', 'lyp-meta-inputs', titleInput, artistInput),
  );

  const themesCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Studio themes'), syncStudioBtn),
    presetGrid,
    h('div', 'lyc-row', h('label', '', 'Lyric style'), themePicker),
    h('div', 'lyc-row', h('label', '', 'Overlay'), fxPicker),
    h('div', 'lyc-row', h('label', '', 'Instrumental break'), wavePicker),
  );
  const wordsCard = h('div', 'lyc-card', wordEditorSec,
    h('div', 'lyp-empty lyp-words-hint', 'Choose lines or enter text in Lyrics first.'));
  const tools = [
    ['Lyrics', pickerCard, 'scroll-text'], ['Themes', themesCard, 'palette'], ['Words', wordsCard, 'pen'],
    ['Type', typoCard, 'type'], ['Scene', bgCard, 'image'], ['Size', sizeCard, 'app-window'],
  ];
  const controlsCol = h('div', 'lyp-controls-col', ...tools.map(([, panel]) => panel));
  const toolbar = h('div', 'lyp-toolbar');
  toolbar.setAttribute('role', 'group');
  toolbar.setAttribute('aria-label', 'Picture tools');
  statusLine.setAttribute('role', 'status');
  stageFrame.tabIndex = 0;
  stageFrame.setAttribute('role', 'button');
  stageFrame.setAttribute('aria-label', 'Toggle full preview');
  let tool = 0;
  function showTool(index, expanded = false) {
    tool = (index + tools.length) % tools.length;
    root.classList.toggle('lyp-full', expanded);
    controlsCol.hidden = expanded;
    stageFrame.setAttribute('aria-expanded', String(expanded));
    tools.forEach(([, panel], i) => {
      panel.hidden = i !== tool;
      toolbar.children[i].setAttribute('aria-pressed', String(!expanded && i === tool));
    });
    controlsCol.scrollTop = 0;
  }
  tools.forEach(([name, , glyph], i) => {
    const b = toolButton(name, glyph);
    b.onclick = () => { haptic(); showTool(i, tool === i && !controlsCol.hidden); };
    toolbar.append(b);
  });
  stageFrame.onclick = () => {
    if (!emptyPreview.hidden && needsLyrics()) return;
    haptic();
    showTool(tool, !controlsCol.hidden);
  };
  stageFrame.onkeydown = e => {
    if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); stageFrame.click(); }
    if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') showTool(tool + (e.key === 'ArrowRight' ? 1 : -1));
  };
  bindToolSwipe(root, delta => showTool(tool + delta));
  root.append(previewCard, h('div', 'lyp-dock', dockHandle(root), controlsCol, toolbar));
  showTool(0);

  // --- Helpers ---
  function setStatus(msg) {
    statusLine.textContent = msg || '';
  }

  function currentSize() {
    if (state.useCustomSize) {
      return { w: state.customW, h: state.customH, ratio: 'Custom', name: 'Custom' };
    }
    const list = ORIENTATIONS[state.orientation]?.presets || ORIENTATIONS.vertical.presets;
    return list.find((p) => p.id === state.presetId) || list[0];
  }

  function getLinesMatrix() {
    return (state.linesText || '')
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter(Boolean)
      .map((l) => l.split(/\s+/).filter(Boolean));
  }

  function shiftLineWordStyles(lineIdx, fromWordIdx, delta) {
    const next = {};
    for (const [k, v] of Object.entries(state.wordStyles)) {
      const [li, wi] = k.split(':').map(Number);
      if (li !== lineIdx) { next[k] = v; continue; }
      if (delta < 0 && wi === fromWordIdx) continue;
      if (wi >= fromWordIdx) {
        const nw = wi + delta;
        if (nw >= 0) next[`${li}:${nw}`] = v;
      } else {
        next[k] = v;
      }
    }
    state.wordStyles = next;
  }

  function shiftLinesAfterDelete(removedLineIdx) {
    const next = {};
    for (const [k, v] of Object.entries(state.wordStyles)) {
      const [li, wi] = k.split(':').map(Number);
      if (li === removedLineIdx) continue;
      next[`${li > removedLineIdx ? li - 1 : li}:${wi}`] = v;
    }
    state.wordStyles = next;
  }

  function commitMatrix(matrix) {
    state.linesText = matrix.map((words) => words.join(' ')).filter(Boolean).join('\n');
    customTextarea.value = state.linesText;
    manualEdit = true;
    pickCount.textContent = 'Custom text';
    scheduleRender();
  }

  function paintWordBar() {
    const matrix = getLinesMatrix();
    if (!activeWord || !matrix[activeWord.lineIdx] || matrix[activeWord.lineIdx][activeWord.wordIdx] === undefined) {
      activeWord = null;
      wordBar.hidden = true;
      return;
    }
    wordBar.hidden = false;
    const curWord = matrix[activeWord.lineIdx][activeWord.wordIdx];
    if (document.activeElement !== wordInput) wordInput.value = curWord;
    const ws = state.wordStyles[`${activeWord.lineIdx}:${activeWord.wordIdx}`] || {};
    for (const { b, prop } of wordFlagBtns) b.classList.toggle('on', !!ws[prop]);
    wordColorDefaultBtn.classList.toggle('on', !ws.color);
    for (const { b, hex } of wordSwatchBtns) {
      b.classList.toggle('on', !!ws.color && ws.color.toLowerCase() === hex.toLowerCase());
    }
    if (ws.color && /^#[0-9a-f]{6}$/i.test(ws.color)) wordColorInp.value = ws.color;
  }

  function paintWordEditor() {
    const matrix = getLinesMatrix();
    wordEditorSec.hidden = matrix.length === 0;
    wordClearStylesBtn.hidden = Object.keys(state.wordStyles).length === 0;
    wordRows.replaceChildren();
    matrix.forEach((words, lineIdx) => {
      const row = h('div', 'lyp-word-row');
      row.dir = isRtlText(words.join(' ')) ? 'rtl' : 'ltr';
      row.append(h('span', 'lyp-word-lnum', String(lineIdx + 1)));
      words.forEach((word, wordIdx) => {
        const ws = state.wordStyles[`${lineIdx}:${wordIdx}`] || null;
        const isSel = !!(activeWord && activeWord.lineIdx === lineIdx && activeWord.wordIdx === wordIdx);
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'lyp-word-chip'
          + (isSel ? ' selected' : '')
          + (ws ? ' styled' : '')
          + (ws?.italic ? ' is-italic' : '')
          + (ws?.bold ? ' is-bold' : '')
          + (ws?.upper ? ' is-upper' : '');
        btn.textContent = word;
        if (!isSel && ws) {
          if (ws.bg) {
            const bg = ws.color || state.accentColor || '#a5ead7';
            btn.style.background = bg;
            btn.style.color = contrastTextFor(bg);
            btn.style.borderColor = bg;
          } else if (ws.color) {
            btn.style.color = ws.color;
          }
        }
        btn.onclick = () => {
          haptic();
          editingSpan = 1;
          if (isSel) {
            activeWord = null;
          } else {
            setFollowing(false);
            activeWord = { lineIdx, wordIdx };
          }
          paintWordEditor();
          if (activeWord) {
            wordInput.value = word;
            wordInput.focus();
            wordInput.select();
          }
        };
        row.append(btn);
      });
      wordRows.append(row);
    });
    paintWordBar();
  }

  let editingSpan = 1;
  wordInput.oninput = () => {
    if (!activeWord) return;
    const matrix = getLinesMatrix();
    const row = matrix[activeWord.lineIdx];
    if (!row || row[activeWord.wordIdx] === undefined) return;
    const parts = wordInput.value.trim().split(/\s+/).filter(Boolean);
    if (!parts.length) return;
    const delta = parts.length - editingSpan;
    row.splice(activeWord.wordIdx, editingSpan, ...parts);
    if (delta !== 0) {
      shiftLineWordStyles(activeWord.lineIdx, activeWord.wordIdx + editingSpan, delta);
      editingSpan = parts.length;
    }
    commitMatrix(matrix);
    const chipRow = wordRows.children[activeWord.lineIdx];
    const chip = chipRow?.children[activeWord.wordIdx + 1];
    if (chip) chip.textContent = parts.join(' ');
  };
  wordInput.onblur = () => {
    if (editingSpan > 1) {
      editingSpan = 1;
      paintWordEditor();
    }
  };
  wordInput.onkeydown = (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      editingSpan = 1;
      activeWord = null;
      paintWordEditor();
      wordInput.blur();
    }
  };
  wordAddBtn.onclick = () => {
    if (!activeWord) return;
    haptic();
    const matrix = getLinesMatrix();
    const row = matrix[activeWord.lineIdx];
    if (!row) return;
    const insertAt = activeWord.wordIdx + 1;
    row.splice(insertAt, 0, 'word');
    shiftLineWordStyles(activeWord.lineIdx, insertAt, 1);
    activeWord = { lineIdx: activeWord.lineIdx, wordIdx: insertAt };
    commitMatrix(matrix);
    paintWordEditor();
    wordInput.value = 'word';
    wordInput.focus();
    wordInput.select();
  };
  wordDelBtn.onclick = () => {
    if (!activeWord) return;
    haptic();
    const matrix = getLinesMatrix();
    const row = matrix[activeWord.lineIdx];
    if (!row) return;
    row.splice(activeWord.wordIdx, 1);
    if (row.length === 0) {
      matrix.splice(activeWord.lineIdx, 1);
      shiftLinesAfterDelete(activeWord.lineIdx);
      activeWord = null;
    } else {
      shiftLineWordStyles(activeWord.lineIdx, activeWord.wordIdx, -1);
      activeWord = { lineIdx: activeWord.lineIdx, wordIdx: Math.min(activeWord.wordIdx, row.length - 1) };
    }
    commitMatrix(matrix);
    paintWordEditor();
  };
  wordDoneBtn.onclick = () => {
    haptic();
    activeWord = null;
    paintWordEditor();
  };

  function syncSelectedText() {
    if (manualEdit) return;
    const prevLines = (state.linesText || '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const ordered = [...selectedIdx].sort((a, b) => a - b);
    const nextLines = ordered.map((i) => songLines[i]?.text || '').filter(Boolean);
    // Preserve word styles for lines that remain in the selection
    const nextStyles = {};
    nextLines.forEach((txt, newLi) => {
      const oldLi = prevLines.indexOf(txt);
      if (oldLi < 0) return;
      for (const [k, v] of Object.entries(state.wordStyles)) {
        const [li, wi] = k.split(':').map(Number);
        if (li === oldLi) nextStyles[`${newLi}:${wi}`] = v;
      }
    });
    state.linesText = nextLines.join('\n');
    customTextarea.value = state.linesText;
    state.wordStyles = nextStyles;
    activeWord = null;
    pickCount.textContent = ordered.length ? `${ordered.length} line${ordered.length === 1 ? '' : 's'} selected` : 'Tap a line to select';
    paintWordEditor();
  }

  function paintLinesList() {
    linesList.replaceChildren();
    if (lyricsLoading) {
      linesList.append(h('div', 'lyp-empty', 'Loading song lyrics…'));
      return;
    }
    if (instrumental) {
      linesList.append(h('div', 'lyp-empty', 'Instrumental track'));
      return;
    }
    if (!songLines.length) {
      linesList.append(h('div', 'lyp-empty', track?.title ? 'No synced/plain lyrics found for this track. Tap "Edit Text" to write your own!' : 'Play a song on your PC or choose Edit Text to write your own.'));
      return;
    }
    const ordered = [...selectedIdx].sort((a, b) => a - b);
    songLines.forEach((line, idx) => {
      if (!hasWords(line)) return;
      const pos = ordered.indexOf(idx);
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'lyp-line-item' + (pos >= 0 ? ' on' : '');
      b.dir = 'auto';
      const badge = h('span', 'lyp-line-num', pos >= 0 ? String(pos + 1) : '+');
      const txt = h('span', 'lyp-line-txt', line.text);
      b.append(badge, txt);
      b.onclick = () => {
        haptic();
        setFollowing(false);
        manualEdit = false;
        customTextarea.hidden = true;
        editToggleBtn.classList.remove('on');
        if (selectedIdx.has(idx)) selectedIdx.delete(idx);
        else selectedIdx.add(idx);
        syncSelectedText();
        paintLinesList();
        scheduleRender();
      };
      linesList.append(b);
    });
  }

  function followPlayback(force = false) {
    if (!following || manualEdit || lyricsLoading || (!media?.title && !force)) return;
    const timed = songLines[0]?.ms >= 0;
    const pos = timed ? songPosition() : 0;
    const at = timed ? lyricAt(songLines, pos) : 0;
    const cue = { lines: songLines, line: songLines[at], pos, at, next: songLines[at + 1]?.ms ?? track?.durMs };
    const rest = state.waveStyle !== 'off' && (instrumental || (timed && instrumentalGap(cue)));
    const key = at + '/' + rest;
    if (!force && key === lastCue) return;
    lastCue = key;
    state.rest = rest ? breakContext(cue) : null;
    if (songLines.length) pickCurrentLines(Math.max(0, at), false);
    else scheduleRender();
  }

  function pickCurrentLines(startAt, scroll = true) {
    if (!songLines.length) return;
    let start = startAt ?? 0;
    if (startAt == null && songLines[0].ms >= 0 && track?.title) {
      const at = lyricAt(songLines, songPosition());
      if (at >= 0) start = at;
    }
    selectedIdx.clear();
    const count = following ? ({focus:1, flash:1, brat:1, cinema:2, karaoke:2, neon:2, sing:2, vinyl:3, poster:3})[state.textStyle] || 4 : 4;
    for (let i = start; i < songLines.length && selectedIdx.size < count; i++) {
      if (hasWords(songLines[i])) selectedIdx.add(i);
    }
    manualEdit = false;
    customTextarea.hidden = true;
    editToggleBtn.classList.remove('on');
    syncSelectedText();
    paintLinesList();
    scheduleRender();
    // Scroll active item into view
    const activeEl = (scroll || following) && linesList.querySelector(".on");
    if (activeEl) {
      const item = activeEl.getBoundingClientRect(), list = linesList.getBoundingClientRect();
      if (scroll || item.top < list.top || item.bottom > list.bottom) linesList.scrollTop += item.top - list.top;
    }
  }

  pickCurrentBtn.onclick = () => { haptic(); setFollowing(false); pickCurrentLines(); };
  clearLinesBtn.onclick = () => {
    haptic(); setFollowing(false);
    selectedIdx.clear();
    state.linesText = '';
    state.wordStyles = {};
    activeWord = null;
    customTextarea.value = '';
    pickCount.textContent = 'Tap a line to select';
    paintLinesList();
    paintWordEditor();
    scheduleRender();
  };
  editToggleBtn.onclick = () => {
    haptic(); setFollowing(false);
    manualEdit = customTextarea.hidden;
    customTextarea.hidden = !manualEdit;
    editToggleBtn.classList.toggle('on', manualEdit);
    if (manualEdit) {
      customTextarea.value = state.linesText;
      customTextarea.focus();
    }
  };
  refreshLyricsBtn.onclick = () => { haptic(); loadSongLyrics(true); };

  function paintSizeControls() {
    for (const [k, b] of orientBtns) b.classList.toggle('on', state.orientation === k);
    const list = ORIENTATIONS[state.orientation]?.presets || [];
    sizeGrid.replaceChildren(...list.map((p) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'lyp-size-btn' + (!state.useCustomSize && state.presetId === p.id ? ' on' : '');
      b.append(h('strong', '', p.name), h('span', '', `${p.ratio} · ${p.w}×${p.h}`));
      b.onclick = () => {
        haptic();
        state.presetId = p.id;
        state.useCustomSize = false;
        customWInput.value = String(p.w);
        customHInput.value = String(p.h);
        paintSizeControls();
        scheduleRender();
      };
      return b;
    }));
    const sz = currentSize();
    customWInput.value = String(sz.w);
    customHInput.value = String(sz.h);
    dimBadge.textContent = `${sz.w} × ${sz.h} · ${sz.ratio}`;
  }

  function paintStyleControls() {
    themePicker.value = state.textStyle;
    wavePicker.value = state.waveStyle;
    fxPicker.value = state.fx;
    inkPicker.value = state.textFx;
    for (const [id, b] of layoutBtns) b.classList.toggle('on', state.layout === id);
    for (const [id, b] of bgBtns) b.classList.toggle('on', state.bgMode === id);
    for (const [id, b] of collageLayoutBtns) b.classList.toggle('on', state.collageLayout === id);
    collageLayoutRow.hidden = !['collage', 'video'].includes(state.bgMode);
    for (const [id, b] of fontBtns) b.classList.toggle('on', state.font === id);
    for (const [id, b] of alignBtns) b.classList.toggle('on', state.align === id);
    for (const { b, hex } of swatchBtns) b.classList.toggle('on', state.textColor.toLowerCase() === hex.toLowerCase());
    for (const { b, key } of toggles) b.classList.toggle('on', !!state[key]);
    bgColorRow.hidden = state.bgMode !== 'solid';
    blurCtrl.inp.value = String(state.blur); blurCtrl.out.textContent = `${state.blur}px`; blurCtrl.fill();
    dimCtrl.inp.value = String(state.dim); dimCtrl.out.textContent = `${state.dim}%`; dimCtrl.fill();
    zoomCtrl.inp.value = String(state.zoom); zoomCtrl.out.textContent = `${state.zoom}%`; zoomCtrl.fill();
    grainCtrl.inp.value = String(state.grain); grainCtrl.out.textContent = `${state.grain}%`; grainCtrl.fill();
    sizeCtrl.inp.value = String(state.fontSize); sizeCtrl.out.textContent = `${state.fontSize}%`; sizeCtrl.fill();
    lhCtrl.inp.value = String(Math.round(state.lineHeight * 100)); lhCtrl.out.textContent = `${Math.round(state.lineHeight * 100)}%`; lhCtrl.fill();
  }

  // Load a single exportable video frame. Never draw an opaque cross-origin
  // video onto the editing canvas: that would disable every export path.
  let stillKey = '', frameVideo, stillRequest = 0;
  function syncStill() {
    const key = state.bgMode === 'video' && track?.title ? loadedTrackKey : '';
    if (stillKey === key) return;
    const request = ++stillRequest;
    stillKey = key;
    assets.still = null;
    if (frameVideo) {
      frameVideo.onloadeddata = frameVideo.onerror = null;
      frameVideo.removeAttribute('src');
      frameVideo.load();
      frameVideo = null;
    }
    if (!key) {
      if (statusLine.textContent.includes('Canvas')) setStatus('');
      return;
    }
    const current = () => request === stillRequest && !disposed;
    const fallback = () => { if (current()) setStatus('Canvas unavailable · using artwork'); };
    setStatus('Loading Canvas still…');
    findCanvas(track, current).then(url => {
      if (!current()) return;
      if (!url) return fallback();
      const video = frameVideo = document.createElement('video');
      video.crossOrigin = 'anonymous';
      video.muted = video.playsInline = true;
      video.preload = 'auto';
      video.onerror = fallback;
      video.onloadeddata = () => {
        if (!current()) return;
        try {
          const frame = document.createElement('canvas');
          frame.width = video.videoWidth;
          frame.height = video.videoHeight;
          frame.getContext('2d').drawImage(video, 0, 0);
          assets.still = frame;
          setStatus('');
          scheduleRender();
        } catch { fallback(); }
      };
      video.src = url;
    }).catch(fallback);
  }
  let disposed = false;
  function scheduleRender() {
    if (disposed) return;
    if (rafId) return;
    rafId = requestAnimationFrame(() => {
      rafId = 0;
      if (!root.hidden) syncStill();
      if (following || state.progress == null) state.progress = track?.durMs
        ? Math.max(0, Math.min(1, mediaPosMs(track) / track.durMs)) : null;
      const sz = currentSize();
      // Render preview at crisp ~810px max edge for fast 60/120fps iOS updates (full-res export still renders full size)
      const maxPrev = 810;
      const scale = Math.min(1, maxPrev / Math.max(sz.w, sz.h));
      const pw = Math.max(1, Math.round(sz.w * scale));
      const ph = Math.max(1, Math.round(sz.h * scale));
      if (previewCanvas.width !== pw || previewCanvas.height !== ph) {
        previewCanvas.width = pw;
        previewCanvas.height = ph;
      }
      const empty = !state.rest && !state.linesText.trim();
      emptyPreview.hidden = !empty;
      previewCanvas.hidden = empty;
      stageFrame.setAttribute('aria-label', empty ? 'Add lyrics' : 'Toggle full preview');
      for (const button of [shareBtn, copyBtn, saveBtn]) {
        button.classList.toggle('needs-lyrics', empty);
        button.title = empty ? 'Choose lyrics or enter text first' : '';
      }
      renderLyricsCard(previewCanvas, state, assets, sz);
    });
  }

  async function renderFullBlob(format = state.format) {
    if (!state.rest && !state.linesText.trim()) throw new Error('Choose lines or enter text before exporting.');
    const sz = currentSize();
    const out = document.createElement('canvas');
    out.width = sz.w;
    out.height = sz.h;
    renderLyricsCard(out, state, assets, sz);
    const mime = format === 'jpeg' ? 'image/jpeg' : 'image/png';
    const quality = format === 'jpeg' ? 0.94 : undefined;
    return new Promise((resolve, reject) => {
      out.toBlob((blob) => (blob ? resolve({ blob, sz, mime }) : reject(new Error('Export failed'))), mime, quality);
    });
  }

  function buildFilename(sz) {
    const base = (state.customTitle || track?.title || 'lyrics-pic')
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '')
      .slice(0, 42) || 'lyrics-pic';
    const ext = state.format === 'jpeg' ? 'jpg' : 'png';
    return `${base}-${sz.w}x${sz.h}.${ext}`;
  }

  const isMobileTouch = () => /iPhone|iPad|iPod|Android/i.test(navigator.userAgent || '')
    || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);

  function needsLyrics() {
    if (state.rest || state.linesText.trim()) return false;
    showTool(0);
    if (customTextarea.hidden) editToggleBtn.click();
    else customTextarea.focus();
    return true;
  }
  saveBtn.onclick = async () => {
    if (needsLyrics()) return;
    haptic();
    saveBtn.disabled = true;
    setStatus('Rendering full resolution…');
    try {
      const { blob, sz, mime } = await renderFullBlob();
      const fname = buildFilename(sz);
      const file = new File([blob], fname, { type: mime });
      // On iOS / mobile PWA, native Web Share with an image file opens "Save Image" directly into Photos/Images
      if (isMobileTouch() && navigator.canShare && navigator.canShare({ files: [file] })) {
        setStatus('Tap "Save Image" to save to Photos');
        await navigator.share({
          files: [file],
          title: state.customTitle || track?.title || 'Lyrics Pic',
        });
        setStatus(`Saved ${sz.w}×${sz.h} to Images`);
      } else {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fname;
        document.body.append(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 4000);
        setStatus(`Saved ${sz.w}×${sz.h} ${state.format.toUpperCase()}`);
      }
    } catch (err) {
      if (err?.name === 'AbortError') setStatus('');
      else setStatus(err?.message || 'Could not save image');
    } finally {
      saveBtn.disabled = false;
    }
  };

  shareBtn.onclick = async () => {
    if (needsLyrics()) return;
    haptic();
    shareBtn.disabled = true;
    setStatus('Preparing share…');
    try {
      const { blob, sz, mime } = await renderFullBlob();
      const fname = buildFilename(sz);
      const file = new File([blob], fname, { type: mime });
      if (navigator.canShare && navigator.canShare({ files: [file] })) {
        await navigator.share({
          files: [file],
          title: state.customTitle || track?.title || 'Lyrics Pic',
          text: state.linesText.split('\n')[0] || '',
        });
        setStatus(`Shared ${sz.w}×${sz.h}`);
      } else {
        // Fallback to direct download
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url; a.download = fname;
        document.body.append(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 4000);
        setStatus(`Downloaded ${sz.w}×${sz.h} (Web Share unavailable here)`);
      }
    } catch (err) {
      if (err?.name === 'AbortError') setStatus('');
      else setStatus('Share cancelled or unavailable');
    } finally {
      shareBtn.disabled = false;
    }
  };

  copyBtn.onclick = async () => {
    if (needsLyrics()) return;
    haptic();
    copyBtn.disabled = true;
    setStatus('Copying image…');
    try {
      const { blob, sz } = await renderFullBlob('png');
      if (navigator.clipboard && window.ClipboardItem) {
        await navigator.clipboard.write([new window.ClipboardItem({ 'image/png': blob })]);
        setStatus(`Copied ${sz.w}×${sz.h} PNG to clipboard`);
      } else {
        setStatus('Clipboard image copy not supported in this browser');
      }
    } catch (_) {
      setStatus('Could not copy to clipboard');
    } finally {
      copyBtn.disabled = false;
    }
  };

  let lastMetaKey = '';
  function rememberTrack() {
    if (media?.title) {
      track = !media.playing && media.title === track?.title
        ? { ...media, artist: media.artist || track.artist, app: media.app || track.app,
            album: media.album || track.album, durMs: media.durMs || track.durMs, artRev: media.artRev || track.artRev }
        : media;
    } else if (track?.playing) track = { ...track, posMs: mediaPosMs(track), playing: false };
    assets.track = track;
  }
  async function syncStudioAssets() {
    rememberTrack();
    let changed = false;
    const mk = `${track?.title || ''}\n${track?.artist || ''}`;
    if (mk !== lastMetaKey) { lastMetaKey = mk; changed = true; }
    const cover = artUrlFor(track);
    if (cover !== assets.coverUrl) {
      assets.coverUrl = cover;
      assets.coverImg = null;
      const loaded = await loadImage(cover);
      if (cover !== assets.coverUrl) return false;
      assets.coverImg = loaded;
      assets.palette = extractPalette(assets.coverImg);

      changed = true;
    }
    const st = getStudioDraft?.();
    const photos = Array.isArray(st?.photos) ? st.photos : ['', '', ''];
    for (let i = 0; i < 3; i++) {
      const src = photos[i] || '';
      if (src !== assets.studioSrcs[i]) {
        assets.studioSrcs[i] = src;
        const photo = src ? await loadImage(src) : null;
        if (assets.studioSrcs[i] !== src) return changed;
        assets.studioImgs[i] = photo;
        changed = true;
      }
    }
    return changed;
  }

  async function loadSongLyrics(force = false) {
    const key = track?.title && !track.phone
      ? [track.app, track.title, track.artist, track.album, track.durMs].join('\n')
      : '';
    if (!force && key === loadedTrackKey) return;
    if (key !== loadedTrackKey) state.progress = null;
    const request = ++requestId;
    loadedTrackKey = key;
    lyricsLoading = false; instrumental = false; lastCue = ''; state.rest = null;
    songLines = []; selectedIdx.clear();
    if (following && !manualEdit) syncSelectedText();
    scheduleRender();
    if (!key) {
      songLines = [];
      selectedIdx.clear();
      paintLinesList();
      scheduleRender();
      return;
    }
    lyricsLoading = true;
    paintLinesList();
    try {
      const wq = 'widget=' + encodeURIComponent(`${ctx.page?.id || 'music'}/${ctx.w?.id || 'lyrics'}`);
      const res = await api(`/lyrics?${wq}`, 'GET', 15000);
      if (request !== requestId) return;
      lyricsLoading = false;
      if (res && res.status === 'ok') {
        const synced = res.synced ? addWordTimes(parseLrc(res.synced), res.words) : [];
        instrumental = !!res.instrumental && !synced.some(hasWords);
        if (synced.length) {
          songLines = synced;
        } else if (res.plain) {
          songLines = String(res.plain)
            .split(/\r?\n/)
            .map((t) => t.trim())
            .filter(Boolean)
            .map((text) => ({ ms: -1, text }));
        } else {
          songLines = [];
        }
      } else {
        songLines = [];
      }
      if (!manualEdit && following) {
        selectedIdx.clear();
        paintLinesList(); followPlayback(true);
      } else {
        paintLinesList();
      }
    } catch (_) {
      if (request !== requestId) return;
      lyricsLoading = false;
      songLines = [];
      paintLinesList();
    }
  }

  // Initial setup
  paintSizeControls();
  paintStyleControls();
  paintLinesList();
  syncStudioAssets().then(() => scheduleRender());

  return {
    el: root,
    syncStyle,
    rememberTrack,
    activate() {
      renderLooks();
      syncStudioAssets().then(() => scheduleRender());
      loadSongLyrics(false);
      followPlayback();
    },
    update() {
      syncStudioAssets().then((changed) => { if (changed) scheduleRender(); });
      loadSongLyrics(false);
      followPlayback();
    },
    destroy() {
      disposed = true;
      state.bgMode = null;
      syncStill();
      requestId++;
      if (rafId) cancelAnimationFrame(rafId);
    },
  };
}
