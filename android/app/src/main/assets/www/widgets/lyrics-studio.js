/* Hybrid Lyrics Studio: true edge-to-edge fullscreen Android stage + scrollable PWA Studio Controller with Live Preview, Lyrics Pic Studio & Apply. */
import { API, api, h, haptic, icon, media, mediaPosMs } from '../main.js';
import { instrumentalGap, breakContext } from './lyric-breaks.js';
import { createLyricsCardStudio, bindToolSwipe, toolButton, themeSample, dockHandle } from './lyrics-card.js';

const TEXT_ENGINES = ['classic', 'focus', 'brat', 'karaoke', 'cinema', 'typewriter', 'sing', 'neon', 'poster', 'flash', 'vinyl', 'thread'];
const KINETIC_STYLES = ['karaoke', 'cinema', 'typewriter', 'sing', 'neon', 'poster', 'flash', 'vinyl', 'thread'];
const BG_MODES = ['wallpaper', 'black', 'ambient', 'canvas', 'video', 'mesh', 'gradient', 'spotlight'];
const STUDIO_FONTS = ['sans', 'serif', 'mono', 'display', 'hand', 'rounded', 'condensed'];
const TEXT_CASES = ['normal', 'upper', 'lower'];
const TEXT_FXS = ['solid', 'gradient', 'outline', 'pill', 'shadow3d'];
const SCREEN_FXS = ['none', 'grain', 'vhs', 'aurora', 'sparkle', 'vignette', 'rain', 'prism', 'grid'];
const WAVE_STYLES = ['off', 'bars', 'dots', 'ripple', 'orbit', 'equalizer'];
const LINE_GAPS = ['compact', 'normal', 'airy'];
const CUSTOM_PRESETS_KEY = 'pb-lyrics-studio-custom-presets';

