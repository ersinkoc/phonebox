/* Hybrid Lyrics Studio: true edge-to-edge fullscreen Android stage (mix any Text Style × Background Layer) + PWA Remote Controller. */
import { API, api, h, haptic, media } from '../main.js';

const DEFAULT_STUDIO = {
  mode: 'wallpaper',
  textStyle: 'classic',
  bg: 'wallpaper',
  align: 'center',
  showHeader: true,
  speed: 'medium',
  dim: 25,
  fontScale: 100,
  offsetMs: 0,
  photos: ['', '', ''],
};

let studioCache = { ...DEFAULT_STUDIO };
let studioLoaded = false;

export function getLyricsStudio() { return studioCache; }

export function applyLyricsStudioEvent(data) {
  if (!data || typeof data !== 'object') return;
  studioCache = normalizeStudio({ ...studioCache, ...data });
  studioLoaded = true;
  window.dispatchEvent(new CustomEvent('phonebox-lyrics-studio', { detail: studioCache }));
}

function normalizeStudio(raw) {
  const mode = ['default', 'brat', 'wallpaper', 'canvas'].includes(raw?.mode) ? raw.mode : 'wallpaper';
  const textStyle = ['classic', 'brat', 'focus'].includes(raw?.textStyle)
    ? raw.textStyle
    : (mode === 'brat' ? 'brat' : 'classic');
  const bg = ['wallpaper', 'black', 'canvas', 'ambient'].includes(raw?.bg)
    ? raw.bg
    : (mode === 'canvas' ? 'canvas' : mode === 'default' ? 'black' : 'wallpaper');
  const align = raw?.align === 'left' ? 'left' : 'center';
  const showHeader = raw?.showHeader !== false;
  const speed = ['off', 'slow', 'medium', 'fast'].includes(raw?.speed) ? raw.speed : 'medium';
  const dim = Math.max(0, Math.min(85, Number(raw?.dim ?? 25)));
  const fontScale = Math.max(75, Math.min(145, Number(raw?.fontScale ?? 100) || 100));
  const offsetMs = Math.max(-3000, Math.min(3000, Number(raw?.offsetMs ?? 0) || 0));
  const arr = Array.isArray(raw?.photos) ? raw.photos : [];
  const photos = [0, 1, 2].map((i) => (typeof arr[i] === 'string' ? arr[i] : ''));
  return { mode, textStyle, bg, align, showHeader, speed, dim: Number.isFinite(dim) ? dim : 25, fontScale, offsetMs, photos };
}

async function fetchStudio() {
  try {
    const res = await api('/lyrics-studio', 'GET', 8000);
    if (res && typeof res === 'object') {
      studioCache = normalizeStudio(res);
      studioLoaded = true;
      return studioCache;
    }
  } catch (_) {}
  return studioCache;
}

async function patchStudio(patch) {
  studioCache = normalizeStudio({ ...studioCache, ...patch });
  window.dispatchEvent(new CustomEvent('phonebox-lyrics-studio', { detail: studioCache }));
  try {
    const res = await fetch(API + '/lyrics-studio', {
      method: 'POST',
      credentials: 'same-origin',
      cache: 'no-store',
      headers: { 'Content-Type': 'application/json', 'X-PhoneBox-Panel': '1' },
      body: JSON.stringify(patch),
    });
    if (res.ok) {
      studioCache = normalizeStudio(await res.json());
      window.dispatchEvent(new CustomEvent('phonebox-lyrics-studio', { detail: studioCache }));
    }
  } catch (_) {}
}

function artUrlFor(m) {
  if (!m?.hasArt && !m?.artRev && !m?.title) return '';
  const tag = encodeURIComponent(String(m.artRev || `${m.app || ''}:${m.title || ''}:${m.artist || ''}`));
  return `${API}/art?t=${tag}`;
}

