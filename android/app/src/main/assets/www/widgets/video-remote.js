import {
  API, BROWSER, D, PANEL_HEADERS, api, emit, fmtTime, h, haptic, media, mediaPosMs,
  seekMedia, setMediaState, setVolDragging, tapPlayPause, endPlayHold, toast, volDragging,
} from '../main.js';

async function postJson(path, body, timeout = 15_000) {
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), timeout);
  try {
    const r = await fetch(API + path, {
      method: 'POST',
      signal: ctl.signal,
      cache: 'no-store',
      headers: { ...PANEL_HEADERS, 'Content-Type': 'application/json', 'X-PhoneBox-Timeout': String(timeout) },
      body: JSON.stringify(body),
    });
    if (!r.ok) {
      if (BROWSER && r.status === 403) toast('View-only browser cannot change this');
      throw new Error('HTTP ' + r.status);
    }
    const ct = r.headers.get('content-type') || '';
    return ct.includes('json') ? await r.json() : await r.text();
  } finally {
    clearTimeout(timer);
  }
}

const pad2 = (n) => String(n).padStart(2, '0');
const fmtRemain = (posMs, durMs) => (durMs > 0 ? '−' + fmtTime(Math.max(0, durMs - posMs)) : '');
const epCode = (v) => (v?.season != null && v?.episode != null ? `S${pad2(v.season)}E${pad2(v.episode)}`
  : v?.season != null ? `S${pad2(v.season)}` : '');

const svg = (paths) => {
  const el = document.createElement('span');
  el.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true">${paths}</svg>`;
  return el.firstElementChild;
};

const ICONS = {
  back: () => svg('<path d="M15 6l-6 6 6 6" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/>'),
  search: () => svg('<circle cx="11" cy="11" r="6.5" fill="none" stroke="currentColor" stroke-width="2"/><path d="M16 16l4.5 4.5" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>'),
  prev: () => svg('<path d="M6 5h2v14H6zM20 5v14L9.5 12z" fill="currentColor"/>'),
  next: () => svg('<path d="M16 5h2v14h-2zM4 5v14l10.5-7z" fill="currentColor"/>'),
  play: () => svg('<path d="M8 5v14l11-7z" fill="currentColor"/>'),
  pause: () => svg('<path d="M7 5h4v14H7zM13 5h4v14h-4z" fill="currentColor"/>'),
  vol: () => svg('<path d="M4 9v6h4l5 4V5L8 9zm11.5 3a4.5 4.5 0 0 0-2.5-4v8a4.5 4.5 0 0 0 2.5-4z" fill="currentColor"/>'),
  mute: () => svg('<path d="M4 9v6h4l5 4V5L8 9zm12.6 3 2.2-2.2-1.4-1.4-2.2 2.2-2.2-2.2-1.4 1.4 2.2 2.2-2.2 2.2 1.4 1.4 2.2-2.2 2.2 2.2 1.4-1.4z" fill="currentColor"/>'),
  full: () => svg('<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>'),
  cc: () => svg('<rect x="3" y="5" width="18" height="14" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.9"/><path d="M10.2 10.6a2 2 0 1 0 0 2.8M16.2 10.6a2 2 0 1 0 0 2.8" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"/>'),
  audio: () => svg('<path d="M5 10v4M9 7v10M13 9v6M17 6v12M21 10v4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>'),
  focus: () => svg('<rect x="3" y="4" width="18" height="13" rx="2" fill="none" stroke="currentColor" stroke-width="1.9"/><path d="M8 20h8M12 17v3" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"/>'),
  film: () => svg('<rect x="3" y="5" width="18" height="14" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.9"/><path d="M8 5v14M16 5v14M3 9.5h5M3 14.5h5M16 9.5h5M16 14.5h5" stroke="currentColor" stroke-width="1.6"/>'),
  back10: () => svg('<path d="M12 5a7 7 0 1 1-6.7 9" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/><path d="M12 2.5L8.5 5 12 7.5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>'),
  fwd10: () => svg('<path d="M12 5a7 7 0 1 0 6.7 9" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/><path d="M12 2.5L15.5 5 12 7.5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>'),
};

