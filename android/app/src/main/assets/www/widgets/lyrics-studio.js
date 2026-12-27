/* Hybrid Lyrics Studio: true edge-to-edge fullscreen Android stage + scrollable PWA Studio Controller with Live Preview, Lyrics Pic Studio & Apply. */
import { API, api, h, haptic, media } from '../main.js';
import { createLyricsCardStudio } from './lyrics-card.js';

const DEFAULT_STUDIO = {
  mode: 'wallpaper',
  textStyle: 'classic',
  bg: 'wallpaper',
  align: 'center',
  showHeader: true,
  showSideArt: false,
  canvasLayout: 'drift',
  speed: 'medium',
  dim: 25,
  fontScale: 100,
  offsetMs: 0,
  photos: ['', '', ''],
  waveStyle: 'bars', waveColor: '#a5ead7', waveSpeed: 'medium', waveSize: 100,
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
  const bg = ['wallpaper', 'black', 'canvas', 'ambient', 'video'].includes(raw?.bg)
    ? raw.bg
    : (mode === 'canvas' ? 'canvas' : mode === 'default' ? 'black' : 'wallpaper');
  const align = raw?.align === 'left' ? 'left' : 'center';
  const showHeader = raw?.showHeader !== false;
  const showSideArt = raw?.showSideArt === true;
  const canvasLayout = raw?.canvasLayout === 'triptych' ? 'triptych' : 'drift';
  const speed = ['off', 'slow', 'medium', 'fast'].includes(raw?.speed) ? raw.speed : 'medium';
  const dim = Math.max(0, Math.min(85, Number(raw?.dim ?? 25)));
  const fontScale = Math.max(75, Math.min(145, Number(raw?.fontScale ?? 100) || 100));
  const offsetMs = Math.max(-3000, Math.min(3000, Number(raw?.offsetMs ?? 0) || 0));
  const arr = Array.isArray(raw?.photos) ? raw.photos : [];
  const photos = [0, 1, 2].map((i) => (typeof arr[i] === 'string' ? arr[i] : ''));
  const waveStyle = ['off', 'bars', 'dots', 'ripple'].includes(raw?.waveStyle) ? raw.waveStyle : 'bars';
  const waveColor = /^#[a-f0-9]{6}$/i.test(raw?.waveColor) ? raw.waveColor.toLowerCase() : '#a5ead7';
  const waveSpeed = ['slow', 'medium', 'fast'].includes(raw?.waveSpeed) ? raw.waveSpeed : 'medium';
  const waveSize = Math.min(150, Math.max(50, Math.round(Number(raw?.waveSize) || 100)));
  return { waveStyle, waveColor, waveSpeed, waveSize, mode, textStyle, bg, align, showHeader, showSideArt, canvasLayout, speed, dim: Number.isFinite(dim) ? dim : 25, fontScale, offsetMs, photos };
}

function sameStudio(a, b) {
  if (!a || !b) return false;
  return a.textStyle === b.textStyle && a.bg === b.bg && a.align === b.align
    && a.showHeader === b.showHeader && a.showSideArt === b.showSideArt && a.canvasLayout === b.canvasLayout && a.speed === b.speed && a.dim === b.dim
    && a.fontScale === b.fontScale && a.offsetMs === b.offsetMs
    && a.waveStyle === b.waveStyle && a.waveColor === b.waveColor && a.waveSpeed === b.waveSpeed && a.waveSize === b.waveSize
    && a.photos[0] === b.photos[0] && a.photos[1] === b.photos[1] && a.photos[2] === b.photos[2];
}

async function fetchStudio() {
  try {
    const previous = studioCache;
    const res = await api('/lyrics-studio', 'GET', 8000);
    if (previous === studioCache && res && typeof res === 'object') {
      studioCache = normalizeStudio(res);
      studioLoaded = true;
      return studioCache;
    }
  } catch (_) {}
  return studioCache;
}

async function pushStudioToAgent(fullState) {
  const res = await fetch(API + '/lyrics-studio', {
    method: 'POST',
    credentials: 'same-origin',
    cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-PhoneBox-Panel': '1' },
    body: JSON.stringify(normalizeStudio(fullState)),
  });
  if (res.ok) {
    studioCache = normalizeStudio(await res.json());
    studioLoaded = true;
    window.dispatchEvent(new CustomEvent('phonebox-lyrics-studio', { detail: studioCache }));
  }
  return res.ok;
}

function artUrlFor(m) {
  if (!m?.hasArt && !m?.artRev && !m?.title) return '';
  const tag = encodeURIComponent(String(m.artRev || `${m.app || ''}:${m.title || ''}:${m.artist || ''}`));
  return `${API}/art?t=${tag}`;
}

// Prefer explicit gap markers and timed word endings. Estimate only when a long break is left.
function hasWords(line) {
  return !!line?.text?.trim() && !/^(?:[♪♫♬\s]+|\[(?:instrumental|music|interlude|solo)\])$/i.test(line.text.trim());
}

function breakContext({ lines = [], at = -1 }) {
  function nearest(i, step) {
    while (i >= 0 && i < lines.length) {
      if (hasWords(lines[i])) return lines[i].text.trim();
      i += step;
    }
    return '';
  }
  return [nearest(at, -1), nearest(at + 1, 1)];
}

function instrumentalGap(state) {
  if (!state) return false;
  if (state.instrumental) return true;
  const { line, pos, next, cues } = state;
  if (!Number.isFinite(pos)) return false;
  if (!hasWords(line)) return true;
  const pieces = line.pieces || cues;
  const last = pieces?.[pieces.length - 1];
  const end = last?.at ?? last?.ms;
  if (Number.isFinite(end) && end >= line.ms) {
    const boundary = end + (last.text?.trim() ? 1300 : 0);
    return pos >= boundary && next - boundary >= 650;
  }
  const hold = Math.max(4800, Math.min(14000, line.text.trim().split(/\s+/).length * 560 + 1300));
  return next - line.ms >= hold + 2400 && pos - line.ms >= hold;
}

function makeWave() {
  const wave = h('div', 'ly-wave');
  wave.setAttribute('aria-hidden', 'true');
  wave.hidden = true;
  for (let i = 0; i < 31; i++) {
    const bar = h('i');
    bar.style.setProperty('--phase', String(-i / 13));
    bar.style.setProperty('--amp', String(.22 + .78 * Math.sin(Math.PI * i / 30)));
    wave.append(bar);
  }
  return wave;
}