/** Resize an uploaded image file client-side into a compact 480px JPEG data URI. */
function resizePhotoFile(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onerror = () => reject(new Error('Could not read image.'));
    reader.onload = () => {
      const img = new Image();
      img.onerror = () => reject(new Error('Invalid image file.'));
      img.onload = () => {
        const max = 480;
        const scale = Math.min(1, max / Math.max(img.width || 1, img.height || 1));
        const cw = Math.max(1, Math.round(img.width * scale));
        const ch = Math.max(1, Math.round(img.height * scale));
        const c = document.createElement('canvas');
        c.width = cw; c.height = ch;
        c.getContext('2d').drawImage(img, 0, 0, cw, ch);
        resolve(c.toDataURL('image/jpeg', 0.82));
      };
      img.src = reader.result;
    };
    reader.readAsDataURL(file);
  });
}

/** Dedicated PWA Hybrid Lyrics Studio Remote Controller (shown on iPhone/Web PWA instead of duplicate lyrics). */
export function createPwaLyricsController(box, ctx) {
  box.classList.add('w-lyrics-ctrl');

  // 1. Hero Now Playing card + media controls
  const artImg = document.createElement('img');
  artImg.className = 'lyc-art';
  artImg.alt = '';
  const trackTitle = h('div', 'lyc-title', 'Nothing playing');
  const trackArtist = h('div', 'lyc-artist', 'Play a song on your PC');
  const mkMediaBtn = (label, action, svgPath) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-mbtn';
    b.setAttribute('aria-label', label);
    b.innerHTML = `<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round">${svgPath}</svg>`;
    b.onclick = () => {
      haptic();
      fetch(`${API}/media/${action}`, { method: 'POST', credentials: 'same-origin', headers: { 'X-PhoneBox-Panel': '1' } }).catch(() => {});
    };
    return b;
  };
  const playBtn = mkMediaBtn('Play / Pause', 'playpause', '<polygon points="6 4 20 12 6 20 6 4"/>');
  const mediaBar = h('div', 'lyc-now',
    h('div', 'lyc-art-wrap', artImg),
    h('div', 'lyc-meta', trackTitle, trackArtist),
    h('div', 'lyc-mbtns',
      mkMediaBtn('Previous', 'prev', '<polygon points="19 20 9 12 19 4 19 20"/><line x1="5" y1="19" x2="5" y2="5"/>'),
      playBtn,
      mkMediaBtn('Next', 'next', '<polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/>'),
    ),
  );

  // 2. Android Display Quick Actions (Show on Android + Lock & Hide Nav)
  const statusEl = h('div', 'lyc-status', '');
  const sendAndroid = async (params, msg) => {
    statusEl.textContent = msg + '…';
    try {
      const r = await fetch(`${API}/browser/android-page?${new URLSearchParams(params)}`, {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'X-PhoneBox-Panel': '1' },
      });
      statusEl.textContent = r.ok ? msg : 'Could not reach Android.';
    } catch (_) {
      statusEl.textContent = 'Could not reach Android.';
    }
  };
  const showBtn = document.createElement('button');
  showBtn.type = 'button'; showBtn.className = 'lyc-act primary'; showBtn.textContent = 'Show Fullscreen on Android';
  showBtn.onclick = () => { haptic(); sendAndroid({ page: ctx.page?.id || 'music' }, 'Showing Lyrics on Android'); };

  let locked = false;
  const lockBtn = document.createElement('button');
  lockBtn.type = 'button'; lockBtn.className = 'lyc-act'; lockBtn.textContent = 'Lock & Hide Nav';
  lockBtn.onclick = () => {
    haptic();
    locked = !locked;
    lockBtn.classList.toggle('on', locked);
    lockBtn.textContent = locked ? 'Locked (Nav Hidden)' : 'Lock & Hide Nav';
    sendAndroid({ page: ctx.page?.id || 'music', lock: locked ? 'on' : 'off' }, locked ? 'Locked Android & hid nav bar' : 'Unlocked Android');
  };
  const actionsBar = h('div', 'lyc-acts', showBtn, lockBtn);

  // 3. 1-Tap Hybrid Combos strip
  const COMBOS = [
    { name: 'Wall Float', patch: { textStyle: 'classic', bg: 'wallpaper', dim: 15, showHeader: true } },
    { name: 'Brat × Canvas', patch: { textStyle: 'brat', bg: 'canvas', dim: 42, speed: 'medium', showHeader: false } },
    { name: '3-Photo Studio', patch: { textStyle: 'classic', bg: 'canvas', dim: 45, speed: 'medium', showHeader: true } },
    { name: 'Focus Ambient', patch: { textStyle: 'focus', bg: 'ambient', dim: 48, speed: 'slow', showHeader: true } },
    { name: 'Pure OLED', patch: { textStyle: 'classic', bg: 'black', dim: 0, showHeader: true } },
  ];
  const comboStrip = h('div', 'lyc-combos', ...COMBOS.map((c) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-combo';
    b.textContent = c.name;
    b.onclick = () => { haptic(); patchStudio(c.patch); };
    return b;
  }));

  // 4. Hybrid Text Engine selector (mix with ANY background!)
  const TEXT_STYLES = [
    { id: 'classic', name: 'Classic', sub: 'Synced scroll' },
    { id: 'brat', name: 'Brat', sub: 'Kinetic words' },
    { id: 'focus', name: 'Focus', sub: 'Single spotlight' },
  ];
  const textBtns = new Map();
  const textGrid = h('div', 'lyc-seg3', ...TEXT_STYLES.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-tile';
    b.append(h('strong', '', m.name), h('span', '', m.sub));
    b.onclick = () => { haptic(); patchStudio({ textStyle: m.id }); };
    textBtns.set(m.id, b);
    return b;
  }));

  // 5. Hybrid Background Layer selector (mix with ANY text style!)
  const BGS = [
    { id: 'wallpaper', name: 'Wallpaper', sub: 'Fullscreen · no box' },
    { id: 'black', name: 'Pure Black', sub: 'True OLED #000' },
    { id: 'canvas', name: '3-Photo Canvas', sub: '3 moving photos' },
    { id: 'ambient', name: 'Ambient Blur', sub: 'Breathing cover art' },
  ];
  const bgBtns = new Map();
  const bgGrid = h('div', 'lyc-modes', ...BGS.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-tile';
    b.append(h('strong', '', m.name), h('span', '', m.sub));
    b.onclick = () => { haptic(); patchStudio({ bg: m.id }); };
    bgBtns.set(m.id, b);
    return b;
  }));

  // 6. 3-Photo Canvas slots
  const fileInput = document.createElement('input');
  fileInput.type = 'file';
  fileInput.accept = 'image/*';
  fileInput.hidden = true;
  let activeSlot = 0;
  const slotEls = [0, 1, 2].map((i) => {
    const img = document.createElement('img');
    img.alt = `Photo ${i + 1}`;
    const tag = h('span', 'lyc-slot-tag', `Song ${i + 1}`);
    const clear = document.createElement('button');
    clear.type = 'button';
    clear.className = 'lyc-slot-x';
    clear.textContent = '×';
    clear.title = 'Use song cover';
    clear.onclick = (e) => {
      e.stopPropagation();
      const next = [...studioCache.photos];
      next[i] = '';
      patchStudio({ photos: next });
    };
    const slot = h('div', 'lyc-slot', img, tag, clear);
    slot.onclick = () => { activeSlot = i; fileInput.value = ''; fileInput.click(); };
    return { slot, img, tag, clear };
  });
  fileInput.onchange = async () => {
    const f = fileInput.files?.[0];
    if (!f) return;
    try {
      const dataUrl = await resizePhotoFile(f);
      const next = [...studioCache.photos];
      next[activeSlot] = dataUrl;
      await patchStudio({ bg: 'canvas', photos: next });
    } catch (_) {}
  };
  const canvasBox = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', '3-Photo Canvas Slots'), h('small', '', 'Tap to pick photo · Auto = song art')),
    h('div', 'lyc-slots', ...slotEls.map((s) => s.slot)),
  );

  // 7. Hybrid Layout & Tuning Controls
  const alignBtns = new Map();
  const alignRow = h('div', 'lyc-pills', ...[['center', 'Center'], ['left', 'Left']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); patchStudio({ align: val }); };
    alignBtns.set(val, b);
    return b;
  }));

  const headerBtn = document.createElement('button');
  headerBtn.type = 'button'; headerBtn.className = 'lyc-toggle';
  headerBtn.textContent = 'Track Pill: On';
  headerBtn.onclick = () => { haptic(); patchStudio({ showHeader: !studioCache.showHeader }); };

  const speedBtns = new Map();
  const speedRow = h('div', 'lyc-pills', ...[['off', 'Still'], ['slow', 'Slow'], ['medium', 'Med'], ['fast', 'Fast']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); patchStudio({ speed: val }); };
    speedBtns.set(val, b);
    return b;
  }));

  const dimVal = h('span', '', '25%');
  const dimRange = document.createElement('input');
  dimRange.type = 'range'; dimRange.min = '0'; dimRange.max = '85'; dimRange.step = '5'; dimRange.value = '25';
  dimRange.oninput = () => { dimVal.textContent = `${dimRange.value}%`; };
  dimRange.onchange = () => patchStudio({ dim: Number(dimRange.value) });

  const sizeVal = h('span', '', '100%');
  const sizeRange = document.createElement('input');
  sizeRange.type = 'range'; sizeRange.min = '75'; sizeRange.max = '145'; sizeRange.step = '5'; sizeRange.value = '100';
  sizeRange.oninput = () => { sizeVal.textContent = `${sizeRange.value}%`; };
  sizeRange.onchange = () => patchStudio({ fontScale: Number(sizeRange.value) });

  const offVal = h('span', 'lyc-off-v', '0 ms');
  const mkOff = (lbl, delta, reset = false) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => {
      haptic();
      const next = reset ? 0 : Math.max(-3000, Math.min(3000, (studioCache.offsetMs || 0) + delta));
      patchStudio({ offsetMs: next });
    };
    return b;
  };
  const offRow = h('div', 'lyc-off', mkOff('-250', -250), mkOff('0', 0, true), mkOff('+250', 250), offVal);

  const mixCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Text Style'), h('small', '', 'Mix with any background')),
    textGrid,
    h('div', 'lyc-sec-head', h('span', '', 'Background Layer'), h('small', '', 'Edge-to-edge fullscreen')),
    bgGrid,
  );

  const tuneCard = h('div', 'lyc-card',
    h('div', 'lyc-row', h('label', '', 'Layout'), alignRow, headerBtn),
    h('div', 'lyc-row', h('label', '', 'Motion'), speedRow),
    h('div', 'lyc-row', h('label', '', 'Dim', dimVal), dimRange),
    h('div', 'lyc-row', h('label', '', 'Size', sizeVal), sizeRange),
    h('div', 'lyc-row', h('label', '', 'Sync'), offRow),
  );

  box.append(mediaBar, actionsBar, comboStrip, mixCard, canvasBox, tuneCard, statusEl, fileInput);

  let lastArt = '';
  const paintStudio = (st) => {
    for (const [id, b] of textBtns) b.classList.toggle('on', st.textStyle === id);
    for (const [id, b] of bgBtns) b.classList.toggle('on', st.bg === id);
    for (const [id, b] of alignBtns) b.classList.toggle('on', st.align === id);
    for (const [id, b] of speedBtns) b.classList.toggle('on', st.speed === id);
    headerBtn.classList.toggle('on', !!st.showHeader);
    headerBtn.textContent = st.showHeader ? 'Header: On' : 'Header: Off';
    dimRange.value = String(st.dim); dimVal.textContent = `${st.dim}%`;
    sizeRange.value = String(st.fontScale); sizeVal.textContent = `${st.fontScale}%`;
    offVal.textContent = `${st.offsetMs > 0 ? '+' : ''}${st.offsetMs} ms`;
    canvasBox.classList.toggle('active', st.bg === 'canvas');
    const coverUrl = artUrlFor(media);
    slotEls.forEach(({ img, tag, clear }, i) => {
      const custom = st.photos[i];
      const src = custom || coverUrl;
      if (src) {
        if (img.dataset.src !== src) { img.dataset.src = src; img.src = src; }
        img.hidden = false;
      } else {
        img.hidden = true;
      }
      tag.textContent = custom ? `Custom ${i + 1}` : `Song ${i + 1}`;
      clear.hidden = !custom;
    });
  };

  const paintMedia = () => {
    trackTitle.textContent = media?.title || 'Nothing playing';
    trackArtist.textContent = media?.artist || (media?.app || 'Play a song on your PC');
    const url = artUrlFor(media);
    if (url !== lastArt) {
      lastArt = url;
      if (url) { artImg.src = url; artImg.hidden = false; } else { artImg.hidden = true; }
      paintStudio(studioCache);
    }
    playBtn.innerHTML = media?.playing
      ? '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><rect x="6" y="4" width="4" height="16"/><rect x="14" y="4" width="4" height="16"/></svg>'
      : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 4 20 12 6 20 6 4"/></svg>';
  };

  const onStudioEvent = (e) => paintStudio(e.detail || studioCache);
  window.addEventListener('phonebox-lyrics-studio', onStudioEvent);

  paintMedia();
  paintStudio(studioCache);
  fetchStudio().then((st) => paintStudio(st));

  return {
    update() { paintMedia(); },
    destroy() { window.removeEventListener('phonebox-lyrics-studio', onStudioEvent); },
  };
}

