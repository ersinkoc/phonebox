// Apple Liquid Glass zero-jank tap feedback (theme-liquid-glass.css).
// - Zero scroll listeners, zero pointermove listeners, zero layout reads (getBoundingClientRect), zero CSS custom
//   property mutations (--lg-px/--lg-py/--lg-ax), and zero idle work so page swipes stay locked at native compositor
//   FPS even on low-end Android WebView GPUs (PowerVR GE8322 / Helio P35).
// - Applies a lightweight .lg-active tap-press highlight only on interactive glass controls (never static widget cards),
//   clears immediately on pointerup/pointercancel/blur, tears down cleanly on setLiquidGlassMotion(false), and bypasses
//   completely under prefers-reduced-motion: reduce, body.e-ink, or html.safe-gfx.
// Targets Chromium 80+ (no logical assignment, private methods, static blocks, regex lookbehind, or :is()/:where()).

let active = false;
let activeEl = null;

const reduce = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;

const TARGET_SELECTOR =
  '.key, .proc, .ap-btn, .nv-btn, .ps-btn, .ov-tile, .deck-button, .deck-hold, .radio-card';

function isDisabled() {
  if (reduce && reduce.matches) return true;
  if (document.body && document.body.classList.contains('e-ink')) return true;
  if (document.documentElement && document.documentElement.classList.contains('safe-gfx')) return true;
  return false;
}

function clearActive() {
  if (activeEl) {
    activeEl.classList.remove('lg-active');
    activeEl = null;
  }
}

function onPointerDown(e) {
  if (!active || isDisabled()) {
    clearActive();
    return;
  }
  const node = e.target;
  const target = node && typeof node.closest === 'function' ? node.closest(TARGET_SELECTOR) : null;
  if (!target) {
    clearActive();
    return;
  }
  if (activeEl && activeEl !== target) activeEl.classList.remove('lg-active');
  target.classList.add('lg-active');
  activeEl = target;
}

function onReducedMotionChange() {
  if (isDisabled()) clearActive();
}

export function setLiquidGlassMotion(on) {
  const next = Boolean(on);
  if (next === active) return;
  active = next;

  if (active) {
    document.addEventListener('pointerdown', onPointerDown, { passive: true });
    document.addEventListener('pointerup', clearActive, { passive: true });
    document.addEventListener('pointercancel', clearActive, { passive: true });
    window.addEventListener('blur', clearActive);
    if (reduce) {
      if (reduce.addEventListener) reduce.addEventListener('change', onReducedMotionChange);
      else if (reduce.addListener) reduce.addListener(onReducedMotionChange);
    }
    return;
  }

  document.removeEventListener('pointerdown', onPointerDown);
  document.removeEventListener('pointerup', clearActive);
  document.removeEventListener('pointercancel', clearActive);
  window.removeEventListener('blur', clearActive);
  if (reduce) {
    if (reduce.removeEventListener) reduce.removeEventListener('change', onReducedMotionChange);
    else if (reduce.removeListener) reduce.removeListener(onReducedMotionChange);
  }
  clearActive();
}