function paintWave(wave, st, show, playing) {
  const visible = show && st.waveStyle !== 'off';
  wave.hidden = !visible;
  if (!visible) return;
  wave.classList.toggle('paused', !playing || document.hidden);
  const signature = [st.waveStyle, st.waveColor, st.waveSpeed, st.waveSize].join('/');
  if (wave.dataset.settings === signature) return;
  wave.dataset.settings = signature;
  wave.dataset.type = st.waveStyle;
  wave.style.color = st.waveColor;
  wave.style.setProperty('--period', { slow: '2.1s', medium: '1.25s', fast: '.76s' }[st.waveSpeed]);
  wave.style.setProperty('--scale', String(st.waveSize / 100));
}

function updateGap(host, wave, engine, st) {
  const state = st.waveStyle !== 'off' && engine?.gapState?.();
  const gap = instrumentalGap(state);
  if (gap) {
    if (!wave.contextLines) {
      wave.contextLines = ['previous', 'next'].map(side => {
        const row = h('div', 'ly-break-line ' + side);
        row.dir = 'auto';
        return row;
      });
      wave.after(...wave.contextLines);
    }
    breakContext(state).forEach((text, i) => {
      const row = wave.contextLines[i];
      if (row.textContent !== text) row.textContent = text;
    });
  }
  host.classList.toggle('ly-instrumental', gap);
  paintWave(wave, st, gap, media?.playing);
}

// A title is never enough to identify a recording. Only use the authenticated player's track URI,
// with tolerant normalization for punctuation, featured-artist suffixes, and artist list separators.
function matchingTrack(song, track) {
  const norm = v => String(v || '')
    .normalize('NFC')
    .replace(/[\u2018\u2019\u2032]/g, "'")
    .replace(/[\u201C\u201D]/g, '"')
    .replace(/[\u2013\u2014]/g, '-')
    .trim()
    .toLowerCase()
    .replace(/\s+/g, ' ');
  const baseTitle = v => norm(v).replace(/\s*[\(\[](?:feat\.?|ft\.?|with|remaster(?:ed)?|radio edit|explicit|clean|deluxe|version)[^\)\]]*[\)\]]/gi, '').replace(/\s+-\s+(?:remaster(?:ed)?|radio edit|single version|bonus track).*$/i, '').trim();
  const splitArtists = v => norm(v).split(/\s*(?:,|;|•|·|\||&|\bx\b|\bfeat\.?\b|\bft\.?\b)\s*/i).map(s => s.trim()).filter(Boolean);

  const id = /^(?:spotify:track:)?([a-zA-Z0-9]{22})$/.exec(track?.uri || track?.id || '')?.[1];
  const tName = track?.name || track?.title || '';
  if (!id || !song?.title || !tName) return '';
  if (norm(tName) !== norm(song.title) && baseTitle(tName) !== baseTitle(song.title)) return '';
  const tArtist = Array.isArray(track?.artists) ? track.artists.map(a => a?.name || a).join(', ') : (track?.artist || '');
  if (song.artist && tArtist) {
    const sa = splitArtists(song.artist);
    const ta = splitArtists(tArtist);
    const overlap = sa.some(a => ta.includes(a));
    if (!overlap && norm(song.artist) !== norm(tArtist)) return '';
  }
  const dur = Number(track?.durationMs || track?.duration_ms || 0);
  if (song.durMs && dur && Math.abs(song.durMs - dur) > 4000) return '';
  return id;
}

async function findCanvas(song, current) {
  const player = await api('/controls/spotify/panel/player', 'GET', 12000).catch(() => null);
  if (!current()) return '';
  let id = matchingTrack(song, player?.track);
  if (!id) {
    const state = await api('/controls/spotify/state', 'GET', 10000).catch(() => null);
    id = matchingTrack(song, state?.current);
  }
  if (!id || !current()) return '';
  let result;
  if (location.hostname === 'appassets.androidplatform.net') {
    result = await api('/lyrics-studio/device-canvas/' + id, 'GET', 8500).catch(() => null);
  }
  if (current() && !result?.url) {
    result = await api('/lyrics-studio/canvas/' + id, 'GET', 8500).catch(() => null);
  }
  if (result?.id !== id || !result.url) return '';
  const url = new URL(result.url);
  return url.origin === 'https://canvaz.scdn.co' && !url.username && !url.password &&
    url.pathname.toLowerCase().endsWith('.mp4') ? url.href : '';
}

