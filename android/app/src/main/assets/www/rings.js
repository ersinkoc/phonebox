// SVG gauge rings for the panel. A ring's progress is drawn as a solid arc for most themes and as a
// clipped dotted layer for the Dot matrix theme, so widgets only hand over their values.
const center = 'cx="50" cy="50"';
const maskOwnerIds = new WeakMap();
let nextMaskOwnerId = 0;

function maskOwnerSuffix(maskOwner) {
  if (!maskOwner || (typeof maskOwner !== 'object' && typeof maskOwner !== 'function')) return '';
  let id = maskOwnerIds.get(maskOwner);
  if (id === undefined) { id = ++nextMaskOwnerId; maskOwnerIds.set(maskOwner, id); }
  return '-' + id;
}

/** One ring's background, progress arcs and optional pace tick; its clip circle goes into the shared mask. */
function ringLayer({ r, pct, cls = '', style = '', tick = null, clipWidth = 9 }, mask) {
  const c = 2 * Math.PI * r;
  const off = c * (1 - Math.max(0, Math.min(100, pct)) / 100);
  const dash = `stroke-dasharray="${c.toFixed(1)}" stroke-dashoffset="${off.toFixed(1)}"`;
  let mark = '';
  if (tick) {
    const a = tick.elapsed * 2 * Math.PI;
    const pt = (rad) => [50 + Math.cos(a) * rad, 50 + Math.sin(a) * rad].map((v) => v.toFixed(1));
    const [x1, y1] = pt(tick.r1), [x2, y2] = pt(tick.r2);
    const pts = `x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"`;
    mark = `<line class="pace-outline" ${pts}/><line class="pace" ${pts}/>`;
  }
  const space = cls ? ` ${cls}` : '';
  const paint = style ? ` style="${style}"` : '';
  return {
    clip: `<circle class="fg-clip${space}" ${center} r="${r}" fill="none" stroke="#fff" stroke-width="${clipWidth}" ${dash}/>`,
    body: `<circle class="bg${space}" ${center} r="${r}"/>` +
      `<circle class="fg-dots${space}" ${center} r="${r}" mask="url(#${mask})"${paint}/>` +
      `<circle class="fg${space}" ${center} r="${r}" ${dash}${paint}/>${mark}`,
  };
}

function ringsSvg(layers, maskOwner) {
  const id = 'pbr-' + layers.map(({ r, pct }) => `${r}-${Math.max(0, Math.min(100, pct)).toFixed(1).replace('.', '_')}`).join('-') + maskOwnerSuffix(maskOwner);
  const parts = layers.map((layer) => ringLayer(layer, id));
  return `<svg viewBox="0 0 100 100"><defs><mask id="${id}">${parts.map((p) => p.clip).join('')}</mask></defs>` +
    `${parts.map((p) => p.body).join('')}</svg>`;
}

export function ringSvg(pct, elapsed, maskOwner) {
  return ringsSvg([{ r: 42, pct, tick: elapsed == null ? null : { elapsed, r1: 35, r2: 49 } }], maskOwner);
}

const METER_SWEEP = 60; // degrees from the middle of the scale to either end

/** How far the needle leans at a reading of 0 to 100: -60 degrees at the left end, 60 at the right one. */
export const needleAngle = (pct) => (Math.max(0, Math.min(100, pct || 0)) / 100 - 0.5) * 2 * METER_SWEEP;

/** The needle meter (the Gauge's Look): an arc with eleven marks and a needle that points up at half the scale. `hot`, from
    0 to 1, is where the red end of the arc begins; without it the arc has none. Drawn once: a reading only turns .nm-needle. */
export function meterSvg(hot) {
  const at = (part, r) => {
    const a = needleAngle(part * 100) * Math.PI / 180;
    return `${(50 + r * Math.sin(a)).toFixed(1)} ${(53 - r * Math.cos(a)).toFixed(1)}`;
  };
  const arc = (from, to, r) => `M${at(from, r)}A${r} ${r} 0 0 1 ${at(to, r)}`;
  let marks = '';
  for (let i = 0; i <= 10; i++) marks += `<path class="nm-mark${i % 5 ? '' : ' nm-main'}" d="M${at(i / 10, 44)}L${at(i / 10, i % 5 ? 39 : 35.5)}"/>`;
  const red = hot > 0 && hot < 1 ? `<path class="nm-hot" d="${arc(hot, 1, 46.5)}"/>` : '';
  return `<svg viewBox="0 0 100 58" aria-hidden="true"><path class="nm-arc" d="${arc(0, 1, 44)}"/>${red}${marks}` +
    '<path class="nm-needle" d="M48.4 53L49.4 12h1.2L51.6 53z"/><circle class="nm-hub" cx="50" cy="53" r="4"/></svg>';
}

// Concentric outer/inner rings with individual pace markers; SVG is rotated -90deg by CSS so 0 is 12 o'clock.
export function dualRingSvg(pct1, el1, col1, pct2, el2, col2, maskOwner) {
  // Each pace marker stays on its own ring's track (stroke 7: outer 39.5-46.5, inner 27.5-34.5).
  return ringsSvg([
    { r: 43, pct: pct1, cls: 'qr-out', style: `stroke:${col1}`, tick: el1 == null ? null : { elapsed: el1, r1: 39.5, r2: 47 }, clipWidth: 7 },
    { r: 31, pct: pct2, cls: 'qr-in', style: `stroke:${col2}`, tick: el2 == null ? null : { elapsed: el2, r1: 27.5, r2: 35 }, clipWidth: 7 },
  ], maskOwner);
}