let activeOverlay = null;

export function openVideoRemote(options = {}) {
  if (activeOverlay) {
    activeOverlay.focus?.();
    return activeOverlay;
  }

  const perApp = options.perApp === true;
  const previousFocus = document.activeElement;

  const backdrop = h('div', 'vr-backdrop');
  const ambient = h('div', 'vr-ambient');
  const scrim = h('div', 'vr-scrim');
  const shell = h('section', 'vr-shell');
  shell.setAttribute('role', 'dialog');
  shell.setAttribute('aria-modal', 'true');
  shell.setAttribute('aria-label', 'Video Remote');
  shell.tabIndex = -1;

  // Header
  const closeBtn = h('button', 'vr-icon-btn vr-close', ICONS.back());
  closeBtn.type = 'button';
  closeBtn.setAttribute('aria-label', 'Close video remote');

  const sourceLine = h('div', 'vr-header-sub', '');
  const headerTitle = h('div', 'vr-header-title', 'Video Remote');
  const headerMid = h('div', 'vr-header-mid', headerTitle, sourceLine);

  const searchBtn = h('button', 'vr-icon-btn vr-search-toggle', ICONS.search());
  searchBtn.type = 'button';
  searchBtn.setAttribute('aria-label', 'Fix match or search');
  searchBtn.title = 'Fix match / Search';

  const header = h('header', 'vr-header', closeBtn, headerMid, searchBtn);

  // Hero (Poster + Metadata)
  const posterImg = h('img', 'vr-poster-img');
  posterImg.alt = '';
  posterImg.draggable = false;
  const posterPh = h('div', 'vr-poster-ph', ICONS.film());
  const posterWrap = h('div', 'vr-poster-wrap', posterImg, posterPh);

  const badge = h('div', 'vr-badge', '');
  const titleEl = h('h1', 'vr-title', '');
  const subEl = h('div', 'vr-sub', '');
  const metaEl = h('div', 'vr-meta', '');
  const overviewEl = h('p', 'vr-overview', '');
  const heroInfo = h('div', 'vr-hero-info', badge, titleEl, subEl, metaEl, overviewEl);
  const hero = h('div', 'vr-hero', posterWrap, heroInfo);

  // Progress / Scrubber
  const fill = h('div', 'vr-bar-fill');
  const tip = h('div', 'vr-scrub-tip', '0:00');
  const bar = h('div', 'vr-bar', fill, tip);
  bar.setAttribute('role', 'slider');
  bar.setAttribute('aria-label', 'Video position');
  bar.setAttribute('aria-valuemin', '0');
  bar.tabIndex = 0;
  const posEl = h('span', 'vr-pos', '0:00');
  const durEl = h('span', 'vr-dur', '0:00');
  const progressWrap = h('div', 'vr-progress', bar, h('div', 'vr-times', posEl, durEl));

  const resumeText = h('span', 'vr-resume-txt', '');
  const resumeGo = h('button', 'vr-resume-go', 'Continue');
  resumeGo.type = 'button';
  const resumeDismiss = h('button', 'vr-resume-x', '✕');
  resumeDismiss.type = 'button';
  resumeDismiss.setAttribute('aria-label', 'Dismiss continue prompt');
  const resumeBar = h('div', 'vr-resume', resumeText, resumeGo, resumeDismiss);
  resumeBar.hidden = true;

  // Primary Transport Row (-30s, -10s, Play/Pause, +10s, +30s)
  const mkSkip = (sec) => {
    const b = h('button', 'vr-skip', h('span', 'vr-skip-ico', sec < 0 ? ICONS.back10() : ICONS.fwd10()), h('span', 'vr-skip-lbl', `${sec > 0 ? '+' : '−'}${Math.abs(sec)}s`));
    b.type = 'button';
    b.setAttribute('aria-label', sec < 0 ? `Back ${Math.abs(sec)} seconds` : `Forward ${sec} seconds`);
    b.dataset.sec = String(sec);
    return b;
  };
  const back30 = mkSkip(-30);
  const back10 = mkSkip(-10);
  const playBtn = h('button', 'vr-play', h('span', 'vr-i-play', ICONS.play()), h('span', 'vr-i-pause', ICONS.pause()));
  playBtn.type = 'button';
  playBtn.setAttribute('aria-label', 'Play or pause');
  const fwd10 = mkSkip(10);
  const fwd30 = mkSkip(30);
  const transport = h('div', 'vr-transport', back30, back10, playBtn, fwd10, fwd30);

  // Secondary Quick Video Actions Row
  const mkAct = (key, label, ico) => {
    const b = h('button', 'vr-act', h('span', 'vr-act-ico', ico), h('span', 'vr-act-lbl', label));
    b.type = 'button';
    b.dataset.act = key;
    return b;
  };
  const actionsRow = h('div', 'vr-actions',
    mkAct('prev', 'Prev', ICONS.prev()),
    mkAct('fullscreen', 'Full', ICONS.full()),
    mkAct('subtitles', 'Subs', ICONS.cc()),
    mkAct('audio', 'Audio', ICONS.audio()),
    mkAct('focus', 'Focus', ICONS.focus()),
    mkAct('next', 'Next', ICONS.next()),
  );

  // Volume Row
  const muteBtn = h('button', 'vr-mute', h('span', 'vr-v-on', ICONS.vol()), h('span', 'vr-v-off', ICONS.mute()));
  muteBtn.type = 'button';
  muteBtn.setAttribute('aria-label', 'Mute');
  const volSlider = document.createElement('input');
  volSlider.type = 'range';
  volSlider.className = 'vr-vol-slider';
  volSlider.min = '0';
  volSlider.max = '100';
  volSlider.step = '1';
  volSlider.value = '50';
  volSlider.setAttribute('aria-label', 'Volume');
  const volVal = h('span', 'vr-vol-val', '--');
  const volumeRow = h('div', 'vr-volume', muteBtn, volSlider, volVal);

  const controlsCol = h('div', 'vr-controls-col', resumeBar, progressWrap, transport, actionsRow, volumeRow);
  const body = h('div', 'vr-body', hero, controlsCol);

  // Fix Match / Search Drawer
  const searchInput = document.createElement('input');
  searchInput.type = 'search';
  searchInput.className = 'vr-search-input';
  searchInput.placeholder = 'Search movie or TV show…';
  searchInput.autocomplete = 'off';

  const seasonInput = document.createElement('input');
  seasonInput.type = 'number';
  seasonInput.className = 'vr-num-input';
  seasonInput.placeholder = 'S';
  seasonInput.min = '0';
  seasonInput.max = '99';
  seasonInput.setAttribute('aria-label', 'Season number');

  const epInput = document.createElement('input');
  epInput.type = 'number';
  epInput.className = 'vr-num-input';
  epInput.placeholder = 'E';
  epInput.min = '0';
  epInput.max = '999';
  epInput.setAttribute('aria-label', 'Episode number');

  const searchSubmit = h('button', 'vr-search-go', 'Search');
  searchSubmit.type = 'submit';

  const searchForm = h('form', 'vr-search-form', searchInput, seasonInput, epInput, searchSubmit);
  const searchStatus = h('div', 'vr-search-status', '');
  const searchResults = h('div', 'vr-search-results');

  const autoBtn = h('button', 'vr-foot-btn', 'Auto detect');
  autoBtn.type = 'button';
  const musicBtn = h('button', 'vr-foot-btn', 'Treat as Music');
  musicBtn.type = 'button';
  const searchDone = h('button', 'vr-foot-btn vr-foot-primary', 'Done');
  searchDone.type = 'button';
  const searchFooter = h('div', 'vr-search-foot', autoBtn, musicBtn, searchDone);

  const searchDrawer = h('div', 'vr-search', searchForm, searchStatus, searchResults, searchFooter);
  searchDrawer.hidden = true;

  shell.append(header, body, searchDrawer);
  backdrop.append(ambient, scrim, shell);

  let closed = false;
  let timer = 0;
  let lastArtId = 0;
  let scrub = null;
  let volTimer = 0;
  let volRelease = 0;
  let searchOpen = false;

  const cur = () => (media && !media.phone ? media : null);
  const audioNow = () => (perApp ? (D.state?.mediaAudio || D.state?.audio) : D.state?.audio);

  const applyPoster = (artId) => {
    const id = Number(artId) || 0;
    if (id === lastArtId) return;
    lastArtId = id;
    if (id > 0) {
      const url = `${API}/art?id=${id}`;
      posterImg.onload = () => {
        posterImg.classList.add('on');
        ambient.style.backgroundImage = `url("${url}")`;
      };
      posterImg.onerror = () => {
        posterImg.classList.remove('on');
        ambient.style.backgroundImage = '';
      };
      posterImg.src = url;
    } else {
      posterImg.classList.remove('on');
      posterImg.removeAttribute('src');
      ambient.style.backgroundImage = '';
    }
  };

  const paintProgress = (m, posMsOverride = null) => {
    if (!m || !(m.durMs > 0)) {
      fill.style.width = '0%';
      posEl.textContent = '0:00';
      durEl.textContent = '';
      bar.setAttribute('aria-valuemax', '0');
      bar.setAttribute('aria-disabled', 'true');
      return;
    }
    const pos = Math.max(0, Math.min(m.durMs, posMsOverride ?? mediaPosMs(m)));
    const pct = (pos / m.durMs) * 100;
    fill.style.width = `${pct.toFixed(2)}%`;
    bar.style.setProperty('--tip', `${pct.toFixed(2)}%`);
    tip.textContent = fmtTime(pos);
    posEl.textContent = fmtTime(pos);
    durEl.textContent = `${fmtRemain(pos, m.durMs)} / ${fmtTime(m.durMs)}`;
    bar.setAttribute('aria-valuemax', String(Math.max(1, Math.round(m.durMs / 1000))));
    bar.setAttribute('aria-valuenow', String(Math.round(pos / 1000)));
    bar.setAttribute('aria-disabled', String(!m.canSeek));
  };

  const paint = () => {
    const m = cur();
    const v = m?.video || null;
    shell.classList.toggle('is-playing', !!m?.playing);
    shell.classList.toggle('is-idle', !m || !!m.idle);

    if (!m || m.idle) {
      headerTitle.textContent = 'Video Remote';
      sourceLine.textContent = 'Nothing playing on PC';
      badge.textContent = 'IDLE';
      badge.hidden = false;
      titleEl.textContent = 'No active video';
      subEl.textContent = '';
      subEl.hidden = true;
      metaEl.textContent = '';
      metaEl.hidden = true;
      overviewEl.textContent = '';
      overviewEl.hidden = true;
      resumeBar.hidden = true;
      applyPoster(0);
      paintProgress(null);
      return;
    }

    const code = epCode(v);
    const kindLabel = code ? code : v?.kind === 'movie' ? 'MOVIE' : v?.kind === 'series' ? 'SERIES' : 'VIDEO';
    headerTitle.textContent = m.app || 'Video';

    const posterTag = v?.posterKind === 'season' && v?.season != null
      ? `Season ${v.season} Poster`
      : v?.posterKind === 'movie' ? 'Official Poster'
        : v?.posterKind === 'still' ? 'Episode Still'
          : v?.status === 'loading' ? 'Searching online…' : '';
    sourceLine.textContent = [v?.source && v.source !== 'Normalized' ? v.source : '', posterTag].filter(Boolean).join(' · ') || 'Normalized';

    badge.textContent = kindLabel;
    badge.hidden = false;
    titleEl.textContent = v?.title || m.title || 'Unknown video';

    const subText = v?.episodeTitle
      ? (code ? `${code} — ${v.episodeTitle}` : v.episodeTitle)
      : (v?.kind === 'episode' && code ? code : (!v && m.artist ? m.artist : ''));
    subEl.textContent = subText;
    subEl.hidden = !subText;

    const metaParts = [
      v?.year ? String(v.year) : '',
      v?.rating ? `★ ${Number(v.rating).toFixed(1)}` : '',
      v?.genres || '',
      v?.imdbId ? v.imdbId : '',
    ].filter(Boolean);
    metaEl.textContent = metaParts.join(' · ');
    metaEl.hidden = metaParts.length === 0;

    overviewEl.textContent = v?.overview || '';
    overviewEl.hidden = !v?.overview;

    const resumeMs = v?.resumePosMs > 0 ? v.resumePosMs : 0;
    resumeBar.hidden = !resumeMs;
    if (resumeMs) {
      resumeText.textContent = `Left off at ${fmtTime(resumeMs)} — Continue?`;
      resumeGo.textContent = `▶ ${fmtTime(resumeMs)}`;
    }

    const effectiveArtId = (v?.posterArtId && v.posterArtId > 0) ? v.posterArtId : m.artId;
    applyPoster(effectiveArtId);

    if (!scrub) paintProgress(m);

    const a = audioNow();
    const unavailable = !a || a.canControl === false;
    volSlider.disabled = unavailable;
    muteBtn.disabled = unavailable;
    shell.classList.toggle('is-muted', !!a?.muted);
    if (a) {
      if (!volDragging) {
        volSlider.value = String(a.volume);
        volSlider.style.setProperty('--p', `${a.volume}%`);
        volVal.textContent = `${a.volume}%`;
      }
    } else {
      volVal.textContent = '--';
    }
  };

  // Interactive progress scrubbing
  const msFromClientX = (clientX, m) => {
    const r = bar.getBoundingClientRect();
    const f = Math.min(1, Math.max(0, (clientX - r.left) / Math.max(1, r.width)));
    return Math.round(f * m.durMs);
  };
  bar.addEventListener('pointerdown', (e) => {
    const m = cur();
    if (!m || !(m.durMs > 0) || !m.canSeek) return;
    e.preventDefault();
    try { bar.setPointerCapture(e.pointerId); } catch {}
    scrub = { id: e.pointerId, ms: msFromClientX(e.clientX, m) };
    bar.classList.add('scrubbing');
    paintProgress(m, scrub.ms);
  });
  bar.addEventListener('pointermove', (e) => {
    if (!scrub || scrub.id !== e.pointerId) return;
    const m = cur();
    if (!m || !(m.durMs > 0)) return;
    scrub.ms = msFromClientX(e.clientX, m);
    paintProgress(m, scrub.ms);
  });
  const finishScrub = (commit) => {
    if (!scrub) return;
    const ms = scrub.ms;
    scrub = null;
    bar.classList.remove('scrubbing');
    const m = cur();
    if (!commit || !m || !(m.durMs > 0) || !m.canSeek) return;
    haptic();
    seekMedia(ms, m);
    api(`/media/seek?ms=${ms}`, 'POST').catch(() => {});
  };
  bar.addEventListener('pointerup', (e) => { if (scrub?.id === e.pointerId) finishScrub(true); });
  bar.addEventListener('pointercancel', (e) => { if (scrub?.id === e.pointerId) finishScrub(false); });

  // Transport controls
  resumeGo.addEventListener('click', async () => {
    const m = cur();
    const ms = m?.video?.resumePosMs;
    if (!m || !(ms > 0)) return;
    haptic();
    seekMedia(ms, m);
    paintProgress(m, ms);
    resumeBar.hidden = true;
    try {
      const res = await api('/media/video-resume', 'POST', 6000);
      if (res?.media) setMediaState(res.media);
      emit('tick');
    } catch { toast('Could not jump to saved time'); }
  });
  resumeDismiss.addEventListener('click', async () => {
    haptic();
    resumeBar.hidden = true;
    try {
      const res = await api('/media/video-resume?dismiss=true', 'POST', 5000);
      if (res?.media) setMediaState(res.media);
      emit('tick');
    } catch {}
  });
  playBtn.addEventListener('click', async () => {
    const m = cur();
    if (!m || m.idle) return;
    haptic();
    const hold = tapPlayPause(m);
    shell.classList.toggle('is-playing', m.playing);
    try {
      const res = await api('/media/playpause', 'POST');
      if (res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
      emit('tick');
    } catch {
      endPlayHold(hold);
    }
  });

  [back30, back10, fwd10, fwd30].forEach((btn) => {
    btn.addEventListener('click', async () => {
      const m = cur();
      if (!m || m.idle) return;
      const deltaSec = Number(btn.dataset.sec) || 0;
      haptic();
      if (m.canSeek && m.durMs > 0) {
        const nextMs = Math.max(0, Math.min(m.durMs, Math.round(mediaPosMs(m) + deltaSec * 1000)));
        seekMedia(nextMs, m);
        paintProgress(m, nextMs);
      }
      try {
        const res = await api(`/media/skip?deltaSec=${deltaSec}`, 'POST');
        if (res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
        emit('tick');
      } catch {
        toast('Could not skip playback');
      }
    });
  });

  // Secondary action row
  actionsRow.addEventListener('click', async (e) => {
    const btn = e.target.closest?.('[data-act]');
    if (!btn) return;
    const act = btn.dataset.act;
    haptic();
    if (act === 'prev' || act === 'next') {
      try {
        const res = await api(`/media/${act}`, 'POST');
        if (res && typeof res === 'object' && 'media' in res) setMediaState(res.media);
        emit('tick');
      } catch { toast(`Could not send ${act}`); }
      return;
    }
    try {
      await api(`/media/video-action?action=${encodeURIComponent(act)}`, 'POST');
    } catch {
      toast(act === 'focus' ? 'Player window not found' : `Could not toggle ${act}`);
    }
  });

  // Volume slider + Mute
  volSlider.addEventListener('input', () => {
    clearTimeout(volRelease);
    setVolDragging(volSlider, true);
    const level = Number(volSlider.value);
    volSlider.style.setProperty('--p', `${level}%`);
    volVal.textContent = `${level}%`;
    clearTimeout(volTimer);
    volTimer = setTimeout(() => {
      api(`${perApp ? '/media/volume' : '/volume'}?level=${level}`, 'POST').catch(() => {});
    }, 100);
  });
  const endVolDrag = () => {
    clearTimeout(volRelease);
    volRelease = setTimeout(() => setVolDragging(volSlider, false), 550);
  };
  volSlider.addEventListener('change', endVolDrag);
  volSlider.addEventListener('pointerup', endVolDrag);
  volSlider.addEventListener('touchend', endVolDrag);

  muteBtn.addEventListener('click', async () => {
    haptic();
    try {
      const a = await api(perApp ? '/media/volume?op=mute' : '/volume?op=mute', 'POST');
      if (a && typeof a === 'object') {
        if (!perApp) D.state.audio = a;
        else if (a.perApp) D.state.mediaAudio = a;
        else { D.state.mediaAudio = null; D.state.audio = a; }
        paint();
        emit('state');
      }
    } catch {}
  });

  // Fix Match / Search drawer
  const toggleSearch = (open) => {
    searchOpen = open;
    searchDrawer.hidden = !open;
    body.hidden = open;
    if (open) {
      const m = cur();
      const v = m?.video;
      searchInput.value = v?.title || m?.title || '';
      seasonInput.value = v?.season != null ? String(v.season) : '';
      epInput.value = v?.episode != null ? String(v.episode) : '';
      searchStatus.textContent = '';
      searchResults.replaceChildren();
      setTimeout(() => searchInput.focus(), 40);
      if (searchInput.value.trim().length >= 2) runSearch();
    }
  };

  const runSearch = async () => {
    const q = searchInput.value.trim();
    if (q.length < 2) { searchStatus.textContent = 'Type at least 2 characters.'; return; }
    const s = seasonInput.value.trim();
    const ep = epInput.value.trim();
    searchStatus.textContent = 'Searching IMDb & TVMaze…';
    searchResults.replaceChildren();
    try {
      const params = new URLSearchParams({ q });
      if (s !== '') params.set('season', s);
      if (ep !== '') params.set('episode', ep);
      const res = await api(`/media/video-search?${params.toString()}`, 'GET', 20_000);
      const items = Array.isArray(res?.results) ? res.results : [];
      if (!items.length) { searchStatus.textContent = 'No matches found.'; return; }
      searchStatus.textContent = `${items.length} match${items.length === 1 ? '' : 'es'} — tap one to apply`;
      searchResults.replaceChildren(...items.map((item) => {
        const row = h('button', 'vr-result');
        row.type = 'button';
        const thumb = h('div', 'vr-result-thumb');
        if (item.posterArtId > 0) {
          const im = h('img', '');
          im.src = `${API}/art?id=${item.posterArtId}`;
          im.alt = '';
          thumb.append(im);
        } else {
          thumb.append(ICONS.film());
        }
        const info = h('div', 'vr-result-info');
        info.append(h('div', 'vr-result-title', item.title));
        const meta = [
          item.year ? String(item.year) : '',
          item.kind === 'series' ? 'TV Series' : 'Movie',
          item.rating ? `★ ${Number(item.rating).toFixed(1)}` : '',
          item.source || '',
        ].filter(Boolean).join(' · ');
        info.append(h('div', 'vr-result-meta', meta));
        row.append(thumb, info);
        row.addEventListener('click', async () => {
          haptic();
          searchStatus.textContent = 'Applying match & fetching poster…';
          try {
            const payload = {
              title: item.title,
              kind: item.kind,
              imdbId: item.imdbId || null,
              tvMazeId: item.tvMazeId || null,
              year: item.year || null,
              season: s !== '' ? Number(s) : null,
              episode: ep !== '' ? Number(ep) : null,
              posterUrl: item.posterUrl || null,
              posterArtId: item.posterArtId || 0,
            };
            const applied = await postJson('/media/video-select', payload, 20_000);
            if (applied?.media) setMediaState(applied.media);
            emit('state');
            toggleSearch(false);
            paint();
          } catch {
            searchStatus.textContent = 'Could not apply match.';
          }
        });
        return row;
      }));
    } catch {
      searchStatus.textContent = 'Search failed. Check internet / proxy.';
    }
  };

  searchBtn.addEventListener('click', () => { haptic(); toggleSearch(!searchOpen); });
  searchDone.addEventListener('click', () => { haptic(); toggleSearch(false); });
  searchForm.addEventListener('submit', (e) => { e.preventDefault(); haptic(); runSearch(); });

  autoBtn.addEventListener('click', async () => {
    haptic();
    try {
      const res = await postJson('/media/video-select', { reset: true }, 10_000);
      if (res?.media) setMediaState(res.media);
      emit('state');
      toggleSearch(false);
      paint();
    } catch { toast('Could not reset'); }
  });

  musicBtn.addEventListener('click', async () => {
    haptic();
    try {
      const res = await postJson('/media/video-select', { kindOverride: 'music' }, 10_000);
      if (res?.media) setMediaState(res.media);
      emit('state');
      dismiss();
    } catch { toast('Could not update'); }
  });

  const dismiss = () => {
    if (closed) return;
    closed = true;
    activeOverlay = null;
    clearInterval(timer);
    clearTimeout(volTimer);
    clearTimeout(volRelease);
    setVolDragging(volSlider, false);
    document.body.classList.remove('pb-video-open');
    document.removeEventListener('keydown', onKey);
    backdrop.remove();
    if (previousFocus?.isConnected) previousFocus.focus();
  };

  const onKey = (e) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      if (searchOpen) toggleSearch(false);
      else dismiss();
    }
  };

  closeBtn.addEventListener('click', () => {
    haptic();
    if (searchOpen) toggleSearch(false);
    else dismiss();
  });
  document.addEventListener('keydown', onKey);
  document.body.classList.add('pb-video-open');
  document.body.append(backdrop);
  paint();
  timer = setInterval(paint, 250);
  closeBtn.focus();

  activeOverlay = backdrop;
  return backdrop;
}
