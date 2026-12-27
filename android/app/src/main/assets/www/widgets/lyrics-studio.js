/* Lyrics Studio: 4 live display modes (Default, Brat, Wallpaper, 3-Photo Moving Canvas) + dedicated PWA Remote Controller. */
import { API, BROWSER, api, h, haptic, media } from '../main.js';

const DEFAULT_STUDIO = {
  mode: 'default',
  speed: 'medium',
  dim: 52,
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
  const mode = ['default', 'brat', 'wallpaper', 'canvas'].includes(raw?.mode) ? raw.mode : 'default';
  const speed = ['slow', 'medium', 'fast'].includes(raw?.speed) ? raw.speed : 'medium';
  const dim = Math.max(15, Math.min(85, Number(raw?.dim ?? 52) || 52));
  const fontScale = Math.max(75, Math.min(145, Number(raw?.fontScale ?? 100) || 100));
  const offsetMs = Math.max(-3000, Math.min(3000, Number(raw?.offsetMs ?? 0) || 0));
  const arr = Array.isArray(raw?.photos) ? raw.photos : [];
  const photos = [0, 1, 2].map((i) => (typeof arr[i] === 'string' ? arr[i] : ''));
  return { mode, speed, dim, fontScale, offsetMs, photos };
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
      const next = normalizeStudio(await res.json());
      studioCache = next;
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
        resolve(c.toDataURL('image/jpeg', 0.8));
      };
      img.src = reader.result;
    };
    reader.readAsDataURL(file);
  });
}