/** True Fullscreen Edge-to-Edge Hybrid Android Lyrics Stage (ZERO box/border/card frame!). */
export function createAndroidLyricsStudio(box, ctx, createStandard, createBrat) {
  box.classList.add('w-lyrics-studio');
  // Strip outer page padding so Lyrics takes 100% edge-to-edge fullscreen with zero box!
  const markFullPage = () => {
    const pageEl = box.closest('.page');
    if (pageEl && (ctx.page?.widgets?.length || 1) === 1) pageEl.classList.add('page-lyrics-full');
  };
  markFullPage();
  requestAnimationFrame(markFullPage);

  // Full-bleed Ambient & 3-Photo Moving Canvas backdrop
  const ambImg = document.createElement('img');
  ambImg.className = 'ly-canv-amb'; ambImg.alt = '';
  const photoImgs = [0, 1, 2].map((i) => {
    const img = document.createElement('img');
    img.className = 'ly-canv-img';
    img.alt = '';
    const card = h('div', `ly-canv-card ly-canv-p${i + 1}`, img);
    return { card, img };
  });
  const scrim = h('div', 'ly-canv-scrim');
  const canvasLayer = h('div', 'ly-canvas-bg', ambImg, ...photoImgs.map((p) => p.card), scrim);
  canvasLayer.hidden = true;

  // Floating minimal track pill (toggleable from PWA)
  const pillArt = document.createElement('img');
  pillArt.className = 'ly-tp-art'; pillArt.alt = '';
  const pillTitle = h('span', 'ly-tp-title', '');
  const pillArtist = h('span', 'ly-tp-artist', '');
  const trackPill = h('div', 'ly-track-pill', pillArt, h('div', 'ly-tp-txt', pillTitle, pillArtist));
  trackPill.hidden = true;

  const host = h('div', 'ly-studio-host');
  box.append(canvasLayer, trackPill, host);

  let activeEngine = '';
  let activeOffset = 0;
  let inner = null;
  let lastArtKey = '';

  const syncTrackAndPhotos = () => {
    const st = studioCache;
    const coverUrl = artUrlFor(media);
    // Floating track pill
    const showPill = st.showHeader && !!media?.title;
    trackPill.hidden = !showPill;
    if (showPill) {
      pillTitle.textContent = media.title || '';
      pillArtist.textContent = media.artist || '';
      if (coverUrl) {
        if (pillArt.dataset.src !== coverUrl) { pillArt.dataset.src = coverUrl; pillArt.src = coverUrl; }
        pillArt.hidden = false;
      } else {
        pillArt.hidden = true;
      }
    }
    // Background photos (3-Photo Canvas or Ambient Blur)
    const ambSrc = st.photos[0] || coverUrl;
    if (ambSrc) {
      if (ambImg.dataset.src !== ambSrc) { ambImg.dataset.src = ambSrc; ambImg.src = ambSrc; }
      ambImg.hidden = false;
    } else {
      ambImg.hidden = true;
    }
    const show3 = st.bg === 'canvas';
    photoImgs.forEach(({ card, img }, i) => {
      const src = st.photos[i] || coverUrl;
      if (show3 && src) {
        if (img.dataset.src !== src) { img.dataset.src = src; img.src = src; }
        card.hidden = false;
      } else {
        card.hidden = true;
      }
    });
  };

  const applyStudio = (st) => {
    const textStyle = st.textStyle || 'classic';
    const bg = st.bg || 'wallpaper';
    box.classList.remove(
      'ly-bg-wallpaper', 'ly-bg-black', 'ly-bg-canvas', 'ly-bg-ambient',
      'ly-text-classic', 'ly-text-brat', 'ly-text-focus',
      'ly-align-center', 'ly-align-left'
    );
    box.classList.add('ly-bg-' + bg, 'ly-text-' + textStyle, 'ly-align-' + (st.align || 'center'));
    box.dataset.lySpeed = st.speed || 'medium';
    box.style.setProperty('--ly-dim', String((st.dim ?? 25) / 100));
    box.style.setProperty('--ly-scale', String((st.fontScale ?? 100) / 100));

    canvasLayer.hidden = !(bg === 'canvas' || bg === 'ambient');
    syncTrackAndPhotos();

    const baseOffset = Number(ctx.o?.offset) || 0;
    const totalOffset = baseOffset + (Number(st.offsetMs) || 0);
    const wantEngine = textStyle === 'brat' ? 'brat' : 'std';

    if (wantEngine !== activeEngine || totalOffset !== activeOffset) {
      if (inner?.destroy) inner.destroy();
      host.replaceChildren();
      host.className = 'ly-studio-host';
      activeEngine = wantEngine;
      activeOffset = totalOffset;
      const mergedOpts = {
        ...ctx.o,
        lookup: true,
        plain: true,
        offset: totalOffset,
        theme: textStyle === 'brat' ? 'brat' : 'default',
        wallpaperOnly: textStyle === 'brat',
      };
      const innerCtx = { ...ctx, o: mergedOpts };
      if (textStyle === 'brat') {
        host.classList.add('w', 'card', 'w-lyrics', 'brat');
        inner = createBrat(host, innerCtx);
      } else {
        host.classList.add('w-lyrics', 'w-lyrics-inner');
        inner = createStandard(host, innerCtx);
      }
      inner?.update?.('state');
    }
  };

  const onStudioEvent = (e) => applyStudio(e.detail || studioCache);
  window.addEventListener('phonebox-lyrics-studio', onStudioEvent);

  applyStudio(studioCache);
  if (!studioLoaded) fetchStudio().then((st) => applyStudio(st));

  return {
    update(kind) {
      const ak = `${media?.artRev || ''}|${media?.title || ''}|${media?.artist || ''}`;
      if (ak !== lastArtKey) {
        lastArtKey = ak;
        syncTrackAndPhotos();
      }
      inner?.update?.(kind);
    },
    destroy() {
      const pageEl = box.closest('.page');
      if (pageEl) pageEl.classList.remove('page-lyrics-full');
      window.removeEventListener('phonebox-lyrics-studio', onStudioEvent);
      if (inner?.destroy) inner.destroy();
      inner = null;
    },
  };
}