function videoLayer(parent, before, caption) {
  const mkVid = (cls) => {
    const v = document.createElement('video');
    v.className = 'ly-video ' + cls;
    v.muted = v.defaultMuted = v.loop = v.playsInline = v.autoplay = true;
    v.preload = 'auto';
    v.setAttribute('muted', '');
    v.setAttribute('playsinline', '');
    v.setAttribute('webkit-playsinline', '');
    v.setAttribute('autoplay', '');
    v.setAttribute('loop', '');
    v.disablePictureInPicture = true;
    v.setAttribute('aria-hidden', 'true');
    return v;
  };
  const video = mkVid('ly-video-main');
  const sideL = mkVid('ly-video-side ly-video-l');
  const sideR = mkVid('ly-video-side ly-video-r');
  const sides = [sideL, sideR];
  const cover = document.createElement('img');
  cover.className = 'ly-video-cover';
  cover.alt = '';
  cover.hidden = true;
  parent.insertBefore(cover, before);
  parent.insertBefore(sideL, before);
  parent.insertBefore(video, before);
  parent.insertBefore(sideR, before);
  let key = '', generation = 0, enabled = false, triptych = false, visible = true, speed = 'medium', disposed = false;
  let pending = false, failed = false, timer, retries = 0;
  const note = text => { if (caption && caption.textContent !== text) caption.textContent = text; };
  function clearSides() {
    for (const s of sides) {
      s.pause();
      s.classList.remove('ready');
      if (s.hasAttribute('src')) { s.removeAttribute('src'); s.load(); }
    }
  }
  function syncSides() {
    const url = video.getAttribute('src');
    if (!enabled || !triptych || failed || !url || !video.classList.contains('ready')) {
      clearSides();
      return;
    }
    const rate = speed === 'slow' ? 0.65 : speed === 'fast' ? 1.35 : 1;
    for (const s of sides) {
      if (s.getAttribute('src') !== url) {
        s.src = url;
        s.load();
      }
      if (s.playbackRate !== rate) s.playbackRate = rate;
      s.classList.add('ready');
      if (!visible || document.hidden || !media?.playing) {
        s.pause();
      } else if (s.paused) {
        try { if (Number.isFinite(video.currentTime)) s.currentTime = video.currentTime; } catch (_) {}
        s.play().catch(() => {});
      }
    }
  }
  function reset() {
    generation++;
    clearTimeout(timer);
    pending = failed = false;
    video.pause();
    video.classList.remove('ready');
    if (video.hasAttribute('src')) { video.removeAttribute('src'); video.load(); }
    clearSides();
  }
  function fallback() {
    if (disposed || failed) return;
    failed = true;
    clearTimeout(timer);
    if (retries < 2) {
      timer = setTimeout(() => {
        if (disposed) return;
        reset();
        sync();
      }, ++retries * 15000);
    }
    cover.hidden = !cover.hasAttribute('src');
    video.classList.remove('ready');
    clearSides();
    note('Cover art');
  }
  function markReady() {
    if (!failed && video.hasAttribute('src')) {
      clearTimeout(timer);
      video.classList.add('ready');
      cover.hidden = true;
      syncSides();
      note(media?.playing ? (triptych ? 'Canvas · 3 Side' : 'Spotify Canvas') : 'Canvas paused');
    }
  }
  function tryPlay() {
    if (disposed || failed || !video.hasAttribute('src') || !visible || document.hidden || !media?.playing) return;
    const rate = speed === 'slow' ? 0.65 : speed === 'fast' ? 1.35 : 1;
    if (video.playbackRate !== rate) video.playbackRate = rate;
    const epoch = generation;
    if (video.paused) video.play().then(markReady).catch(err => {
      if (epoch === generation && err?.name !== 'AbortError' && err?.name !== 'NotAllowedError') fallback();
    });
    syncSides();
  }
  video.onerror = () => { if (video.hasAttribute('src')) fallback(); };
  video.onloadeddata = () => { markReady(); tryPlay(); };
  video.oncanplay = () => { tryPlay(); };
  video.onplaying = () => { markReady(); };
  function sync() {
    if (disposed) return;
    const next = enabled && media?.title && speed !== 'off'
      ? JSON.stringify([media.app, media.title, media.artist, media.album]) : '';
    if (key !== next) { reset(); retries = 0; key = next; }
    const art = enabled ? artUrlFor(media) : '';
    if (art && cover.getAttribute('src') !== art) cover.src = art;
    cover.hidden = !art || video.classList.contains('ready');
    if (!key) { clearSides(); note(speed === 'off' ? 'Motion off' : 'Cover art'); return; }
    if (!visible || document.hidden) {
      video.pause();
      for (const s of sides) s.pause();
      return;
    }
    if (failed) { note('Cover art'); return; }
    if (pending) return;
    if (!video.hasAttribute('src')) {
      pending = true;
      note('Checking Canvas…');
      const song = { ...media }, epoch = generation;
      const current = () => !disposed && epoch === generation;
      timer = setTimeout(async () => {
        if (!current()) return;
        if (!visible || document.hidden) { pending = false; return; }
        const url = await findCanvas(song, current).catch(() => '');
        if (!current()) return;
        pending = false;
        if (!url) { fallback(); return; }
        video.src = url;
        video.load();
        timer = setTimeout(() => {
          if (current() && visible && !document.hidden && !video.classList.contains('ready')) fallback();
        }, 12000);
        sync();
      }, 450);
      return;
    }
    if (!media?.playing) {
      video.pause();
      for (const s of sides) s.pause();
      note(video.classList.contains('ready') ? 'Canvas paused' : 'Paused');
      return;
    }
    tryPlay();
  }
  const observer = new IntersectionObserver(entries => {
    const entry = entries[entries.length - 1];
    visible = entry ? (entry.isIntersecting || !parent.hidden) : true;
    sync();
  }, { threshold: 0.01 });
  observer.observe(parent);
  document.addEventListener('visibilitychange', sync);
  return {
    update(st) {
      enabled = st.bg === 'video';
      triptych = st.canvasLayout === 'triptych';
      speed = st.speed || 'medium';
      if (enabled && !parent.hidden) visible = true;
      sync();
      syncSides();
    },
    destroy() {
      disposed = true;
      observer.disconnect();
      document.removeEventListener('visibilitychange', sync);
      video.onerror = video.onplaying = video.onloadeddata = video.oncanplay = null;
      reset();
    },
  };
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

/** Dedicated PWA Hybrid Lyrics Studio Remote Controller with smooth scrolling, Live Preview, button thumbnails, and Apply bar. */
export function createPwaLyricsController(box, ctx, createStandard, createBrat) {
  box.classList.add('w-lyrics-ctrl');

  let draft = normalizeStudio(studioCache);
  let dirty = false;
  let applying = false;

  //Dedicated inner scroll container so iOS Safari scrolls buttery-smooth inside #pager > .page .w (which has overflow:hidden)
  const scroller = h('div', 'lyc-scroll');

  // 1. Compact Now Playing bar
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
    b.innerHTML = `<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round">${svgPath}</svg>`;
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

  // 2. LIVE 16:9 Mini Android Screen Preview + Apply Dock
  const pvAmb = document.createElement('img'); pvAmb.className = 'lyc-pv-amb'; pvAmb.alt = '';
  const pvCards = [0, 1, 2].map((i) => {
    const im = document.createElement('img'); im.alt = '';
    const c = h('div', `lyc-pv-card p${i + 1}`, im);
    return { c, im };
  });
  const pvScrim = h('div', 'lyc-pv-scrim');
  const pvHeadArt = document.createElement('img'); pvHeadArt.alt = '';
  const pvHeadTxt = h('span', '', 'Song · Artist');
  const pvHeader = h('div', 'lyc-pv-hdr', pvHeadArt, pvHeadTxt);
  const pvStateTag = h('span', 'lyc-pv-tag', 'LIVE');
  const pvSideImg = document.createElement('img'); pvSideImg.className = 'lyc-pv-side-img'; pvSideImg.alt = '';
  const pvSideTitle = h('div', 'lyc-pv-side-t', 'Song Title');
  const pvSideArtist = h('div', 'lyc-pv-side-a', 'Artist');
  const pvSide = h('div', 'lyc-pv-side', pvSideImg, pvSideTitle, pvSideArtist);
  pvSide.hidden = true;
  const pvLines = h('div', 'lyc-pv-lines');
  const pvBody = h('div', 'lyc-pv-body', pvSide, pvLines);
  const pvScreen = h('div', 'lyc-pv-screen', pvAmb, ...pvCards.map((x) => x.c), pvScrim, pvHeader, pvStateTag, pvBody);

  const caption = h('span', 'lyc-video-caption');
  const movie = videoLayer(pvScreen, pvScrim, caption);
  const pvStageSideImg = document.createElement('img'); pvStageSideImg.className = 'ly-side-img'; pvStageSideImg.alt = '';
  const pvStageSideTitle = h('div', 'ly-side-title', '');
  const pvStageSideArtist = h('div', 'ly-side-artist', '');
  const pvStageSide = h('div', 'ly-side-art', pvStageSideImg, pvStageSideTitle, pvStageSideArtist);
  pvStageSide.hidden = true;
  const stage = h('div', 'ly-studio-host');
  const viewerWave = makeWave();
  const stageLyricsCol = h('div', 'ly-lyrics-col', stage, viewerWave);
  const stageWrap = h('div', 'ly-stage-wrap', pvStageSide, stageLyricsCol);
  const expand = document.createElement('button');
  expand.className = 'lyc-expand';
  expand.type = 'button';
  const setExpandLabel = (open) => {
    expand.innerHTML = open
      ? '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M18 6 6 18M6 6l12 12"/></svg><span>Close</span>'
      : '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="15 3 21 3 21 9"/><polyline points="9 21 3 21 3 15"/><line x1="21" y1="3" x2="14" y2="10"/><line x1="3" y1="21" x2="10" y2="14"/></svg><span>Full Screen</span>';
  };
  setExpandLabel(false);
  pvScreen.append(caption, stageWrap, expand);
  let viewer, viewerKey;
  const onEscKey = (e) => { if (e.key === 'Escape' && viewer) stopViewer(); };
  function stopViewer() {
    if (document.fullscreenElement === box) document.exitFullscreen().catch(() => {});
    viewer?.destroy?.();
    viewer = null;
    stage.replaceChildren();
    viewerWave.hidden = true;
    box.classList.remove('lyc-viewing');
    document.body.classList.remove('lyrics-only', 'pb-lyrics-fullscreen');
    document.removeEventListener('keydown', onEscKey);
    setExpandLabel(false);
  }
  expand.onclick = () => {
    if (viewer) { stopViewer(); return; }
    viewerKey = draft.textStyle + ':' + draft.offsetMs;
    const brat = draft.textStyle === 'brat';
    stage.className = 'ly-studio-host w-lyrics ' + (brat ? 'w card brat' : 'w-lyrics-inner');
    box.classList.add('lyc-viewing');
    document.body.classList.add('lyrics-only', 'pb-lyrics-fullscreen');
    document.addEventListener('keydown', onEscKey);
    scroller.scrollTop = 0;
    setExpandLabel(true);
    if (document.fullscreenEnabled && box.requestFullscreen) {
      box.requestFullscreen().then(() => {
        if (document.fullscreenElement === box && viewer) return screen.orientation?.lock?.('landscape');
      }).catch(() => {});
    }
    viewer = (brat ? createBrat : createStandard)(stage, { ...ctx, o: {
      ...ctx.o, style: 'list', wallpaperOnly: brat, theme: brat ? 'brat' : 'default',
      offset: (Number(ctx.o?.offset) || 0) + draft.offsetMs,
    } });
    viewer.update?.('state');
    updateGap(stage, viewerWave, viewer, draft);
  };

  const applyBtn = document.createElement('button');
  applyBtn.type = 'button';
  applyBtn.className = 'lyc-apply-btn';
  applyBtn.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg><span>Applied on Android</span>';

  const resetBtn = document.createElement('button');
  resetBtn.type = 'button';
  resetBtn.className = 'lyc-reset-btn';
  resetBtn.textContent = 'Revert';
  resetBtn.hidden = true;

  const statusEl = h('span', 'lyc-status', '');
  statusEl.setAttribute('role', 'status');

  const sendAndroid = async (params, msg) => {
    statusEl.textContent = msg + '…';
    try {
      const r = await fetch(`${API}/browser/android-page?${new URLSearchParams(params)}`, {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'X-PhoneBox-Panel': '1' },
      });
      statusEl.textContent = r.ok ? msg : 'Android unreachable';
      return r.ok;
    } catch (_) {
      statusEl.textContent = 'Android unreachable';
    }
  };

  const openAndroidBtn = document.createElement('button');
  openAndroidBtn.type = 'button';
  openAndroidBtn.className = 'lyc-act';
  openAndroidBtn.innerHTML = '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><rect x="5" y="2" width="14" height="20" rx="3"/><line x1="10" y1="18" x2="14" y2="18"/></svg><span>Open on Android</span>';
  openAndroidBtn.onclick = () => { haptic(); sendAndroid({ page: ctx.page?.id || 'music' }, 'Opened on Android'); };

  let locked = false;
  const lockBtn = document.createElement('button');
  lockBtn.type = 'button';
  lockBtn.className = 'lyc-act';
  const paintLockBtn = () => {
    lockBtn.classList.toggle('on', locked);
    lockBtn.innerHTML = locked
      ? '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/></svg><span>Nav Locked</span>'
      : '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 7.5-1.9"/></svg><span>Lock & Hide Nav</span>';
  };
  paintLockBtn();
  lockBtn.onclick = async () => {
    haptic();
    lockBtn.disabled = true;
    const ok = await sendAndroid({ page: ctx.page?.id || 'music', lock: locked ? 'off' : 'on' },
      locked ? 'Unlocked' : 'Locked & nav hidden');
    if (ok) locked = !locked;
    paintLockBtn();
    lockBtn.disabled = false;
  };

  const applyRow = h('div', 'lyc-apply-row', applyBtn, resetBtn);
  const actionsBar = h('div', 'lyc-acts', openAndroidBtn, lockBtn);
  const previewCard = h('div', 'lyc-pv-wrap', pvScreen, applyRow, statusEl);

  const setDraft = (patch) => {
    statusEl.textContent = "";
    draft = normalizeStudio({ ...draft, ...patch });
    dirty = !sameStudio(draft, studioCache);
    paintDraft();
  };

  applyBtn.onclick = async () => {
    if (applying || !dirty) return;
    haptic();
    applying = true;
    resetBtn.disabled = true;
    applyBtn.disabled = true;
    applyBtn.querySelector('span').textContent = 'Applying…';
    try {
      const ok = await pushStudioToAgent(draft);
      dirty = !sameStudio(draft, studioCache);
      statusEl.textContent = !ok ? 'Could not save. Try again.' : dirty ? 'New changes pending' : 'Settings saved';
    } catch (_) {
      statusEl.textContent = 'Apply failed';
    } finally {
      applying = false;
      applyBtn.disabled = false;
      paintDraft();
    }
  };

  resetBtn.onclick = () => {
    haptic();
    statusEl.textContent = "";
    draft = normalizeStudio(studioCache);
    dirty = false;
    paintDraft();
  };

  // 3. Wrapped Quick Hybrid Presets (all visible cleanly, active highlight when matching!)
  const COMBOS = [
    { name: 'Basic + Cover', patch: { textStyle: 'classic', bg: 'black', showSideArt: true, align: 'left', dim: 0 } },
    { name: 'Wall Float', patch: { textStyle: 'classic', bg: 'wallpaper', showSideArt: false, dim: 15, showHeader: true } },
    { name: 'Brat × Canvas', patch: { textStyle: 'brat', bg: 'canvas', showSideArt: false, dim: 42, speed: 'medium', showHeader: false } },
    { name: '3-Photo Studio', patch: { textStyle: 'classic', bg: 'canvas', canvasLayout: 'drift', showSideArt: false, dim: 45, speed: 'medium', showHeader: true } },
    { name: '3 Side-by-Side', patch: { textStyle: 'classic', bg: 'canvas', canvasLayout: 'triptych', showSideArt: false, dim: 35, speed: 'slow', showHeader: true } },
    { name: 'Video × 3 Side', patch: { textStyle: 'classic', bg: 'video', canvasLayout: 'triptych', showSideArt: false, dim: 35, speed: 'medium', showHeader: true } },
    { name: 'Focus Ambient', patch: { textStyle: 'focus', bg: 'ambient', showSideArt: false, dim: 48, speed: 'slow', showHeader: true } },
    { name: 'Pure OLED', patch: { textStyle: 'classic', bg: 'black', showSideArt: false, dim: 0, showHeader: true } },
  ];
  const comboBtns = COMBOS.map((c) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-combo';
    const mini = h('span', 'lyc-mini pv-bg-' + c.patch.bg + ' viz-' + c.patch.textStyle,
      c.patch.textStyle === 'brat' ? 'POP' : [h('i'), h('b'), h('i')]);
    mini.setAttribute('aria-hidden', 'true');
    b.append(mini, c.name);
    b.onclick = () => { haptic(); setDraft(c.patch); };
    return { b, match: c.patch };
  });
  const comboCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Presets')),
    h('div', 'lyc-combos', ...comboBtns.map((x) => x.b)),
  );

  // 4. Text Style Cards WITH Mini Visual Previews on each button!
  const TEXT_STYLES = [
    {
      id: 'classic', name: 'Classic', sub: 'Synced scroll',
      viz: '<div class="lyc-viz viz-classic"><i></i><b class="hi"></b><i></i></div>',
    },
    {
      id: 'brat', name: 'Brat', sub: 'Kinetic words',
      viz: '<div class="lyc-viz viz-brat"><span>WORDS</span><span>POP</span></div>',
    },
    {
      id: 'focus', name: 'Focus', sub: 'Single spotlight',
      viz: '<div class="lyc-viz viz-focus"><b></b><i></i></div>',
    },
  ];
  const textBtns = new Map();
  const textGrid = h('div', 'lyc-seg3', ...TEXT_STYLES.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-tile';
    const vizWrap = document.createElement('div');
    vizWrap.innerHTML = m.viz;
    b.append(vizWrap.firstElementChild, h('strong', '', m.name), h('span', '', m.sub));
    b.onclick = () => { haptic(); setDraft({ textStyle: m.id }); };
    textBtns.set(m.id, b);
    return b;
  }));

  // 5. Background Layer Cards WITH Mini Visual Thumbnail Previews on each button!
  const BGS = [
    { id: 'wallpaper', name: 'Wallpaper', sub: 'See through', cls: 'bgv-wall' },
    { id: 'black', name: 'Pure Black', sub: 'True OLED #000', cls: 'bgv-black' },
    { id: 'canvas', name: '3-Photo Canvas', sub: '3 moving photos', cls: 'bgv-canvas' },
    { id: 'video', name: 'Auto Video', sub: 'Spotify Canvas or song cover', cls: 'bgv-video' },
    { id: 'ambient', name: 'Ambient Blur', sub: 'Breathing cover', cls: 'bgv-ambient' },
  ];
  const bgBtns = new Map();
  const bgThumbs = [];
  const bgGrid = h('div', 'lyc-modes', ...BGS.map((m) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-tile lyc-bg-tile';
    const thumb = h('div', 'lyc-bgv ' + m.cls);
    if (m.id === 'canvas') {
      const i1 = document.createElement('img'), i2 = document.createElement('img'), i3 = document.createElement('img');
      thumb.append(i1, i2, i3);
      bgThumbs.push(i1, i2, i3);
    } else if (m.id === 'ambient') {
      const ia = document.createElement('img');
      thumb.append(ia);
      bgThumbs.push(ia);
    } else {
      thumb.append(h('i'));
    }
    if (m.id === 'video') b.classList.add('lyc-auto-video');
    b.append(thumb, h('div', 'lyc-bg-txt', h('strong', '', m.name), h('span', '', m.sub)));
    b.onclick = () => { haptic(); setDraft(m.id === 'video' && draft.speed === 'off' ? { bg: 'video', speed: 'medium' } : { bg: m.id }); };
    bgBtns.set(m.id, b);
    return b;
  }));

  const mixCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Text Style'), h('small', '', 'Preview & mix freely')),
    textGrid,
    h('div', 'lyc-sec-head', h('span', '', 'Background Layer'), h('small', '', 'Fullscreen edge-to-edge')),
    bgGrid, h('small', 'lyc-video-info', 'Auto Video shares the current Spotify track ID with spotify-canva.vercel.app to find its Canvas. If unavailable, you see the cover.'),
  );

  // 6. 3-Photo Moving Canvas Slots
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
      const next = [...draft.photos];
      next[i] = '';
      setDraft({ photos: next });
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
      const next = [...draft.photos];
      next[activeSlot] = dataUrl;
      setDraft({ bg: 'canvas', photos: next });
    } catch (_) { statusEl.textContent = 'Could not load photo'; }
  };
  const canvasLayoutBtns = new Map();
  const canvasLayoutRow = h('div', 'lyc-pills', ...[['drift', 'Full / Float'], ['triptych', '3 Side-by-Side']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => {
      haptic();
      const keepBg = draft.bg === 'video' || draft.bg === 'canvas' ? draft.bg : 'canvas';
      setDraft({ bg: keepBg, canvasLayout: val });
    };
    canvasLayoutBtns.set(val, b);
    return b;
  }));

  const canvasBox = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Canvas & Video Layout'), h('small', '', '3-Photo & Auto Video · × = Song Art')),
    h('div', 'lyc-row', h('label', '', 'Layout'), canvasLayoutRow),
    h('div', 'lyc-slots', ...slotEls.map((s) => s.slot)),
  );

  // 7. Hybrid Layout & Tuning Sliders
  const alignBtns = new Map();
  const alignRow = h('div', 'lyc-pills', ...[['center', 'Center'], ['left', 'Left']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); setDraft({ align: val }); };
    alignBtns.set(val, b);
    return b;
  }));

  const headerBtn = document.createElement('button');
  headerBtn.type = 'button'; headerBtn.className = 'lyc-toggle';
  headerBtn.onclick = () => { haptic(); setDraft({ showHeader: !draft.showHeader }); };

  const sideArtBtn = document.createElement('button');
  sideArtBtn.type = 'button'; sideArtBtn.className = 'lyc-toggle';
  sideArtBtn.onclick = () => { haptic(); setDraft({ showSideArt: !draft.showSideArt }); };

  const speedBtns = new Map();
  const speedRow = h('div', 'lyc-pills', ...[['off', 'Still'], ['slow', 'Slow'], ['medium', 'Med'], ['fast', 'Fast']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); setDraft({ speed: val }); };
    speedBtns.set(val, b);
    return b;
  }));

  const syncRangeFill = (el) => {
    const lo = Number(el.min) || 0, hi = Number(el.max) || 100, v = Number(el.value) || 0;
    el.style.setProperty('--p', (hi > lo ? Math.max(0, Math.min(100, ((v - lo) / (hi - lo)) * 100)) : 0) + '%');
  };
  const guardRange = (el) => {
    const stop = (e) => e.stopPropagation();
    el.addEventListener('touchstart', stop, { passive: true });
    el.addEventListener('touchmove', stop, { passive: true });
    el.addEventListener('pointerdown', stop);
  };

  const dimVal = h('span', '', '25%');
  const dimRange = document.createElement('input');
  dimRange.type = 'range'; dimRange.min = '0'; dimRange.max = '85'; dimRange.step = '5'; dimRange.value = '25';
  guardRange(dimRange);
  dimRange.oninput = () => { syncRangeFill(dimRange); setDraft({ dim: Number(dimRange.value) }); };

  const sizeVal = h('span', '', '100%');
  const sizeRange = document.createElement('input');
  sizeRange.type = 'range'; sizeRange.min = '75'; sizeRange.max = '145'; sizeRange.step = '5'; sizeRange.value = '100';
  guardRange(sizeRange);
  sizeRange.oninput = () => { syncRangeFill(sizeRange); setDraft({ fontScale: Number(sizeRange.value) }); };

  const offVal = h('span', 'lyc-off-v', '0 ms');
  const mkOff = (lbl, delta, reset = false) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => {
      haptic();
      const next = reset ? 0 : Math.max(-3000, Math.min(3000, (draft.offsetMs || 0) + delta));
      setDraft({ offsetMs: next });
    };
    return b;
  };
  const offRow = h('div', 'lyc-off', mkOff('-250', -250), mkOff('0', 0, true), mkOff('+250', 250), offVal);

  const tuneCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Fine Tuning'), h('small', '', 'Preview updates live')),
    h('div', 'lyc-row', h('label', '', 'Align'), alignRow),
    h('div', 'lyc-row', h('label', '', 'Display'), headerBtn, sideArtBtn),
    h('div', 'lyc-row', h('label', '', 'Motion'), speedRow),
    h('div', 'lyc-row', h('label', '', 'Dim', dimVal), dimRange),
    h('div', 'lyc-row', h('label', '', 'Size', sizeVal), sizeRange),
    h('div', 'lyc-row', h('label', '', 'Sync'), offRow),
  );

  const wavePreview = makeWave();
  const waveButtons = [];
  const choices = (key, labels) => h('div', 'lyc-pills', ...Object.entries(labels).map(([value, label]) => {
    const button = h('button', '', label);
    button.type = 'button';
    button.onclick = () => { haptic(); setDraft({ [key]: value }); };
    waveButtons.push({ button, key, value });
    return button;
  }));
  const waveColor = document.createElement('input');
  waveColor.type = 'color';
  waveColor.setAttribute('aria-label', 'Wave color');
  waveColor.oninput = () => setDraft({ waveColor: waveColor.value });
  const waveSize = document.createElement('input');
  waveSize.type = 'range';
  waveSize.min = '50'; waveSize.max = '150'; waveSize.step = '5';
  waveSize.setAttribute('aria-label', 'Wave size');
  guardRange(waveSize);
  waveSize.oninput = () => { syncRangeFill(waveSize); setDraft({ waveSize: Number(waveSize.value) }); };
  const sizeLabel = h('span');
  const waveOff = h('span', '', 'Waves off');
  const waveCard = h('div', 'lyc-card lyc-waves',
    h('div', 'lyc-sec-head', h('span', '', 'Instrumental breaks'), h('small', '', 'Between lyrics')),
    h('div', 'lyc-wave-demo', wavePreview, waveOff),
    choices('waveStyle', { off: 'Off', bars: 'Bars', dots: 'Dots', ripple: 'Ripple' }),
    h('div', 'lyc-row', h('label', '', 'Speed'), choices('waveSpeed', { slow: 'Slow', medium: 'Normal', fast: 'Fast' })),
    h('div', 'lyc-row', h('label', '', 'Size', sizeLabel), waveSize),
    h('div', 'lyc-row', h('label', '', 'Color'), waveColor));

  // Top mode switcher: Live Stage (Android controller) vs Lyrics Pic (Lyrics Card Studio)
  let activeTab = 'stage';
  const stageTabBtn = document.createElement('button');
  stageTabBtn.type = 'button';
  stageTabBtn.className = 'lyc-tab on';
  stageTabBtn.innerHTML = '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><rect x="2" y="3" width="20" height="14" rx="2"/><line x1="8" y1="21" x2="16" y2="21"/><line x1="12" y1="17" x2="12" y2="21"/></svg><span>Live Stage</span>';
  const picTabBtn = document.createElement('button');
  picTabBtn.type = 'button';
  picTabBtn.className = 'lyc-tab';
  picTabBtn.innerHTML = '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="18" height="18" rx="3"/><circle cx="8.5" cy="8.5" r="1.5"/><polyline points="21 15 16 10 5 21"/></svg><span>Lyrics Pic</span>';
  const tabBar = h('div', 'lyc-tabs', stageTabBtn, picTabBtn);

  const stageControls = h('div', 'lyc-controls-col', actionsBar, comboCard, waveCard, mixCard, canvasBox, tuneCard, fileInput);
  const stagePane = h('div', 'lyc-pane', previewCard, stageControls);
  const picStudio = createLyricsCardStudio(ctx, () => draft);
  picStudio.el.hidden = true;

  const setTab = (tab) => {
    if (activeTab === tab) return;
    haptic();
    if (tab === 'pic' && viewer) stopViewer();
    activeTab = tab;
    stageTabBtn.classList.toggle('on', tab === 'stage');
    picTabBtn.classList.toggle('on', tab === 'pic');
    stageTabBtn.setAttribute('aria-pressed', String(tab === 'stage'));
    picTabBtn.setAttribute('aria-pressed', String(tab === 'pic'));
    stagePane.hidden = tab !== 'stage';
    picStudio.el.hidden = tab !== 'pic';
    scroller.scrollTop = 0;
    if (tab === 'pic') picStudio.activate();
  };
  stageTabBtn.onclick = () => setTab('stage');
  picTabBtn.onclick = () => setTab('pic');

  scroller.append(mediaBar, tabBar, stagePane, picStudio.el);
  box.append(scroller);

  let lastArt = '';
  function paintDraft() {
    const st = draft;
    const coverUrl = artUrlFor(media);

    if (viewer && viewerKey !== st.textStyle + ':' + st.offsetMs) stopViewer();
    caption.hidden = st.bg !== 'video';
    paintWave(wavePreview, st, true, true);
    waveOff.hidden = st.waveStyle !== 'off';
    for (const { button, key, value } of waveButtons) button.classList.toggle('on', st[key] === value);
    if (waveColor.value !== st.waveColor) waveColor.value = st.waveColor;
    waveSize.value = String(st.waveSize);
    syncRangeFill(waveSize);
    sizeLabel.textContent = st.waveSize + '%';
    movie.update(st);

    // Highlight active buttons & combos
    for (const [id, b] of textBtns) b.classList.toggle('on', st.textStyle === id);
    for (const [id, b] of bgBtns) b.classList.toggle('on', st.bg === id);
    for (const [id, b] of alignBtns) b.classList.toggle('on', st.align === id);
    for (const [id, b] of speedBtns) b.classList.toggle('on', st.speed === id);
    for (const [id, b] of canvasLayoutBtns) b.classList.toggle('on', (st.canvasLayout || 'drift') === id);
    for (const { b, match } of comboBtns) {
      b.classList.toggle('on', Object.entries(match).every(([key, value]) => st[key] === value));
    }
    headerBtn.classList.toggle('on', !!st.showHeader);
    headerBtn.textContent = st.showHeader ? 'Header: On' : 'Header: Off';
    sideArtBtn.classList.toggle('on', !!st.showSideArt);
    sideArtBtn.textContent = st.showSideArt ? 'Side Art: On' : 'Side Art: Off';
    dimRange.value = String(st.dim); dimVal.textContent = `${st.dim}%`; syncRangeFill(dimRange);
    sizeRange.value = String(st.fontScale); sizeVal.textContent = `${st.fontScale}%`; syncRangeFill(sizeRange);
    offVal.textContent = `${st.offsetMs > 0 ? '+' : ''}${st.offsetMs} ms`;
    canvasBox.classList.toggle('active', st.bg === 'canvas' || st.bg === 'video');

    // Update Apply button & preview tag
    applyBtn.classList.toggle('dirty', dirty);
    applyBtn.disabled = applying || !dirty;
    resetBtn.disabled = applying;
    resetBtn.hidden = !dirty;
    for (const b of box.querySelectorAll('.lyc-combo,.lyc-tile,.lyc-pills button,.lyc-toggle')) {
      b.setAttribute('aria-pressed', String(b.classList.contains('on')));
    }
    pvStateTag.textContent = dirty ? 'PREVIEW' : studioLoaded ? 'SAVED' : 'SAMPLE';
    pvStateTag.classList.toggle('dirty', dirty);
    if (!applying) {
      applyBtn.querySelector('span').textContent = dirty ? 'Apply settings' : studioLoaded ? 'Saved' : 'Preview only';
    }

    // Update Live 16:9 Mini Screen Preview!
    pvScreen.className = `lyc-pv-screen pv-bg-${st.bg} pv-txt-${st.textStyle} pv-al-${st.align}${st.showSideArt ? ' pv-side-on' : ''}${st.canvasLayout === 'triptych' ? ' pv-canv-triptych' : ''}`;
    pvScreen.dataset.speed = st.speed;
    pvScreen.style.setProperty('--pv-dim', String((st.dim ?? 25) / 100));
    pvScreen.style.setProperty('--pv-scale', String((st.fontScale ?? 100) / 100));

    pvSide.hidden = !st.showSideArt;
    pvStageSide.hidden = !st.showSideArt;
    pvSideTitle.textContent = media?.title || 'Song Title';
    pvSideArtist.textContent = media?.artist || 'Artist';
    pvStageSideTitle.textContent = media?.title || 'Song Title';
    pvStageSideArtist.textContent = media?.artist || 'Artist';
    if (coverUrl) {
      if (pvSideImg.dataset.src !== coverUrl) { pvSideImg.dataset.src = coverUrl; pvSideImg.src = coverUrl; }
      if (pvStageSideImg.dataset.src !== coverUrl) { pvStageSideImg.dataset.src = coverUrl; pvStageSideImg.src = coverUrl; }
      pvSideImg.hidden = false;
      pvStageSideImg.hidden = false;
    } else {
      pvSideImg.hidden = true;
      pvStageSideImg.hidden = true;
    }

    const ambSrc = st.bg === 'video' ? coverUrl : st.photos[0] || coverUrl;
    if ((st.bg === 'canvas' || st.bg === 'ambient' || st.bg === 'video') && ambSrc) {
      if (pvAmb.dataset.src !== ambSrc) { pvAmb.dataset.src = ambSrc; pvAmb.src = ambSrc; }
      pvAmb.hidden = false;
    } else {
      pvAmb.hidden = true;
    }
    pvCards.forEach(({ c, im }, i) => {
      const src = st.photos[i] || coverUrl;
      if (st.bg === 'canvas' && src) {
        if (im.dataset.src !== src) { im.dataset.src = src; im.src = src; }
        c.hidden = false;
      } else {
        c.hidden = true;
      }
    });

    pvHeader.hidden = !st.showHeader || !!st.showSideArt;
    pvHeadTxt.textContent = `${media?.title || 'Song Title'} · ${media?.artist || 'Artist'}`;
    if (coverUrl) {
      if (pvHeadArt.dataset.src !== coverUrl) { pvHeadArt.dataset.src = coverUrl; pvHeadArt.src = coverUrl; }
      pvHeadArt.hidden = false;
    } else {
      pvHeadArt.hidden = true;
    }

    const lineTitle = media?.title || 'Every word lights in sync';
    const lineSub = media?.artist ? `Sung by ${media.artist}` : 'Next line';
    if (st.textStyle === 'brat') {
      const words = lineTitle.split(/\s+/).slice(0, 4).join(' ');
      pvLines.innerHTML = `<div class="pv-brat">${words.replace(/</g, '&lt;')}</div>`;
    } else if (st.textStyle === 'focus') {
      pvLines.innerHTML = `<div class="pv-now">${lineTitle.replace(/</g, '&lt;')}</div><div class="pv-dim">${lineSub.replace(/</g, '&lt;')}</div>`;
    } else {
      pvLines.innerHTML = `<div class="pv-dim">Previous line</div><div class="pv-now">${lineTitle.replace(/</g, '&lt;')}</div><div class="pv-dim">${lineSub.replace(/</g, '&lt;')}</div>`;
    }

    // Update Background button mini thumbnails & 3-Photo Slots
    bgThumbs.forEach((im, idx) => {
      const src = st.photos[idx % 3] || coverUrl;
      if (src && im.dataset.src !== src) { im.dataset.src = src; im.src = src; }
      im.hidden = !src;
    });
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
  }

  const paintMedia = () => {
    trackTitle.textContent = media?.title || 'Nothing playing';
    trackArtist.textContent = media?.artist || (media?.app || 'Play a song on your PC');
    const url = artUrlFor(media);
    if (!url || url !== lastArt) {
      lastArt = url;
      if (url) { artImg.src = url; artImg.hidden = false; } else { artImg.hidden = true; }
    }
    playBtn.innerHTML = media?.playing
      ? '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><rect x="6" y="4" width="4" height="16"/><rect x="14" y="4" width="4" height="16"/></svg>'
      : '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 4 20 12 6 20 6 4"/></svg>';
    paintDraft();
  };

  const onStudioEvent = (e) => {
    const incoming = normalizeStudio(e.detail || studioCache);
    if (!dirty) draft = incoming;
    dirty = !sameStudio(draft, studioCache);
    paintDraft();
  };
  window.addEventListener('phonebox-lyrics-studio', onStudioEvent);

  paintMedia();
  fetchStudio().then((st) => {
    if (!dirty) draft = normalizeStudio(st);
    dirty = !sameStudio(draft, studioCache);
    paintDraft();
  });

  return {
    update(kind) {
      paintMedia();
      if (activeTab === 'pic') picStudio.update();
      if (viewer) {
        viewer.update?.(kind);
        updateGap(stage, viewerWave, viewer, draft);
      }
    },
    destroy() { movie.destroy(); stopViewer(); picStudio.destroy(); window.removeEventListener('phonebox-lyrics-studio', onStudioEvent); },
  };
}