const DEFAULT_STUDIO = {
  mode: 'wallpaper',
  textStyle: 'classic',
  bg: 'wallpaper',
  bgColor1: '#1f2a52',
  bgColor2: '#6a2c70',
  bgBlur: 0,
  align: 'center',
  showHeader: true,
  showSideArt: false,
  showProgress: false,
  canvasLayout: 'drift',
  speed: 'medium',
  dim: 25,
  fontScale: 100,
  lineGap: 'normal',
  offsetMs: 0,
  photos: ['', '', ''],
  waveStyle: 'bars', waveColor: '#a5ead7', waveSpeed: 'medium', waveSize: 100,
  font: 'sans', textCase: 'normal', textFx: 'solid', accent: '', glow: 0, fx: 'none',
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

function isHexColor(v) { return typeof v === 'string' && /^#[a-f0-9]{6}$/i.test(v); }
function hexToRgbTriplet(hex) {
  if (!isHexColor(hex)) return '255, 255, 255';
  const n = parseInt(hex.slice(1), 16);
  return `${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}`;
}

export function normalizeStudio(raw) {
  const mode = ['default', 'brat', 'wallpaper', 'canvas'].includes(raw?.mode) ? raw.mode : 'wallpaper';
  const tsRaw = String(raw?.textStyle || '').toLowerCase();
  const textStyle = TEXT_ENGINES.includes(tsRaw) ? tsRaw : (mode === 'brat' ? 'brat' : 'classic');
  const bgRaw = String(raw?.bg || '').toLowerCase();
  const bg = BG_MODES.includes(bgRaw)
    ? bgRaw
    : (mode === 'canvas' ? 'canvas' : mode === 'default' ? 'black' : 'wallpaper');
  const bgColor1 = isHexColor(raw?.bgColor1) ? raw.bgColor1.toLowerCase() : '#1f2a52';
  const bgColor2 = isHexColor(raw?.bgColor2) ? raw.bgColor2.toLowerCase() : '#6a2c70';
  const bgBlur = Math.min(100, Math.max(0, Math.round(Number(raw?.bgBlur) || 0)));
  const align = ['left', 'center', 'right'].includes(raw?.align) ? raw.align : 'center';
  const showHeader = raw?.showHeader !== false;
  const showSideArt = raw?.showSideArt === true;
  const showProgress = raw?.showProgress === true;
  const canvasLayout = raw?.canvasLayout === 'triptych' ? 'triptych' : 'drift';
  const speed = ['off', 'slow', 'medium', 'fast'].includes(raw?.speed) ? raw.speed : 'medium';
  const dim = Math.max(0, Math.min(85, Number(raw?.dim ?? 25)));
  const fontScale = Math.max(75, Math.min(145, Number(raw?.fontScale ?? 100) || 100));
  const lineGap = LINE_GAPS.includes(raw?.lineGap) ? raw.lineGap : 'normal';
  const offsetMs = Math.max(-3000, Math.min(3000, Number(raw?.offsetMs ?? 0) || 0));
  const arr = Array.isArray(raw?.photos) ? raw.photos : [];
  const photos = [0, 1, 2].map((i) => (typeof arr[i] === 'string' ? arr[i] : ''));
  const waveStyle = WAVE_STYLES.includes(raw?.waveStyle) ? raw.waveStyle : 'bars';
  const waveColor = isHexColor(raw?.waveColor) ? raw.waveColor.toLowerCase() : '#a5ead7';
  const waveSpeed = ['slow', 'medium', 'fast'].includes(raw?.waveSpeed) ? raw.waveSpeed : 'medium';
  const waveSize = Math.min(150, Math.max(50, Math.round(Number(raw?.waveSize) || 100)));
  const font = STUDIO_FONTS.includes(raw?.font) ? raw.font : 'sans';
  const caseIn = raw?.textCase ?? raw?.case;
  const textCase = TEXT_CASES.includes(caseIn) ? caseIn : 'normal';
  const textFx = TEXT_FXS.includes(raw?.textFx) ? raw.textFx : 'solid';
  const accent = isHexColor(raw?.accent) ? raw.accent.toLowerCase() : '';
  const glow = Math.min(100, Math.max(0, Math.round(Number(raw?.glow) || 0)));
  const fx = SCREEN_FXS.includes(raw?.fx) ? raw.fx : 'none';
  return {
    font, textCase, textFx, accent, glow, fx,
    waveStyle, waveColor, waveSpeed, waveSize,
    mode, textStyle, bg, bgColor1, bgColor2, bgBlur,
    align, showHeader, showSideArt, showProgress, canvasLayout, speed,
    dim: Number.isFinite(dim) ? dim : 25, fontScale, lineGap, offsetMs, photos,
  };
}

/** Look classes + CSS vars shared by the Android stage, live preview, and PWA fullscreen viewer. */
function lookClasses(st) {
  return [
    `ly-font-${st.font}`,
    `ly-case-${st.textCase}`,
    `ly-tfx-${st.textFx}`,
    `ly-fx-${st.fx}`,
    `ly-gap-${st.lineGap}`,
    ...(st.accent ? ['ly-accented'] : []),
    ...(st.glow ? ['ly-glowing'] : []),
  ].join(' ');
}
function paintLook(el, st) {
  const accent = st.accent || '#ffffff';
  el.style.setProperty('--ly-accent', accent);
  el.style.setProperty('--ly-accent-rgb', hexToRgbTriplet(accent));
  el.style.setProperty('--ly-glow', String((st.glow || 0) / 100));
  el.style.setProperty('--ly-bg1', st.bgColor1 || '#1f2a52');
  el.style.setProperty('--ly-bg2', st.bgColor2 || '#6a2c70');
  el.style.setProperty('--ly-blur', `${Math.round((st.bgBlur || 0) * 0.28)}px`);
  el.style.setProperty('--ly-dim', String((st.dim ?? 25) / 100));
  el.style.setProperty('--ly-scale', String((st.fontScale ?? 100) / 100));
}

function sameStudio(a, b) {
  if (!a || !b) return false;
  return a.textStyle === b.textStyle && a.bg === b.bg
    && a.bgColor1 === b.bgColor1 && a.bgColor2 === b.bgColor2 && a.bgBlur === b.bgBlur
    && a.align === b.align && a.showHeader === b.showHeader && a.showSideArt === b.showSideArt
    && a.showProgress === b.showProgress && a.canvasLayout === b.canvasLayout && a.speed === b.speed
    && a.dim === b.dim && a.fontScale === b.fontScale && a.lineGap === b.lineGap && a.offsetMs === b.offsetMs
    && a.font === b.font && a.textCase === b.textCase && a.textFx === b.textFx
    && a.accent === b.accent && a.glow === b.glow && a.fx === b.fx
    && a.waveStyle === b.waveStyle && a.waveColor === b.waveColor && a.waveSpeed === b.waveSpeed && a.waveSize === b.waveSize
    && a.photos[0] === b.photos[0] && a.photos[1] === b.photos[1] && a.photos[2] === b.photos[2];
}

function makeCreativeBackdrop() {
  const mesh = h('div', 'ly-mesh-bg', h('i', 'm1'), h('i', 'm2'), h('i', 'm3'));
  mesh.setAttribute('aria-hidden', 'true');
  mesh.hidden = true;
  const spot = h('div', 'ly-spot-bg', h('i', 's1'), h('i', 's2'), h('i', 's3'));
  spot.setAttribute('aria-hidden', 'true');
  spot.hidden = true;
  return { mesh, spot };
}

function fmtClock(ms) {
  const s = Math.max(0, Math.floor((Number(ms) || 0) / 1000));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
}

function makeStageProgress() {
  const cur = h('span', 'ly-prog-t', '0:00');
  const fill = h('i', 'ly-prog-fill');
  const track = h('div', 'ly-prog-track', fill);
  const dur = h('span', 'ly-prog-t', '0:00');
  const el = h('div', 'ly-prog', cur, track, dur);
  el.hidden = true;
  return {
    el,
    paint(show) {
      const total = Number(media?.durMs) || 0;
      const visible = !!show && total > 0 && !!media?.title;
      el.hidden = !visible;
      if (!visible) return;
      const pos = Math.max(0, Math.min(total, mediaPosMs(media)));
      cur.textContent = fmtClock(pos);
      dur.textContent = fmtClock(total);
      fill.style.width = `${Math.max(0, Math.min(100, (pos / total) * 100)).toFixed(1)}%`;
    },
  };
}

function mountLyricsEngine(host, ctx, st, createStandard, createBrat) {
  const textStyle = st.textStyle || 'classic';
  const baseOffset = Number(ctx.o?.offset) || 0;
  const totalOffset = baseOffset + (Number(st.offsetMs) || 0);
  const isBrat = textStyle === 'brat';
  const kinetic = KINETIC_STYLES.includes(textStyle);
  host.replaceChildren();
  host.className = 'ly-studio-host ' + (isBrat ? 'w card w-lyrics brat' : 'w-lyrics w-lyrics-inner')
    + ` ly-text-${textStyle} ly-align-${st.align || 'center'} ${lookClasses(st)}`;
  paintLook(host, st);
  const mergedOpts = {
    ...ctx.o,
    lookup: true,
    plain: true,
    offset: totalOffset,
    style: kinetic ? textStyle : 'list',
    allowStyle: kinetic,
    studioBg: true,
    align: st.align || 'center',
    theme: isBrat ? 'brat' : 'default',
    wallpaperOnly: isBrat,
  };
  const instance = (isBrat ? createBrat : createStandard)(host, { ...ctx, o: mergedOpts });
  instance?.update?.('state');
  return instance;
}

function loadCustomPresets() {
  try {
    const arr = JSON.parse(localStorage.getItem(CUSTOM_PRESETS_KEY) || '[]');
    return Array.isArray(arr) ? arr.filter((x) => x && typeof x.name === 'string' && x.patch && typeof x.patch === 'object').slice(0, 16) : [];
  } catch (_) { return []; }
}
function saveCustomPresets(list) {
  try { localStorage.setItem(CUSTOM_PRESETS_KEY, JSON.stringify(list.slice(0, 16))); } catch (_) {}
}
function stripPhotosForShare(st) {
  const { photos, ...rest } = normalizeStudio(st);
  return rest;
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
    body: JSON.stringify((({ textCase, ...rest }) => ({ ...rest, case: textCase }))(normalizeStudio(fullState))),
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

function makeWave() {
  const wave = h('div', 'ly-wave');
  wave.setAttribute('aria-hidden', 'true');
  wave.hidden = true;
  for (let i = 0; i < 31; i++) {
    const bar = h('i');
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
  for (const [i, bar] of Array.from(wave.children).entries()) {
    const phase = st.waveStyle === 'equalizer' ? Math.abs(i - 15) / 10 : st.waveStyle === 'orbit' ? i / 6 : i / 13;
    bar.style.setProperty('--phase', String(-phase));
  }
  wave.style.color = st.waveColor;
  wave.style.setProperty('--period', { slow: '2.1s', medium: '1.25s', fast: '.76s' }[st.waveSpeed]);
  wave.style.setProperty('--scale', String(st.waveSize / 100));
}

function breakLayer(wave) {
  const layer = h('div', 'ly-break', wave);
  layer.hidden = true;
  wave.contextLines = ['previous', 'next'].map(side => {
    const row = h('div', 'ly-break-line ' + side);
    row.dir = 'auto';
    layer.append(row);
    return row;
  });
  return layer;
}

function updateGap(host, wave, engine, st) {
  const state = st.waveStyle !== 'off' && engine?.gapState?.();
  const gap = instrumentalGap(state);
  const layer = wave.parentElement;
  layer.hidden = !gap;
  if (gap) {
    if (layer.dataset.theme !== st.textStyle) layer.dataset.theme = st.textStyle;
    if (layer.dataset.align !== st.align) layer.dataset.align = st.align;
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
  if (song.durMs && dur && Math.abs(song.durMs - dur) > (song.artist && tArtist && norm(tName) === norm(song.title) ? 12500 : 4000)) return '';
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
    v.muted = v.defaultMuted = v.loop = v.playsInline = true;
    v.preload = 'auto';
    v.setAttribute('muted', '');
    v.setAttribute('playsinline', '');
    v.setAttribute('webkit-playsinline', '');
    v.setAttribute('loop', '');
    v.disablePictureInPicture = true;
    v.setAttribute('aria-hidden', 'true');
    return v;
  };
  const video = mkVid('ly-video-main');
  const sideL = mkVid('ly-video-side ly-video-l');
  const sideR = mkVid('ly-video-side ly-video-r');
  const sides = [sideL, sideR];
  // Some WebViews release the video surface on pause. Hold a display-only
  // copy above it until the first playing event, including in three-panel mode.
  const stills = [video, ...sides].map(source => {
    const frame = document.createElement('canvas');
    frame.className = source.className + ' ly-freeze';
    frame.hidden = true;
    frame.setAttribute('aria-hidden', 'true');
    return frame;
  });
  function holdFrame() {
    if (video.readyState < 2 || !video.videoWidth) return;
    stills.forEach((frame, i) => {
      if (!frame.hidden || (i && !triptych)) return;
      frame.width = video.videoWidth;
      frame.height = video.videoHeight;
      try {
        frame.getContext('2d').drawImage(video, 0, 0);
        frame.hidden = false;
      } catch { /* Keep the native paused frame. */ }
    });
  }
  function releaseFrame() {
    for (const frame of stills) {
      if (frame.hidden) continue;
      frame.hidden = true;
      frame.width = frame.height = 0;
    }
  }
  const cover = document.createElement('img');
  cover.className = 'ly-video-cover';
  cover.alt = '';
  cover.hidden = true;
  parent.insertBefore(cover, before);
  parent.insertBefore(sideL, before);
  parent.insertBefore(video, before);
  parent.insertBefore(sideR, before);
  for (const frame of stills) parent.insertBefore(frame, before);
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
    releaseFrame();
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
      if (!media?.playing) holdFrame();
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
  video.onplaying = () => {
    if (media?.playing) releaseFrame();
    else video.pause();
    markReady();
  };
  // Players may drop the session or optional metadata on stop. Keep the
  // decoded frame and its source until a different recording is reported.
  let recording;
  function sync() {
    if (disposed) return;
    if (media?.title) {
      if (!media.playing && media.title === recording?.title) {
        recording = { ...recording, ...media, artist: media.artist || recording.artist,
          album: media.album || recording.album, app: media.app || recording.app };
      } else recording = media;
    }
    const next = enabled && recording && speed !== 'off'
      ? JSON.stringify([recording.app, recording.title, recording.artist, recording.album]) : '';
    if (key !== next) { reset(); retries = 0; key = next; }
    const art = enabled ? artUrlFor(recording) : '';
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
      const song = { ...recording }, epoch = generation;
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
      holdFrame();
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
  artImg.hidden = true;
  artImg.onerror = () => { artImg.hidden = true; };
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
    h('div', 'lyc-art-wrap', icon('music-2'), artImg),
    h('div', 'lyc-meta', trackTitle, trackArtist),
    h('div', 'lyc-mbtns',
      mkMediaBtn('Previous', 'prev', '<polygon points="19 20 9 12 19 4 19 20"/><line x1="5" y1="19" x2="5" y2="5"/>'),
      playBtn,
      mkMediaBtn('Next', 'next', '<polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/>'),
    ),
  );

  // 2. LIVE 16:9 Mini Android Screen Preview + Apply Dock
  const pvAmb = document.createElement('img'); pvAmb.className = 'lyc-pv-amb'; pvAmb.alt = '';
  const pvBgFx = makeCreativeBackdrop();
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
  const pvProgMini = h('div', 'lyc-pv-prog', h('i'));
  pvProgMini.hidden = true;
  const pvBody = h('div', 'lyc-pv-body', pvSide, pvLines);
  const pvScreen = h('div', 'lyc-pv-screen', pvAmb, pvBgFx.mesh, pvBgFx.spot, ...pvCards.map((x) => x.c), pvScrim, pvHeader, pvStateTag, pvBody, pvProgMini);

  const caption = h('span', 'lyc-video-caption');
  const movie = videoLayer(pvScreen, pvScrim, caption);
  const pvStageSideImg = document.createElement('img'); pvStageSideImg.className = 'ly-side-img'; pvStageSideImg.alt = '';
  const pvStageSideTitle = h('div', 'ly-side-title', '');
  const pvStageSideArtist = h('div', 'ly-side-artist', '');
  const pvStageSide = h('div', 'ly-side-art', pvStageSideImg, pvStageSideTitle, pvStageSideArtist);
  pvStageSide.hidden = true;
  const stage = h('div', 'ly-studio-host');
  const viewerWave = makeWave();
  const viewerProgress = makeStageProgress();
  const stageLyricsCol = h('div', 'ly-lyrics-col', stage, breakLayer(viewerWave));
  const stageWrap = h('div', 'ly-stage-wrap', pvStageSide, stageLyricsCol);
  const expand = document.createElement('button');
  expand.className = 'lyc-expand';
  expand.type = 'button';
  const setExpandLabel = (open) => {
    expand.innerHTML = open
      ? '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M18 6 6 18M6 6l12 12"/></svg><span>Close</span>'
      : '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="15 3 21 3 21 9"/><polyline points="9 21 3 21 3 15"/><line x1="21" y1="3" x2="14" y2="10"/><line x1="3" y1="21" x2="10" y2="14"/></svg><span>Expand lyrics</span>';
  };
  setExpandLabel(false);

  // Floating Fullscreen Stage HUD (visible only while in PWA full-screen viewer)
  const fsModeBtn = document.createElement('button');
  fsModeBtn.type = 'button';
  fsModeBtn.className = 'lyc-fs-btn lyc-fs-mode';
  fsModeBtn.title = 'Cycle lyric engine';
  fsModeBtn.textContent = 'Classic';
  const fsPlayBtn = mkMediaBtn('Play / Pause', 'playpause', '<polygon points="6 4 20 12 6 20 6 4"/>');
  fsPlayBtn.className = 'lyc-fs-btn';
  const fsPrevBtn = mkMediaBtn('Previous', 'prev', '<polygon points="19 20 9 12 19 4 19 20"/><line x1="5" y1="19" x2="5" y2="5"/>');
  fsPrevBtn.className = 'lyc-fs-btn';
  const fsNextBtn = mkMediaBtn('Next', 'next', '<polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/>');
  fsNextBtn.className = 'lyc-fs-btn';
  const fsSyncMinus = h('button', 'lyc-fs-btn', '-100ms');
  fsSyncMinus.type = 'button';
  const fsSyncPlus = h('button', 'lyc-fs-btn', '+100ms');
  fsSyncPlus.type = 'button';
  const fsHud = h('div', 'lyc-fs-hud', fsPrevBtn, fsPlayBtn, fsNextBtn, fsModeBtn, fsSyncMinus, fsSyncPlus);
  pvScreen.append(caption, stageWrap, viewerProgress.el, fsHud, expand);

  let viewer, viewerKey;
  let editorScroll = 0;
  const pager = document.getElementById('pager');
  let pageOffset = 0;
  let viewerDialog = null;
  const previewSlot = h('div', 'lyc-preview-slot');
  const onEscKey = (e) => { if (e.key === 'Escape' && viewer) stopViewer(); };
  function startViewerEngine() {
    viewer?.destroy?.();
    viewerKey = `${draft.textStyle}:${draft.offsetMs}:${draft.align}`;
    viewer = mountLyricsEngine(stage, ctx, draft, createStandard, createBrat);
    updateGap(stage, viewerWave, viewer, draft);
    viewerProgress.paint(draft.showProgress);
  }
  function onViewerFullscreenChange() {
    if (document.fullscreenElement !== box) stopViewer();
  }
  function stopViewer() {
    if (!viewerDialog && !box.classList.contains('lyc-viewing')) return;
    document.removeEventListener('fullscreenchange', onViewerFullscreenChange);
    if (viewerDialog) {
      viewerDialog.close?.();
      previewSlot.replaceWith(pvScreen);
      viewerDialog.remove();
      viewerDialog = null;
    }
    if (document.fullscreenElement === box) document.exitFullscreen().catch(() => {});
    viewer?.destroy?.();
    viewer = null;
    stage.replaceChildren();
    viewerWave.parentElement.hidden = true;
    viewerProgress.el.hidden = true;
    box.classList.remove('lyc-viewing');
    // WebKit can reset a horizontal scroll container when the viewer opens.
    // Restore its page before the dashboard resumes processing scroll events.
    if (pager) pager.scrollLeft = pageOffset * pager.clientWidth;
    document.body.classList.remove('lyrics-only', 'pb-lyrics-fullscreen');
    window.dispatchEvent(new Event('phonebox-viewer-closed'));
    document.removeEventListener('keydown', onEscKey);
    setExpandLabel(false);
    scroller.scrollTop = editorScroll;
  }
  expand.onclick = (event) => {
    event.stopPropagation();
    if (viewerDialog || box.classList.contains('lyc-viewing')) { stopViewer(); return; }
    editorScroll = scroller.scrollTop;
    if (pager?.clientWidth) pageOffset = pager.scrollLeft / pager.clientWidth;
    document.body.classList.add('lyrics-only', 'pb-lyrics-fullscreen');
    document.addEventListener('keydown', onEscKey);
    setExpandLabel(true);
    // Leave the actual widget in its grid slot so WebKit never reflows the pager.
    if (matchMedia('(orientation: portrait)').matches) {
      previewSlot.style.height = pvScreen.getBoundingClientRect().height + 'px';
      pvScreen.replaceWith(previewSlot);
      viewerDialog = document.createElement('dialog');
      viewerDialog.className = 'lyc-dialog lyc-viewing w-lyrics-ctrl';
      viewerDialog.setAttribute('aria-label', 'Live lyrics');
      viewerDialog.addEventListener('cancel', e => { e.preventDefault(); stopViewer(); });
      viewerDialog.append(pvScreen);
      document.body.append(viewerDialog);
      if (viewerDialog.showModal) viewerDialog.showModal();
      else viewerDialog.setAttribute('open', '');
    } else {
      box.classList.add('lyc-viewing');
      scroller.scrollTop = 0;
    }
    if (!viewerDialog && document.fullscreenEnabled && box.requestFullscreen) {
      box.requestFullscreen().then(() => {
        if (document.fullscreenElement !== box) return stopViewer();
        if (!viewer) return document.exitFullscreen();
        document.addEventListener('fullscreenchange', onViewerFullscreenChange);
      }).catch(() => {});
    }
    startViewerEngine();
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
    lockBtn.setAttribute('aria-pressed', String(locked));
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
  openAndroidBtn.title = 'Open on Android';
  lockBtn.title = 'Toggle Android navigation lock';
  applyRow.append(openAndroidBtn, lockBtn);
  const previewCard = h('div', 'lyc-pv-wrap', pvScreen, applyRow, statusEl);

  const setDraft = (patch) => {
    statusEl.textContent = "";
    draft = normalizeStudio({ ...draft, ...patch });
    dirty = !sameStudio(draft, studioCache);
    paintDraft();
  };

  fsModeBtn.onclick = () => {
    haptic();
    const idx = TEXT_ENGINES.indexOf(draft.textStyle);
    const next = TEXT_ENGINES[(idx + 1) % TEXT_ENGINES.length];
    setDraft({ textStyle: next });
  };
  fsSyncMinus.onclick = () => {
    haptic();
    setDraft({ offsetMs: Math.max(-3000, (draft.offsetMs || 0) - 100) });
  };
  fsSyncPlus.onclick = () => {
    haptic();
    setDraft({ offsetMs: Math.min(3000, (draft.offsetMs || 0) + 100) });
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

  // 3. Creative Mode Presets (categorized + My Saved Custom Presets + Share Code)
  const COMBOS = [
    { name: 'Karaoke Stage', cat: 'stage', patch: { textStyle: 'karaoke', bg: 'spotlight', bgColor1: '#2b0f3f', bgColor2: '#ff2fb3', font: 'display', textCase: 'upper', textFx: 'solid', accent: '#ff4fd8', glow: 80, fx: 'sparkle', dim: 30, fontScale: 110, align: 'center', showProgress: true, waveStyle: 'equalizer', waveColor: '#ff4fd8' } },
    { name: 'Cinema Scope', cat: 'stage', patch: { textStyle: 'cinema', bg: 'black', font: 'serif', textCase: 'normal', textFx: 'solid', accent: '#ffe9b0', glow: 25, fx: 'vignette', dim: 0, showHeader: false, showSideArt: false, align: 'center', showProgress: false } },
    { name: 'Lo-Fi VHS', cat: 'retro', patch: { textStyle: 'typewriter', bg: 'ambient', font: 'mono', textCase: 'upper', textFx: 'solid', accent: '#7df9ff', glow: 55, fx: 'vhs', dim: 55, align: 'left', speed: 'slow', showProgress: true } },
    { name: 'Neon Club', cat: 'kinetic', patch: { textStyle: 'neon', bg: 'mesh', bgColor1: '#1a093b', bgColor2: '#e11d98', font: 'sans', textCase: 'normal', textFx: 'solid', accent: '#ff4fd8', glow: 85, fx: 'grid', dim: 30, speed: 'medium', waveStyle: 'equalizer', waveColor: '#7df9ff' } },
    { name: 'Vinyl Lounge', cat: 'retro', patch: { textStyle: 'vinyl', bg: 'ambient', font: 'serif', textCase: 'normal', textFx: 'solid', accent: '#ffd6a5', glow: 20, fx: 'grain', dim: 50, speed: 'slow', showSideArt: false, showProgress: true } },
    { name: 'Text Thread', cat: 'kinetic', patch: { textStyle: 'thread', bg: 'mesh', bgColor1: '#0f2933', bgColor2: '#1d4d59', font: 'rounded', textCase: 'normal', textFx: 'solid', accent: '#a5ead7', glow: 15, fx: 'none', dim: 25, showHeader: false } },
    { name: 'Swiss Poster', cat: 'kinetic', patch: { textStyle: 'poster', bg: 'black', font: 'condensed', textCase: 'upper', textFx: 'solid', accent: '#fde047', glow: 20, fx: 'prism', dim: 0, showHeader: false } },
    { name: 'Flash Hype', cat: 'kinetic', patch: { textStyle: 'flash', bg: 'spotlight', bgColor1: '#3b0a2a', bgColor2: '#f97316', font: 'display', textCase: 'upper', textFx: 'shadow3d', accent: '#ff8a5c', glow: 65, fx: 'none', speed: 'fast', dim: 25 } },
    { name: 'Brat × Canvas', cat: 'stage', patch: { textStyle: 'brat', bg: 'canvas', canvasLayout: 'drift', font: 'condensed', textCase: 'lower', textFx: 'solid', accent: '#8ace00', glow: 35, fx: 'grain', showSideArt: false, dim: 40, speed: 'medium', showHeader: false } },
    { name: 'Rainy Window', cat: 'stage', patch: { textStyle: 'sing', bg: 'ambient', font: 'serif', textCase: 'normal', textFx: 'solid', accent: '#93c5fd', glow: 30, fx: 'rain', dim: 48, speed: 'slow', showSideArt: true, showProgress: true } },
    { name: 'Aurora Dream', cat: 'minimal', patch: { textStyle: 'focus', bg: 'gradient', bgColor1: '#091e2c', bgColor2: '#2d1654', font: 'rounded', textCase: 'normal', textFx: 'pill', accent: '#a5ead7', glow: 50, fx: 'aurora', dim: 25, speed: 'slow', showProgress: true, waveStyle: 'orbit', waveColor: '#a5ead7' } },
    { name: 'Handwritten', cat: 'retro', patch: { textStyle: 'classic', bg: 'wallpaper', font: 'hand', textCase: 'normal', textFx: 'solid', accent: '#ffd6a5', glow: 20, fx: 'grain', dim: 35, align: 'left' } },
    { name: '3-Photo Triptych', cat: 'stage', patch: { textStyle: 'classic', bg: 'canvas', canvasLayout: 'triptych', font: 'sans', textCase: 'normal', textFx: 'pill', accent: '#ffffff', glow: 15, fx: 'prism', showSideArt: false, dim: 35, speed: 'slow', showHeader: true, showProgress: true } },
    { name: 'Video × 3 Side', cat: 'stage', patch: { textStyle: 'classic', bg: 'video', canvasLayout: 'triptych', font: 'sans', textCase: 'normal', textFx: 'solid', accent: '', glow: 0, fx: 'none', showSideArt: false, dim: 35, speed: 'medium', showHeader: true } },
    { name: 'Pure OLED', cat: 'minimal', patch: { textStyle: 'classic', bg: 'black', font: 'sans', textCase: 'normal', textFx: 'solid', accent: '', glow: 0, fx: 'none', showSideArt: false, dim: 0, showHeader: true } },
  ];
  let presetCat = 'all';
  let customPresets = loadCustomPresets();
  const catBtns = [];
  const catBar = h('div', 'lyc-cat-bar', ...[['all', 'All'], ['stage', 'Stage'], ['kinetic', 'Kinetic'], ['retro', 'Retro'], ['minimal', 'Minimal'], ['mine', 'Saved']].map(([id, lbl]) => {
    const b = h('button', 'lyc-cat' + (id === 'all' ? ' on' : ''), lbl);
    b.type = 'button';
    b.setAttribute('aria-pressed', String(id === presetCat));
    b.onclick = () => {
      haptic();
      presetCat = id;
      for (const x of catBtns) {
        x.b.classList.toggle('on', x.id === id);
        x.b.setAttribute('aria-pressed', String(x.id === id));
      }
      renderPresetsGrid();
    };
    catBtns.push({ id, b });
    return b;
  }));

  const comboBtns = COMBOS.map((c) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'lyc-combo';
    b.append(themeSample(normalizeStudio(c.patch)), h('span', '', c.name));
    b.onclick = () => { haptic(); setDraft(c.patch); };
    return { b, match: c.patch, cat: c.cat };
  });

  const combosGrid = h('div', 'lyc-combos');
  const savePresetRow = h('div', 'lyc-save-row');
  const presetNameInp = document.createElement('input');
  presetNameInp.type = 'text';
  presetNameInp.className = 'lyc-preset-inp';
  presetNameInp.placeholder = 'Name your custom mode…';
  presetNameInp.maxLength = 28;
  const savePresetBtn = h('button', 'lyc-mini-act', '★ Save');
  savePresetBtn.type = 'button';
  const copyVibeBtn = h('button', 'lyc-mini-act', 'Share');
  copyVibeBtn.type = 'button';
  copyVibeBtn.title = 'Copy current Studio vibe code';
  const pasteVibeBtn = h('button', 'lyc-mini-act', 'Import');
  pasteVibeBtn.type = 'button';
  pasteVibeBtn.title = 'Import a shared Studio vibe code';
  savePresetRow.append(presetNameInp, savePresetBtn, copyVibeBtn, pasteVibeBtn);

  function renderPresetsGrid() {
    combosGrid.replaceChildren();
    if (presetCat === 'all' || presetCat === 'mine') {
      customPresets.forEach((cp, idx) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'lyc-combo lyc-combo-custom';
        const p = normalizeStudio(cp.patch);
        const mini = themeSample(p);
        const del = h('span', 'lyc-combo-del', '×');
        del.title = 'Delete custom preset';
        del.onclick = (e) => {
          e.stopPropagation();
          haptic();
          customPresets.splice(idx, 1);
          saveCustomPresets(customPresets);
          renderPresetsGrid();
        };
        b.append(mini, h('span', 'lyc-combo-lbl', '★ ' + cp.name), del);
        b.onclick = () => { haptic(); setDraft(cp.patch); statusEl.textContent = `Loaded "${cp.name}"`; };
        combosGrid.append(b);
      });
      if (presetCat === 'mine' && !customPresets.length) {
        combosGrid.append(h('div', 'lyc-empty-presets', 'Name your current theme below, then tap Save.'));
      }
    }
    if (presetCat !== 'mine') {
      for (const x of comboBtns) {
        if (presetCat === 'all' || x.cat === presetCat) combosGrid.append(x.b);
      }
    }
  }
  savePresetBtn.onclick = () => {
    haptic();
    const label = presetNameInp.value.trim() || `My Vibe ${customPresets.length + 1}`;
    const snap = stripPhotosForShare(draft);
    customPresets = [{ name: label, patch: snap }, ...customPresets.filter((x) => x.name !== label)].slice(0, 16);
    saveCustomPresets(customPresets);
    presetNameInp.value = '';
    statusEl.textContent = `Saved custom mode "${label}"`;
    renderPresetsGrid();
  };
  copyVibeBtn.onclick = async () => {
    haptic();
    try {
      const code = 'PBV1:' + btoa(unescape(encodeURIComponent(JSON.stringify(stripPhotosForShare(draft)))));
      await navigator.clipboard?.writeText(code);
      statusEl.textContent = 'Vibe code copied to clipboard!';
    } catch (_) {
      statusEl.textContent = 'Could not copy vibe code';
    }
  };
  pasteVibeBtn.onclick = async () => {
    haptic();
    let raw = '';
    try { raw = (await navigator.clipboard?.readText()) || ''; } catch (_) {}
    if (!raw || !raw.trim().startsWith('PBV1:')) raw = window.prompt('Paste a PBV1: Studio vibe code:') || '';
    const trimmed = raw.trim();
    if (!trimmed) return;
    try {
      const json = trimmed.startsWith('PBV1:')
        ? decodeURIComponent(escape(atob(trimmed.slice(5))))
        : trimmed;
      const parsed = JSON.parse(json);
      setDraft(normalizeStudio(parsed));
      statusEl.textContent = 'Imported Studio vibe!';
    } catch (_) {
      statusEl.textContent = 'Invalid vibe code';
    }
  };
  renderPresetsGrid();

  const comboCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Themes'), h('small', '', 'Live preview')),
    catBar,
    combosGrid,
    savePresetRow,
  );

  // 4. Text Engine Cards (12 real kinetic engines WITH Mini Visual Previews!)
  const TEXT_STYLES = [
    { id: 'classic', name: 'Classic', sub: 'Synced scroll', viz: '<div class="lyc-viz viz-classic"><i></i><b class="hi"></b><i></i></div>' },
    { id: 'focus', name: 'Focus', sub: 'Spotlight line', viz: '<div class="lyc-viz viz-focus"><b></b><i></i></div>' },
    { id: 'karaoke', name: 'Karaoke', sub: 'Liquid sweep', viz: '<div class="lyc-viz viz-karaoke"><span>SING</span><em class="kbar"></em></div>' },
    { id: 'brat', name: 'Brat', sub: 'Kinetic pop', viz: '<div class="lyc-viz viz-brat"><span>WORDS</span><span>POP</span></div>' },
    { id: 'sing', name: 'Word Fill', sub: 'Per-word glow', viz: '<div class="lyc-viz viz-sing"><span><em class="lit">SO</em>NG</span><i></i></div>' },
    { id: 'neon', name: 'Neon', sub: 'Glass tubes', viz: '<div class="lyc-viz viz-neon"><span>GLOW</span></div>' },
    { id: 'cinema', name: 'Cinema', sub: '2.39:1 scope', viz: '<div class="lyc-viz viz-cinema"><em></em><b></b><em></em></div>' },
    { id: 'typewriter', name: 'Typewriter', sub: 'Live terminal', viz: '<div class="lyc-viz viz-type"><span>&gt; lyric_</span></div>' },
    { id: 'poster', name: 'Poster', sub: 'Swiss stack', viz: '<div class="lyc-viz viz-poster"><span>BIG</span><span>TYPE</span></div>' },
    { id: 'flash', name: 'Flash', sub: 'Word slam', viz: '<div class="lyc-viz viz-flash"><span>BAM!</span></div>' },
    { id: 'vinyl', name: 'Vinyl', sub: 'Spinning disc', viz: '<div class="lyc-viz viz-vinyl"><em class="disc"></em><i></i></div>' },
    { id: 'thread', name: 'Thread', sub: 'Chat bubbles', viz: '<div class="lyc-viz viz-thread"><em class="bl"></em><em class="br"></em></div>' },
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

  // 5. Background Layer Cards (8 visual backdrops + Color Palette Pairs)
  const BGS = [
    { id: 'wallpaper', name: 'Wallpaper', sub: 'See through', cls: 'bgv-wall' },
    { id: 'black', name: 'Pure Black', sub: 'True OLED #000', cls: 'bgv-black' },
    { id: 'ambient', name: 'Ambient Blur', sub: 'Breathing cover', cls: 'bgv-ambient' },
    { id: 'mesh', name: 'Liquid Mesh', sub: 'Drifting orbs', cls: 'bgv-mesh' },
    { id: 'gradient', name: 'Dual Glow', sub: 'Custom gradient', cls: 'bgv-gradient' },
    { id: 'spotlight', name: 'Spotlight', sub: 'Stage beams', cls: 'bgv-spotlight' },
    { id: 'canvas', name: '3-Photo Canvas', sub: '3 moving photos', cls: 'bgv-canvas' },
    { id: 'video', name: 'Auto Video', sub: 'Spotify Canvas or song cover', cls: 'bgv-video' },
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

  const BG_PALETTES = [
    ['Sunset', '#3b0f3f', '#f97316'],
    ['Cyber', '#0e1338', '#ec4899'],
    ['Emerald', '#082624', '#10b981'],
    ['Midnight', '#0f172a', '#6366f1'],
    ['Sakura', '#3f102c', '#f472b6'],
    ['Gold', '#2b1e08', '#d97706'],
  ];
  const bgColor1Inp = document.createElement('input');
  bgColor1Inp.type = 'color'; bgColor1Inp.setAttribute('aria-label', 'Backdrop color 1');
  bgColor1Inp.oninput = () => setDraft({ bgColor1: bgColor1Inp.value });
  const bgColor2Inp = document.createElement('input');
  bgColor2Inp.type = 'color'; bgColor2Inp.setAttribute('aria-label', 'Backdrop color 2');
  bgColor2Inp.oninput = () => setDraft({ bgColor2: bgColor2Inp.value });
  const bgPaletteRow = h('div', 'lyc-palettes', ...BG_PALETTES.map(([name, c1, c2]) => {
    const b = h('button', 'lyc-pal');
    b.type = 'button';
    b.title = name;
    b.setAttribute('aria-label', name);
    b.style.background = `linear-gradient(135deg, ${c1}, ${c2})`;
    b.onclick = () => {
      haptic();
      const wantBg = ['mesh', 'gradient', 'spotlight'].includes(draft.bg) ? draft.bg : 'mesh';
      setDraft({ bg: wantBg, bgColor1: c1, bgColor2: c2 });
    };
    return b;
  }));
  const bgColorsRow = h('div', 'lyc-row lyc-bg-colors',
    h('label', '', 'Backdrop'),
    bgPaletteRow,
    h('div', 'lyc-color-pair', bgColor1Inp, bgColor2Inp));

  const textCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Lyric style'), h('small', '', 'How lines appear')),
    textGrid);
  const sceneCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Background')),
    bgGrid,
    bgColorsRow,
    h('small', 'lyc-video-info', 'Auto Video shares the current Spotify track ID with spotify-canva.vercel.app to find its Canvas. If unavailable, you see the cover.'),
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
  const alignRow = h('div', 'lyc-pills', ...[['left', 'Left'], ['center', 'Center'], ['right', 'Right']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); setDraft({ align: val }); };
    alignBtns.set(val, b);
    return b;
  }));

  const lineGapBtns = new Map();
  const lineGapRow = h('div', 'lyc-pills', ...[['compact', 'Tight'], ['normal', 'Normal'], ['airy', 'Airy']].map(([val, lbl]) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = lbl;
    b.onclick = () => { haptic(); setDraft({ lineGap: val }); };
    lineGapBtns.set(val, b);
    return b;
  }));

  const headerBtn = document.createElement('button');
  headerBtn.type = 'button'; headerBtn.className = 'lyc-toggle';
  headerBtn.onclick = () => { haptic(); setDraft({ showHeader: !draft.showHeader }); };

  const sideArtBtn = document.createElement('button');
  sideArtBtn.type = 'button'; sideArtBtn.className = 'lyc-toggle';
  sideArtBtn.onclick = () => { haptic(); setDraft({ showSideArt: !draft.showSideArt }); };

  const progBtn = document.createElement('button');
  progBtn.type = 'button'; progBtn.className = 'lyc-toggle';
  progBtn.onclick = () => { haptic(); setDraft({ showProgress: !draft.showProgress }); };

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

  const blurVal = h('span', '', '0%');
  const blurRange = document.createElement('input');
  blurRange.type = 'range'; blurRange.min = '0'; blurRange.max = '100'; blurRange.step = '5'; blurRange.value = '0';
  guardRange(blurRange);
  blurRange.oninput = () => { syncRangeFill(blurRange); setDraft({ bgBlur: Number(blurRange.value) }); };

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
  const offRow = h('div', 'lyc-off', mkOff('-500', -500), mkOff('-100', -100), mkOff('0', 0, true), mkOff('+100', 100), mkOff('+500', 500), offVal);

  const tuneCard = h('div', 'lyc-card',
    h('div', 'lyc-sec-head', h('span', '', 'Fine Tuning'), h('small', '', 'Preview updates live')),
    h('div', 'lyc-row', h('label', '', 'Align'), alignRow),
    h('div', 'lyc-row', h('label', '', 'Spacing'), lineGapRow),
    h('div', 'lyc-row', h('label', '', 'Display'), h('div', 'lyc-toggles', headerBtn, sideArtBtn, progBtn)),
    h('div', 'lyc-row', h('label', '', 'Motion'), speedRow),
    h('div', 'lyc-row', h('label', '', 'Dim', dimVal), dimRange),
    h('div', 'lyc-row', h('label', '', 'Blur', blurVal), blurRange),
    h('div', 'lyc-row', h('label', '', 'Size', sizeVal), sizeRange),
    h('div', 'lyc-row', h('label', '', 'Sync'), offRow),
  );

  const wavePreview = makeWave();
  const waveButtons = [];
  const choices = (key, labels) => h('div', 'lyc-pills lyc-pills-wrap', ...Object.entries(labels).map(([value, label]) => {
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

  // Style Lab: typeface, case, text finish, highlight colour, glow, screen effects, Smart Remix & Wild Shuffle
  const labBtns = [];
  const labChoices = (key, labels) => h('div', 'lyc-pills lyc-pills-wrap', ...Object.entries(labels).map(([value, label]) => {
    const button = h('button', '', label);
    button.type = 'button';
    button.onclick = () => { haptic(); setDraft({ [key]: value }); };
    labBtns.push({ button, key, value });
    return button;
  }));
  const accentInput = document.createElement('input');
  accentInput.type = 'color';
  accentInput.setAttribute('aria-label', 'Highlight colour');
  accentInput.oninput = () => setDraft({ accent: accentInput.value });
  const accentSwatches = [];
  const accentSwatchRow = h('div', 'lyc-swatches', ...['', '#ff4fd8', '#7df9ff', '#a5ead7', '#ffe9b0', '#ff8a5c', '#b69cff', '#8ace00', '#fb7185'].map((hex) => {
    const b = h('button', 'lyc-swatch');
    b.type = 'button';
    b.title = hex || 'Default white';
    b.setAttribute('aria-label', hex || 'Default white');
    b.style.background = hex || 'linear-gradient(135deg,#fff 50%,#888 50%)';
    b.onclick = () => { haptic(); setDraft({ accent: hex }); };
    accentSwatches.push({ b, hex });
    return b;
  }));
  const glowVal = h('span', '', '0%');
  const glowRange = document.createElement('input');
  glowRange.type = 'range'; glowRange.min = '0'; glowRange.max = '100'; glowRange.step = '5'; glowRange.value = '0';
  guardRange(glowRange);
  glowRange.oninput = () => { syncRangeFill(glowRange); setDraft({ glow: Number(glowRange.value) }); };

  const pick = (a) => a[Math.floor(Math.random() * a.length)];
  const smartRemix = h('button', 'lyc-act primary', '✨ Smart Remix');
  smartRemix.type = 'button';
  smartRemix.onclick = () => {
    haptic();
    const palettes = [
      { bg: 'mesh', bgColor1: '#1a0b3b', bgColor2: '#e11d98', accent: '#ff4fd8', fx: pick(['aurora', 'sparkle', 'grid']), waveColor: '#ff4fd8' },
      { bg: 'spotlight', bgColor1: '#0a2540', bgColor2: '#06b6d4', accent: '#7df9ff', fx: pick(['prism', 'rain', 'none']), waveColor: '#7df9ff' },
      { bg: 'gradient', bgColor1: '#2e1010', bgColor2: '#ea580c', accent: '#ffe9b0', fx: pick(['grain', 'vignette', 'prism']), waveColor: '#ff8a5c' },
      { bg: 'ambient', bgColor1: '#122620', bgColor2: '#10b981', accent: '#a5ead7', fx: pick(['aurora', 'rain', 'grain']), waveColor: '#a5ead7' },
      { bg: 'black', bgColor1: '#000000', bgColor2: '#1e1b4b', accent: '#b69cff', fx: pick(['vhs', 'sparkle', 'grid']), waveColor: '#b69cff' },
    ];
    const pal = pick(palettes);
    setDraft({
      ...pal,
      textStyle: pick(['karaoke', 'sing', 'neon', 'cinema', 'typewriter', 'vinyl', 'poster', 'focus', 'thread', 'classic']),
      font: pick(STUDIO_FONTS),
      textCase: pick(['normal', 'upper']),
      textFx: pick(['solid', 'gradient', 'pill', 'shadow3d']),
      glow: pick([25, 45, 65, 80]),
      waveStyle: pick(['bars', 'dots', 'ripple', 'orbit', 'equalizer']),
      showProgress: pick([true, false]),
    });
  };
  const surprise = h('button', 'lyc-act', '🎲 Wild Shuffle');
  surprise.type = 'button';
  surprise.onclick = () => {
    haptic();
    const pal = pick(BG_PALETTES);
    setDraft({
      textStyle: pick(TEXT_ENGINES),
      font: pick(STUDIO_FONTS),
      textCase: pick(TEXT_CASES),
      textFx: pick(TEXT_FXS),
      accent: pick(['#ff4fd8', '#7df9ff', '#a5ead7', '#ffe9b0', '#ff8a5c', '#b69cff', '#8ace00', '#fb7185']),
      glow: pick([0, 25, 50, 75, 95]),
      fx: pick(SCREEN_FXS),
      bg: pick(['black', 'ambient', 'wallpaper', 'mesh', 'gradient', 'spotlight']),
      bgColor1: pal[1],
      bgColor2: pal[2],
      waveStyle: pick(['bars', 'dots', 'ripple', 'orbit', 'equalizer']),
    });
  };
  const resetDefaultsBtn = h('button', 'lyc-act', '↺ Defaults');
  resetDefaultsBtn.type = 'button';
  resetDefaultsBtn.onclick = () => { haptic(); setDraft({ ...DEFAULT_STUDIO, photos: draft.photos }); };

  const labCard = h('div', 'lyc-card lyc-lab',
    h('div', 'lyc-sec-head', h('span', '', 'Style Lab'), h('small', '', 'Fonts · finish · effects')),
    h('div', 'lyc-row', h('label', '', 'Font'), labChoices('font', { sans: 'Clean', serif: 'Serif', mono: 'Mono', display: 'Bold', hand: 'Script', rounded: 'Round', condensed: 'Tall' })),
    h('div', 'lyc-row', h('label', '', 'Case'), labChoices('textCase', { normal: 'Aa', upper: 'AA', lower: 'aa' })),
    h('div', 'lyc-row', h('label', '', 'Finish'), labChoices('textFx', { solid: 'Solid', gradient: 'Gradient', outline: 'Outline', pill: 'Glass Pill', shadow3d: '3D Pop' })),
    h('div', 'lyc-row', h('label', '', 'Highlight'), accentSwatchRow, accentInput),
    h('div', 'lyc-row', h('label', '', 'Glow', glowVal), glowRange),
    h('div', 'lyc-row', h('label', '', 'Effect'), labChoices('fx', { none: 'None', grain: 'Grain', vhs: 'VHS', aurora: 'Aurora', sparkle: 'Sparkle', vignette: 'Vignette', rain: 'Rain', prism: 'Prism', grid: 'Grid' })),
    h('div', 'lyc-remix-row', smartRemix, surprise, resetDefaultsBtn));

  const waveCard = h('div', 'lyc-card lyc-waves',
    h('div', 'lyc-sec-head', h('span', '', 'Instrumental breaks'), h('small', '', '5 visualizers or Off')),
    h('div', 'lyc-wave-demo', wavePreview, waveOff),
    choices('waveStyle', { off: 'Off', bars: 'Bars', dots: 'Dots', ripple: 'Ripple', orbit: 'Rings', equalizer: 'Mirror EQ' }),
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
  stageTabBtn.setAttribute('aria-pressed', 'true');
  picTabBtn.setAttribute('aria-pressed', 'false');

  const stageTools = [
    ['Themes', 'palette', comboCard], ['Lyrics', 'scroll-text', textCard],
    ['Scene', 'image', h('div', 'lyc-scenes', sceneCard, canvasBox, fileInput)],
    ['Style', 'brush', labCard], ['Breaks', 'music-2', waveCard], ['Adjust', 'sliders-horizontal', tuneCard],
  ];
  const stageControls = h('div', 'lyc-controls-col', ...stageTools.map(([, , card]) => card));
  const stageBar = h('div', 'lyp-toolbar lyc-tools');
  stageBar.setAttribute('role', 'group');
  stageBar.setAttribute('aria-label', 'Live stage tools');
  const stagePane = h('div', 'lyc-pane', previewCard);
  stagePane.append(h('div', 'lyc-dock', dockHandle(stagePane), stageControls, stageBar));
  let stageTool = 0;
  function selectStageTool(index) {
    stageTool = (index + stageTools.length) % stageTools.length;
    stageTools.forEach(([, , card], i) => {
      card.hidden = i !== stageTool;
      stageBar.children[i].setAttribute('aria-pressed', String(i === stageTool));
    });
    stageControls.scrollTop = 0;
  }
  stageTools.forEach(([name, glyph], i) => {
    const button = toolButton(name, glyph);
    button.onclick = () => { haptic(); selectStageTool(i); };
    stageBar.append(button);
  });
  selectStageTool(0);
  bindToolSwipe(stagePane, delta => { if (!viewer) selectStageTool(stageTool + delta); });
  const picStudio = createLyricsCardStudio(ctx, () => draft, {
    engines: TEXT_ENGINES, waves: WAVE_STYLES, effects: SCREEN_FXS, textEffects: TEXT_FXS,
    presets: () => [...customPresets, ...COMBOS].map(({ name, patch }) => ({
      name, style: normalizeStudio({ ...DEFAULT_STUDIO, ...patch, offsetMs: draft.offsetMs }),
    })),
    findCanvas,
  });
  picStudio.el.hidden = true;

  const setTab = (tab) => {
    if (activeTab === tab) return;
    haptic();
    if (tab === 'pic' && viewer) stopViewer();
    activeTab = tab;
    scroller.classList.toggle('lyp-editing', tab === 'pic');
    stageTabBtn.classList.toggle('on', tab === 'stage');
    picTabBtn.classList.toggle('on', tab === 'pic');
    stageTabBtn.setAttribute('aria-pressed', String(tab === 'stage'));
    picTabBtn.setAttribute('aria-pressed', String(tab === 'pic'));
    stagePane.hidden = tab !== 'stage';
    picStudio.el.hidden = tab !== 'pic';
    scroller.scrollTop = 0;
    if (tab === 'pic') picStudio.activate();
    else window.dispatchEvent(new Event('phonebox-viewer-closed'));
  };
  stageTabBtn.onclick = () => setTab('stage');
  picTabBtn.onclick = () => setTab('pic');

  scroller.append(mediaBar, tabBar, stagePane, picStudio.el);
  box.append(scroller);

  let lastArt = '';
  const escHtml = (s) => String(s || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  function paintDraft() {
    const st = draft;
    picStudio.syncStyle(st);
    const coverUrl = artUrlFor(media) || lastArt;

    // Hot-update PWA Fullscreen Viewer live without losing fullscreen!
    if (viewer) {
      const wantKey = `${st.textStyle}:${st.offsetMs}:${st.align}`;
      if (viewerKey !== wantKey) startViewerEngine();
      else {
        stage.className = 'ly-studio-host ' + (st.textStyle === 'brat' ? 'w card w-lyrics brat' : 'w-lyrics w-lyrics-inner')
          + ` ly-text-${st.textStyle} ly-align-${st.align || 'center'} ${lookClasses(st)}`
          + (stage.classList.contains('timed') ? ' timed' : '')
          + (stage.classList.contains('plain') ? ' plain' : '')
          + (stage.classList.contains('staged') ? ` staged lk-${st.textStyle}` : '');
        paintLook(stage, st);
        updateGap(stage, viewerWave, viewer, st);
        viewerProgress.paint(st.showProgress);
      }
    }
    const modeLabel = TEXT_STYLES.find((x) => x.id === st.textStyle)?.name || st.textStyle;
    fsModeBtn.textContent = `✦ ${modeLabel}`;

    caption.hidden = st.bg !== 'video';
    paintWave(wavePreview, st, true, true);
    waveOff.hidden = st.waveStyle !== 'off';
    for (const { button, key, value } of waveButtons) button.classList.toggle('on', st[key] === value);
    if (waveColor.value !== st.waveColor) waveColor.value = st.waveColor;
    waveSize.value = String(st.waveSize);
    for (const { button, key, value } of labBtns) button.classList.toggle('on', st[key] === value);
    for (const { b, hex } of accentSwatches) b.classList.toggle('on', (st.accent || '') === hex);
    if (accentInput.value !== (st.accent || '#ffffff')) accentInput.value = st.accent || '#ffffff';
    if (bgColor1Inp.value !== st.bgColor1) bgColor1Inp.value = st.bgColor1;
    if (bgColor2Inp.value !== st.bgColor2) bgColor2Inp.value = st.bgColor2;
    glowRange.value = String(st.glow); glowVal.textContent = st.glow + '%'; syncRangeFill(glowRange);
    syncRangeFill(waveSize);
    sizeLabel.textContent = st.waveSize + '%';
    movie.update(st);

    // Highlight active buttons & combos
    for (const [id, b] of textBtns) b.classList.toggle('on', st.textStyle === id);
    for (const [id, b] of bgBtns) b.classList.toggle('on', st.bg === id);
    for (const [id, b] of alignBtns) b.classList.toggle('on', st.align === id);
    for (const [id, b] of lineGapBtns) b.classList.toggle('on', st.lineGap === id);
    for (const [id, b] of speedBtns) b.classList.toggle('on', st.speed === id);
    for (const [id, b] of canvasLayoutBtns) b.classList.toggle('on', (st.canvasLayout || 'drift') === id);
    for (const { b, match } of comboBtns) {
      b.classList.toggle('on', Object.entries(match).every(([key, value]) => st[key] === value));
    }
    headerBtn.classList.toggle('on', !!st.showHeader);
    headerBtn.textContent = st.showHeader ? 'Header: On' : 'Header: Off';
    sideArtBtn.classList.toggle('on', !!st.showSideArt);
    sideArtBtn.textContent = st.showSideArt ? 'Side Art: On' : 'Side Art: Off';
    progBtn.classList.toggle('on', !!st.showProgress);
    progBtn.textContent = st.showProgress ? 'Progress: On' : 'Progress: Off';
    dimRange.value = String(st.dim); dimVal.textContent = `${st.dim}%`; syncRangeFill(dimRange);
    blurRange.value = String(st.bgBlur); blurVal.textContent = `${st.bgBlur}%`; syncRangeFill(blurRange);
    sizeRange.value = String(st.fontScale); sizeVal.textContent = `${st.fontScale}%`; syncRangeFill(sizeRange);
    offVal.textContent = `${st.offsetMs > 0 ? '+' : ''}${st.offsetMs} ms`;
    canvasBox.classList.toggle('active', st.bg === 'canvas' || st.bg === 'video');
    bgColorsRow.classList.toggle('active', ['mesh', 'gradient', 'spotlight'].includes(st.bg));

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

    // Update Live 16:9 Mini Screen Preview (and Fullscreen host!)
    pvScreen.className = `lyc-pv-screen ${lookClasses(st)} pv-bg-${st.bg} pv-txt-${st.textStyle} pv-al-${st.align}${st.showSideArt ? ' pv-side-on' : ''}${st.canvasLayout === 'triptych' ? ' pv-canv-triptych' : ''}`;
    pvScreen.dataset.speed = st.speed;
    pvScreen.dataset.lySpeed = st.speed;
    paintLook(pvScreen, st);
    pvScreen.style.setProperty('--pv-dim', String((st.dim ?? 25) / 100));
    pvScreen.style.setProperty('--pv-scale', String((st.fontScale ?? 100) / 100));

    pvBgFx.mesh.hidden = st.bg !== 'mesh';
    pvBgFx.spot.hidden = st.bg !== 'spotlight';
    pvProgMini.hidden = !st.showProgress;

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

    pvHeader.hidden = !media?.title || !st.showHeader || !!st.showSideArt || st.textStyle === 'cinema';
    pvHeadTxt.textContent = `${media?.title || 'Song Title'} · ${media?.artist || 'Artist'}`;
    if (coverUrl) {
      if (pvHeadArt.dataset.src !== coverUrl) { pvHeadArt.dataset.src = coverUrl; pvHeadArt.src = coverUrl; }
      pvHeadArt.hidden = false;
    } else {
      pvHeadArt.hidden = true;
    }

    const lineTitle = escHtml(media?.title || 'Your lyrics in sync');
    const lineSub = escHtml(media?.artist || 'Play a song to begin');
    const wordsArr = (media?.title || 'Your lyrics in sync').split(/\s+/).filter(Boolean);
    const firstWord = escHtml(wordsArr[0] || 'SYNC');
    const halfA = escHtml(wordsArr.slice(0, Math.max(1, Math.ceil(wordsArr.length / 2))).join(' '));
    const halfB = escHtml(wordsArr.slice(Math.max(1, Math.ceil(wordsArr.length / 2))).join(' ') || 'in sync');
    if (st.textStyle === 'brat') {
      pvLines.innerHTML = `<div class="pv-brat pv-now">${escHtml(wordsArr.slice(0, 4).join(' '))}</div>`;
    } else if (st.textStyle === 'karaoke') {
      pvLines.innerHTML = `<div class="pv-dim">Live preview</div><div class="pv-now pv-ka"><span class="pv-ka-lit">${halfA}</span> <span class="pv-ka-rest">${halfB}</span></div><div class="pv-ka-next"><em>NEXT</em> ${lineSub}</div>`;
    } else if (st.textStyle === 'cinema') {
      pvLines.innerHTML = `<div class="pv-ci-bar top"></div><div class="pv-ci-mid"><div class="pv-now">${lineTitle}</div></div><div class="pv-ci-bar bot"><span>SCENE 04</span><span>01:24</span></div>`;
    } else if (st.textStyle === 'typewriter') {
      pvLines.innerHTML = `<div class="pv-dim pv-ty-old">[01:18] Previous line</div><div class="pv-now pv-ty-now"><span>[01:24]</span> ${lineTitle}<i class="pv-ty-cur"></i></div>`;
    } else if (st.textStyle === 'neon') {
      pvLines.innerHTML = `<div class="pv-now pv-neon">${lineTitle}</div><div class="pv-dim">${lineSub}</div>`;
    } else if (st.textStyle === 'poster') {
      pvLines.innerHTML = `<div class="pv-poster"><span class="pv-now">${halfA}</span><span class="pv-po-sub">${halfB}</span></div>`;
    } else if (st.textStyle === 'flash') {
      pvLines.innerHTML = `<div class="pv-now pv-flash">${firstWord}</div><div class="pv-dim">${lineTitle}</div>`;
    } else if (st.textStyle === 'vinyl') {
      pvLines.innerHTML = `<div class="pv-vinyl"><span class="pv-disc"></span><div class="pv-vtxt"><div class="pv-now">${lineTitle}</div><div class="pv-dim">${lineSub}</div></div></div>`;
    } else if (st.textStyle === 'thread') {
      pvLines.innerHTML = `<div class="pv-th"><span class="pv-bub l">Live preview</span><span class="pv-bub r pv-now">${lineTitle}</span></div>`;
    } else if (st.textStyle === 'sing') {
      pvLines.innerHTML = `<div class="pv-dim">Live preview</div><div class="pv-now pv-sing">${halfA} <span>${halfB}</span></div><div class="pv-dim">${lineSub}</div>`;
    } else if (st.textStyle === 'focus') {
      pvLines.innerHTML = `<div class="pv-now">${lineTitle}</div><div class="pv-dim">${lineSub}</div>`;
    } else {
      pvLines.innerHTML = `<div class="pv-dim">Live preview</div><div class="pv-now">${lineTitle}</div><div class="pv-dim">${lineSub}</div>`;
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
    if (media?.title || !lastArt) trackTitle.textContent = media?.title || 'Nothing playing';
    trackArtist.textContent = media?.artist || (media?.app || (lastArt ? 'Stopped' : 'Play a song on your PC'));
    const url = artUrlFor(media);
    if (url && url !== lastArt) {
      lastArt = url;
      artImg.src = url; artImg.hidden = false;
    }
    const playSvg = media?.playing
      ? '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><rect x="6" y="4" width="4" height="16"/><rect x="14" y="4" width="4" height="16"/></svg>'
      : '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 4 20 12 6 20 6 4"/></svg>';
    playBtn.innerHTML = playSvg;
    fsPlayBtn.innerHTML = playSvg;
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
      else picStudio.rememberTrack();
      if (viewer) {
        viewer.update?.(kind);
        updateGap(stage, viewerWave, viewer, draft);
        viewerProgress.paint(draft.showProgress);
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
  const bgFx = makeCreativeBackdrop();
  const photoImgs = [0, 1, 2].map((i) => {
    const img = document.createElement('img');
    img.className = 'ly-canv-img';
    img.alt = '';
    const card = h('div', `ly-canv-card ly-canv-p${i + 1}`, img);
    return { card, img };
  });
  const scrim = h('div', 'ly-canv-scrim');
  const canvasLayer = h('div', 'ly-canvas-bg', ambImg, bgFx.mesh, bgFx.spot, ...photoImgs.map((p) => p.card), scrim);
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
  const progress = makeStageProgress();
  const lyricsCol = h('div', 'ly-lyrics-col', host, breakLayer(wave));
  const stageWrap = h('div', 'ly-stage-wrap', sideArt, lyricsCol);
  box.append(canvasLayer, trackPill, stageWrap, progress.el);

  let activeEngineKey = '';
  let inner = null;
  let lastArtKey = '';

  let lastCover = '';
  const syncTrackAndPhotos = () => {
    const st = studioCache;
    if (media?.title) lastCover = artUrlFor(media);
    const coverUrl = lastCover;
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
    const showPill = st.showHeader && !showSide && st.textStyle !== 'cinema' && !!media?.title;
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
    if (ambSrc && ['canvas', 'ambient', 'video'].includes(st.bg)) {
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
      ...BG_MODES.map((b) => 'ly-bg-' + b),
      ...TEXT_ENGINES.map((t) => 'ly-text-' + t),
      'ly-align-center', 'ly-align-left', 'ly-align-right', 'ly-with-side-art', 'ly-canv-triptych', 'ly-accented', 'ly-glowing',
      ...STUDIO_FONTS.map((f) => 'ly-font-' + f),
      ...TEXT_CASES.map((c) => 'ly-case-' + c),
      ...TEXT_FXS.map((f) => 'ly-tfx-' + f),
      ...SCREEN_FXS.map((f) => 'ly-fx-' + f),
      ...LINE_GAPS.map((g) => 'ly-gap-' + g)
    );
    box.classList.add(...lookClasses(st).split(' '));
    paintLook(box, st);
    box.classList.add('ly-bg-' + bg, 'ly-text-' + textStyle, 'ly-align-' + (st.align || 'center'));
    if (st.showSideArt) box.classList.add('ly-with-side-art');
    if (st.canvasLayout === 'triptych') box.classList.add('ly-canv-triptych');
    box.dataset.lySpeed = st.speed || 'medium';

    const usesCanvasLayer = ['canvas', 'ambient', 'video', 'mesh', 'gradient', 'spotlight'].includes(bg);
    canvasLayer.hidden = !usesCanvasLayer;
    bgFx.mesh.hidden = bg !== 'mesh';
    bgFx.spot.hidden = bg !== 'spotlight';
    movie.update(st);
    syncTrackAndPhotos();
    progress.paint(st.showProgress);

    const engineKey = `${textStyle}:${Number(st.offsetMs) || 0}:${st.align || 'center'}`;
    if (engineKey !== activeEngineKey) {
      if (inner?.destroy) inner.destroy();
      activeEngineKey = engineKey;
      inner = mountLyricsEngine(host, ctx, st, createStandard, createBrat);
    } else {
      paintLook(host, st);
    }
    updateGap(host, wave, inner, st);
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
      progress.paint(studioCache.showProgress);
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