/** Dedicated PWA Lyrics Studio Remote Controller (shown on Browser/iOS PWA instead of duplicate lyrics). */
export function createPwaLyricsController(box, ctx) {
  box.classList.add('w-lyrics-ctrl');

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

  // Mode selector (4 crisp studio modes)
  const MODES = [
    { id: 'default', name: 'Default', sub: 'Pure black studio' },
    { id: 'brat', name: 'Brat', sub: 'Kinetic word stage' },
    { id: 'wallpaper', name: 'Wallpaper', sub: 'Float over wall' },
    { id: 'canvas', name: '3-Photo Canvas', sub: '3 moving photos' },
  ];
  const modeBtns = new Map();
  const modeGrid = h('div', 'lyc-modes', ...MODES.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-mode';
    b.dataset.mode = m.id;
    b.append(h('strong', '', m.name), h('span', '', m.sub));
    b.onclick = () => { haptic(); patchStudio({ mode: m.id }); };
    modeBtns.set(m.id, b);
    return b;
  }));

  // 3-Photo Canvas slots
  const fileInput = document.createElement('input');
  fileInput.type = 'file';
  fileInput.accept = 'image/*';
  fileInput.hidden = true;
  let activeSlot = 0;
  const slotEls = [0, 1, 2].map((i) => {
    const img = document.createElement('img');
    img.alt = `Photo ${i + 1}`;
    const tag = h('span', 'lyc-slot-tag', `Photo ${i + 1}`);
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
      await patchStudio({ mode: 'canvas', photos: next });
    } catch (_) {}
  };
  const canvasBox = h('div', 'lyc-canvas-sec',
    h('div', 'lyc-sec-head', h('span', '', '3-Photo Moving Canvas'), h('small', '', 'Tap slot to customize · Auto uses song art')),
    h('div', 'lyc-slots', ...slotEls.map((s) => s.slot)),
  );

  // Speed pills
  const speedBtns = new Map();
  const speedRow = h('div', 'lyc-speed',
    ...[['slow', 'Slow'], ['medium', 'Medium'], ['fast', 'Fast']].map(([val, lbl]) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = lbl;
      b.onclick = () => { haptic(); patchStudio({ speed: val }); };
      speedBtns.set(val, b);
      return b;
    }),
  );

  // Sliders (Dim + Size + Sync Offset)
  const dimVal = h('span', '', '52%');
  const dimRange = document.createElement('input');
  dimRange.type = 'range'; dimRange.min = '15'; dimRange.max = '85'; dimRange.step = '5'; dimRange.value = '52';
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
    b.type = 'button';
    b.textContent = lbl;
    b.onclick = () => {
      haptic();
      const next = reset ? 0 : Math.max(-3000, Math.min(3000, (studioCache.offsetMs || 0) + delta));
      patchStudio({ offsetMs: next });
    };
    return b;
  };
  const offRow = h('div', 'lyc-off', mkOff('-250ms', -250), mkOff('0', 0, true), mkOff('+250ms', 250), offVal);

  // Android screen push & lock bar
  const statusEl = h('div', 'lyc-status', '');
  const sendAndroid = async (params, msg) => {
    statusEl.textContent = msg + '…';
    try {
      const r = await fetch(`${API}/browser/android-page?${new URLSearchParams(params)}`, {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'X-PhoneBox-Panel': '1' },
      });
      statusEl.textContent = r.ok ? msg + ' done.' : 'Could not reach Android.';
    } catch (_) {
      statusEl.textContent = 'Could not reach Android.';
    }
  };
  const showBtn = document.createElement('button');
  showBtn.type = 'button'; showBtn.className = 'lyc-act'; showBtn.textContent = 'Show on Android';
  showBtn.onclick = () => { haptic(); sendAndroid({ page: ctx.page?.id || 'music' }, 'Opened Lyrics on Android'); };

  let locked = false;
  const lockBtn = document.createElement('button');
  lockBtn.type = 'button'; lockBtn.className = 'lyc-act'; lockBtn.textContent = 'Lock & Hide Nav';
  lockBtn.onclick = () => {
    haptic();
    locked = !locked;
    lockBtn.classList.toggle('on', locked);
    lockBtn.textContent = locked ? 'Locked (Nav Hidden)' : 'Lock & Hide Nav';
    sendAndroid({ page: ctx.page?.id || 'music', lock: locked ? 'on' : 'off' }, locked ? 'Locked Android & hid nav' : 'Unlocked Android');
  };

  const controlsBox = h('div', 'lyc-tune',
    h('div', 'lyc-row', h('label', '', 'Motion'), speedRow),
    h('div', 'lyc-row', h('label', '', 'Dim', dimVal), dimRange),
    h('div', 'lyc-row', h('label', '', 'Size', sizeVal), sizeRange),
    h('div', 'lyc-row', h('label', '', 'Sync'), offRow),
  );

  const actionsBar = h('div', 'lyc-acts', showBtn, lockBtn);
  box.append(mediaBar, modeGrid, canvasBox, controlsBox, actionsBar, statusEl, fileInput);

  let lastArt = '';
  const paintStudio = (st) => {
    for (const [id, b] of modeBtns) b.classList.toggle('on', st.mode === id);
    for (const [id, b] of speedBtns) b.classList.toggle('on', st.speed === id);
    dimRange.value = String(st.dim); dimVal.textContent = `${st.dim}%`;
    sizeRange.value = String(st.fontScale); sizeVal.textContent = `${st.fontScale}%`;
    offVal.textContent = `${st.offsetMs > 0 ? '+' : ''}${st.offsetMs} ms`;
    canvasBox.classList.toggle('active', st.mode === 'canvas');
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

/** Android & Live-Preview 4-mode Lyrics Stage wrapper (Default | Brat | Wallpaper | 3-Photo Moving Canvas). */
export function createAndroidLyricsStudio(box, ctx, createStandard, createBrat) {
  box.classList.add('w-lyrics-studio');

  // 3-Photo Moving Canvas backdrop (only visible in mode === 'canvas')
  const ambImg = document.createElement('img');
  ambImg.className = 'ly-canv-amb'; ambImg.alt = '';
  const photoImgs = [0, 1, 2].map((i) => {
    const img = document.createElement('img');
    img.className = `ly-canv-img`;
    img.alt = '';
    const card = h('div', `ly-canv-card ly-canv-p${i + 1}`, img);
    return { card, img };
  });
  const scrim = h('div', 'ly-canv-scrim');
  const canvasLayer = h('div', 'ly-canvas-bg', ambImg, ...photoImgs.map((p) => p.card), scrim);
  canvasLayer.hidden = true;

  const host = h('div', 'ly-studio-host');
  box.append(canvasLayer, host);

  let activeMode = '';
  let activeOffset = 0;
  let inner = null;
  let lastArtKey = '';

  const syncCanvasPhotos = () => {
    const st = studioCache;
    const coverUrl = artUrlFor(media);
    const ambSrc = st.photos[0] || coverUrl;
    if (ambSrc) {
      if (ambImg.dataset.src !== ambSrc) { ambImg.dataset.src = ambSrc; ambImg.src = ambSrc; }
      ambImg.hidden = false;
    } else {
      ambImg.hidden = true;
    }
    photoImgs.forEach(({ card, img }, i) => {
      const src = st.photos[i] || coverUrl;
      if (src) {
        if (img.dataset.src !== src) { img.dataset.src = src; img.src = src; }
        card.hidden = false;
      } else {
        card.hidden = true;
      }
    });
  };

  const applyStudio = (st) => {
    const mode = st.mode || 'default';
    box.classList.remove('ly-mode-default', 'ly-mode-brat', 'ly-mode-wallpaper', 'ly-mode-canvas');
    box.classList.add('ly-mode-' + mode);
    box.dataset.lySpeed = st.speed || 'medium';
    box.style.setProperty('--ly-dim', String((st.dim ?? 52) / 100));
    box.style.setProperty('--ly-scale', String((st.fontScale ?? 100) / 100));
    canvasLayer.hidden = mode !== 'canvas';
    if (mode === 'canvas') syncCanvasPhotos();

    const baseOffset = Number(ctx.o?.offset) || 0;
    const totalOffset = baseOffset + (Number(st.offsetMs) || 0);
    const wantEngine = mode === 'brat' ? 'brat' : 'std';
    const curEngine = activeMode === 'brat' ? 'brat' : (activeMode ? 'std' : '');

    if (wantEngine !== curEngine || totalOffset !== activeOffset) {
      if (inner?.destroy) inner.destroy();
      host.replaceChildren();
      host.className = 'ly-studio-host';
      activeMode = mode;
      activeOffset = totalOffset;
      const mergedOpts = {
        ...ctx.o,
        lookup: true,
        plain: true,
        offset: totalOffset,
        theme: mode === 'brat' ? 'brat' : 'default',
        wallpaperOnly: mode === 'brat',
      };
      const innerCtx = { ...ctx, o: mergedOpts };
      if (mode === 'brat') {
        host.classList.add('w', 'card', 'w-lyrics', 'brat');
        inner = createBrat(host, innerCtx);
      } else {
        host.classList.add('w-lyrics', 'w-lyrics-inner');
        inner = createStandard(host, innerCtx);
      }
      inner?.update?.('state');
    } else {
      activeMode = mode;
    }
  };

  const onStudioEvent = (e) => applyStudio(e.detail || studioCache);
  window.addEventListener('phonebox-lyrics-studio', onStudioEvent);

  applyStudio(studioCache);
  if (!studioLoaded) fetchStudio().then((st) => applyStudio(st));

  return {
    update(kind) {
      const ak = `${media?.artRev || ''}|${media?.title || ''}`;
      if (ak !== lastArtKey) {
        lastArtKey = ak;
        if (studioCache.mode === 'canvas') syncCanvasPhotos();
      }
      inner?.update?.(kind);
    },
    destroy() {
      window.removeEventListener('phonebox-lyrics-studio', onStudioEvent);
      if (inner?.destroy) inner.destroy();
      inner = null;
    },
  };
}