/** True Fullscreen Edge-to-Edge Hybrid Android Lyrics Stage (ZERO box/border/card frame!). */
export function createAndroidLyricsStudio(box, ctx, createStandard, createBrat) {
  box.classList.add('w-lyrics-studio');
  const markFullPage = () => {
    const pageEl = box.closest('.page');
    if (pageEl && (ctx.page?.widgets?.length || 1) === 1) pageEl.classList.add('page-lyrics-full');
  };
  markFullPage();
  requestAnimationFrame(markFullPage);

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
  const movie = videoLayer(canvasLayer, scrim);

  const pillArt = document.createElement('img');
  pillArt.className = 'ly-tp-art'; pillArt.alt = '';
  const pillTitle = h('span', 'ly-tp-title', '');
  const pillArtist = h('span', 'ly-tp-artist', '');
  const trackPill = h('div', 'ly-track-pill', pillArt, h('div', 'ly-tp-txt', pillTitle, pillArtist));
  trackPill.hidden = true;

  const sideImg = document.createElement('img');
  sideImg.className = 'ly-side-img'; sideImg.alt = '';
  const sideTitle = h('div', 'ly-side-title', '');
  const sideArtist = h('div', 'ly-side-artist', '');
  const sideArt = h('div', 'ly-side-art', sideImg, sideTitle, sideArtist);
  sideArt.hidden = true;

  const host = h('div', 'ly-studio-host');
  const wave = makeWave();
  const lyricsCol = h('div', 'ly-lyrics-col', host, wave);
  const stageWrap = h('div', 'ly-stage-wrap', sideArt, lyricsCol);
  box.append(canvasLayer, trackPill, stageWrap);

  let activeEngine = '';
  let activeOffset = 0;
  let inner = null;
  let lastArtKey = '';

  const syncTrackAndPhotos = () => {
    const st = studioCache;
    const coverUrl = artUrlFor(media);
    const showSide = !!st.showSideArt && !!media?.title;
    sideArt.hidden = !showSide;
    if (showSide) {
      sideTitle.textContent = media.title || '';
      sideArtist.textContent = media.artist || '';
      if (coverUrl) {
        if (sideImg.dataset.src !== coverUrl) { sideImg.dataset.src = coverUrl; sideImg.src = coverUrl; }
        sideImg.hidden = false;
      } else {
        sideImg.hidden = true;
      }
    }
    const showPill = st.showHeader && !showSide && !!media?.title;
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
    const ambSrc = st.bg === 'video' ? coverUrl : st.photos[0] || coverUrl;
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
      'ly-bg-wallpaper', 'ly-bg-black', 'ly-bg-canvas', 'ly-bg-ambient', 'ly-bg-video',
      'ly-text-classic', 'ly-text-brat', 'ly-text-focus',
      'ly-align-center', 'ly-align-left', 'ly-with-side-art', 'ly-canv-triptych'
    );
    box.classList.add('ly-bg-' + bg, 'ly-text-' + textStyle, 'ly-align-' + (st.align || 'center'));
    if (st.showSideArt) box.classList.add('ly-with-side-art');
    if (st.canvasLayout === 'triptych') box.classList.add('ly-canv-triptych');
    box.dataset.lySpeed = st.speed || 'medium';
    box.style.setProperty('--ly-dim', String((st.dim ?? 25) / 100));
    box.style.setProperty('--ly-scale', String((st.fontScale ?? 100) / 100));

    canvasLayer.hidden = !['canvas', 'ambient', 'video'].includes(bg);
    movie.update(st);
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
      movie.update(studioCache);
      const ak = `${media?.artRev || ''}|${media?.title || ''}|${media?.artist || ''}`;
      if (ak !== lastArtKey) {
        lastArtKey = ak;
        syncTrackAndPhotos();
      }
      inner?.update?.(kind);
      updateGap(host, wave, inner, studioCache);
    },
    destroy() {
      movie.destroy();
      const pageEl = box.closest('.page');
      if (pageEl) pageEl.classList.remove('page-lyrics-full');
      window.removeEventListener('phonebox-lyrics-studio', onStudioEvent);
      if (inner?.destroy) inner.destroy();
      inner = null;
    },
  };
}
