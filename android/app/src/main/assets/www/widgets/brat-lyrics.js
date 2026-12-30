import { D, api, h, haptic, icon, media, mediaPosMs, mediaRate, lyricPosition, scrollBehavior, seekMedia, t } from '../main.js';

// ---------------------------------------------------------------- lyrics (LRCLIB and Lyrics.ovh, asked by the agent)

/** Timed lyrics in LRC form ("[01:02.50] words") as [{ ms, text }] in time order; lines without a time are left out. */
export function parseLrc(text) {
  const lines = [];
  for (const raw of String(text || '').split(/\r?\n/)) {
    const lead = raw.match(/^\s*(?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+/);
    if (!lead) continue;
    const stamps = [...lead[0].matchAll(/\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]/g)];
    const words = raw.slice(lead[0].length).trim();
    // a line sung twice carries two times: "[00:10.00][01:20.00] chorus"
    for (const m of stamps) lines.push({ ms: Math.round((+m[1] * 60 + parseFloat(m[2].replace(':', '.'))) * 1000), text: words });
  }
  return lines.sort((a, b) => a.ms - b.ms);
}

// Line-only LRC: divide the interval by word length, reserving a beat for punctuation.
// Cap long instrumental gaps and the outro so they don't stretch a short phrase.
export function bratCues(line, nextMs, duration, supplied) {
  if (!line?.text) return [];
  const words = line.text.match(/\S+\s*/gu) || [];
  const real = supplied?.filter(p => Number.isFinite(p.ms) && typeof p.text === 'string');
  if (real?.length && (words.length === 1 || real.some(p => p.ms !== real[0].ms))) {
    // Group syllable timestamps by the original word boundaries, retaining punctuation.
    const compact = s => s.replace(/\s+/gu, "");
    if (compact(real.map(p => p.text).join("")) === compact(line.text)) {
      let index = 0, chars = 0, start = 0;
      return words.map(text => {
        while (index < real.length-1 && chars + compact(real[index].text).length <= start)
          chars += compact(real[index++].text).length;
        start += compact(text).length;
        return {ms:real[index].ms, text};
      });
    }
    return real;
  }
  const weights = words.map(w => 1 + Math.min(9, w.trim().length) * .14 + (/[.,!?;:،؟…]\s*$/u.test(w) ? .55 : 0));
  const total = weights.reduce((a, b) => a + b, 0);
  const available = (nextMs ?? duration) - line.ms;
  const span = Math.min(available > 0 ? available : Infinity, total * 390);
  let elapsed = 0;
  return words.map((text, i) => {
    const ms = line.ms + Math.round(span * elapsed / total);
    elapsed += weights[i];
    return { ms, text };
  });
}

/** The index of the line being sung at `ms` (the last one that has started), or -1 before the first. */
export function lyricAt(lines, ms) {
  let lo = 0, hi = lines.length - 1, at = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (lines[mid].ms <= ms) { at = mid; lo = mid + 1; } else hi = mid - 1;
  }
  return at;
}

/** Per-player timing offsets from lines like "Apple Music=1000" (ms) as a Map of lower-case player name → clamped ms. */
export function parsePlayerOffsets(list) {
  const map = new Map();
  for (const raw of Array.isArray(list) ? list : []) {
    const at = String(raw).lastIndexOf('=');
    const value = String(raw).slice(at + 1).trim();
    const ms = Number(value);
    // "Spotify=" (no value) is skipped, not read as 0: Number('') is 0 and would replace the general offset
    if (at < 1 || value === '' || !Number.isFinite(ms)) continue;
    map.set(String(raw).slice(0, at).trim().toLowerCase(), Math.max(-5000, Math.min(5000, Math.round(ms))));
  }
  return map;
}

/** The offset for the player named `app`: its own line when it has one, else the widget's general offset. */
export function offsetFor(perPlayer, app, general) {
  const own = perPlayer.get(String(app || '').trim().toLowerCase());
  return own === undefined ? general : own;
}

export function openLyricsView(widgetRef, options = {}) {
  const previousFocus = document.activeElement;
  const backdrop = h('div', 'lyrics-view-backdrop');
  const view = h('section', 'lyrics-view');
  const heading = h('h1', 'lyrics-view-heading', t('w.lyrics.title'));
  const close = h('button', 'lyrics-view-close', icon('x'));
  const title = h('div', 'lyrics-view-track-title');
  const artist = h('div', 'lyrics-view-track-artist');
  const list = h('div', 'lyrics-view-list');
  const note = h('div', 'lyrics-view-note');
  const credit = h('div', 'lyrics-view-credit');
  heading.id = 'lyrics-view-heading';
  close.type = 'button';
  close.setAttribute('aria-label', 'Close lyrics');
  view.setAttribute('role', 'dialog');
  view.setAttribute('aria-modal', 'true');
  view.setAttribute('aria-labelledby', heading.id);
  view.tabIndex = -1;
  list.setAttribute('aria-live', 'off');
  note.setAttribute('role', 'status');
  view.append(h('header', 'lyrics-view-header', heading, close), h('div', 'lyrics-view-track', title, artist), list, note, credit);
  backdrop.append(view);

  const offset = Math.max(-5000, Math.min(5000, Number(options.offset) || 0));
  const perPlayer = parsePlayerOffsets(options.playerOffsets);
  const plainToo = options.plain !== false;
  let track = '', result = null, lines = [], rows = [], shown = -2, timedShown = null;
  let loading = false, retryAt = 0, requestGen = 0, timer = 0, closed = false;
  const trackKey = (m) => (m?.title && !m.phone ? [m.app, m.title, m.artist, m.album, m.durMs].join('\n') : '');
  const hasPosition = () => Number(media?.durMs) > 0;
  const say = (text) => { note.textContent = text; note.hidden = !text; };
  const follow = (jump = false) => {
    if (!rows.length || !media) return;
    const pos = mediaPosMs(media) + offsetFor(perPlayer, media.app, offset);
    const at = lyricAt(lines, pos);
    if (at === shown && !jump) return;
    shown = at;
    rows.forEach((row, i) => {
      row.classList.toggle('now', i === at);
      row.classList.toggle('past', i < at);
      if (i === at) row.setAttribute('aria-current', 'true'); else row.removeAttribute('aria-current');
    });
    const row = rows[Math.max(0, at)];
    if (!row) return;
    const top = row.offsetTop - list.clientHeight / 2 + row.offsetHeight / 2;
    list.scrollTo?.({ top, behavior: scrollBehavior() });
  };
  const asPage = (texts) => texts.map((line) => h('div', 'lyric-view-line', line.trim() || ' '));
  const paint = () => {
    rows = []; shown = -2; timedShown = null;
    view.classList.remove('timed', 'plain');
    title.textContent = media?.title && !media.phone ? media.title : '';
    artist.textContent = media?.artist && !media.phone ? media.artist : '';
    credit.textContent = result?.status === 'ok' ? (result.source || 'LRCLIB') : '';
    if (!track) { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
    if (!widgetRef) { list.replaceChildren(); say(t('w.lyrics.off')); return; }
    if (loading || !result) { list.replaceChildren(); say(t('w.lyrics.loading')); return; }
    const status = result.status;
    if (status === 'off') { list.replaceChildren(); say(t('w.lyrics.off')); return; }
    if (status === 'idle') { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
    if (status !== 'ok' && status !== 'notfound') { list.replaceChildren(); say(t('w.lyrics.error')); return; }
    if (status === 'notfound' || (status === 'ok' && !result.instrumental && !lines.length && !(plainToo && String(result.plain || '').trim()))) {
      list.replaceChildren(); say(t('w.lyrics.notFound')); return;
    }
    if (result.instrumental && !lines.length) { list.replaceChildren(); say(t('w.lyrics.instrumental')); return; }
    if (lines.length && hasPosition()) {
      view.classList.add('timed');
      timedShown = true;
      rows = lines.map((line) => h('div', 'lyric-view-line' + (line.text ? '' : ' gap'), line.text || icon('music')));
      list.replaceChildren(...rows);
      say('');
      follow(true);
      return;
    }
    view.classList.add('plain');
    if (lines.length) {
      timedShown = false;
      list.replaceChildren(...asPage(lines.map((line) => line.text)));
      say(t('w.lyrics.noPosition'));
    } else {
      list.replaceChildren(...asPage(String(result.plain).split(/\r?\n/)));
      say(t('w.lyrics.plain'));
    }
    list.scrollTop = 0;
  };
  const fetchFor = async (key) => {
    const gen = ++requestGen;
    if (!key || !widgetRef) {
      loading = false;
      result = { status: key ? 'off' : 'idle' };
      lines = [];
      paint();
      return;
    }
    loading = true; result = null; lines = []; paint();
    let answer;
    try { answer = await api(`/lyrics?widget=${encodeURIComponent(widgetRef)}`, 'GET', 45_000); }
    catch (_) { answer = { status: 'error' }; }
    if (closed || gen !== requestGen || key !== track) return;
    loading = false;
    result = answer && typeof answer === 'object' ? answer : { status: 'error' };
    if (result.status === 'error') retryAt = Date.now() + 30_000;
    lines = result.synced ? parseLrc(result.synced) : [];
    paint();
  };
  const update = () => {
    const key = trackKey(media);
    if (key !== track) { track = key; fetchFor(key); return; }
    if (key && result?.status === 'error' && !loading && Date.now() > retryAt) { fetchFor(key); return; }
    if (timedShown !== null && timedShown !== hasPosition()) paint();
    else if (timedShown) follow();
  };
  const dismiss = () => {
    if (closed) return;
    closed = true;
    requestGen++;
    clearInterval(timer);
    document.removeEventListener('keydown', onKey);
    backdrop.remove();
    if (previousFocus?.isConnected) previousFocus.focus();
  };
  const onKey = (event) => {
    if (event.key === 'Escape') { event.preventDefault(); dismiss(); }
    else if (event.key === 'Tab') { event.preventDefault(); close.focus(); }
  };
  close.addEventListener('click', dismiss);
  backdrop.addEventListener('click', (event) => { if (event.target === backdrop) dismiss(); });
  document.addEventListener('keydown', onKey);
  document.body.append(backdrop);
  track = trackKey(media);
  fetchFor(track);
  timer = setInterval(update, 250);
  close.focus();
}

// Synced lyrics: the words of the song playing on the computer, the line being sung lit and kept in the middle. Timed
// lyrics follow the position; plain ones are shown as a page, and so are timed ones when the player reports no position
// (a note says why). The agent asks LRCLIB (free, no account), then Lyrics.ovh when needed, only for a widget whose own
// lookup is turned on (off by default): the phone names the widget, and the agent checks that widget's option.
export const bratLyrics = {
  needs: ['state', 'fast', 'media'],
  create(box, { o, page, w }) {
    const stage = o.wallpaperOnly ? h('div', 'brat-stage') : null;
    let phraseTimer, phraseFrame, cues = [], displayedCount = -1;
    const cancelCue = () => { clearTimeout(phraseTimer); cancelAnimationFrame(phraseFrame); };
    let lastPhrase = '';
    if (stage) {
      box.classList.add('wallpaper-only');
      box.append(stage);
    }
    // Measure the actual glyphs. A narrow "i" should never be widened to a square.
    const measure = stage && document.createElement('canvas').getContext('2d');
    if (measure) measure.font = '800 100px Manrope, system-ui, sans-serif';
    function balancedRows(words) {
      const widths = words.map(wordWidth);
      const space = wordWidth(' ');
      const total = widths.reduce((a,b) => a+b, 0) + space*(words.length-1);
      const target = Math.sqrt(total * 108);
      // Minimise the squared difference from the desired width, including the last row.
      const costs = [0], cuts = [];
      for (let end=1; end<=words.length; end++) {
        costs[end] = Infinity;
        let width = 0;
        for (let start=end-1; start>=0; start--) {
          width += widths[start] + (start===end-1 ? 0 : space);
          const cost = costs[start] + (width-target)**2;
          if (cost < costs[end]) { costs[end] = cost; cuts[end] = start; }
          if (width > target*1.65) break;
        }
      }
      const groups = [];
      for (let end=words.length; end>0; end=cuts[end])
        groups.push(words.slice(cuts[end],end).join(' '));
      return groups.reverse();
    }
    let groups = [], viewWidth = 0, viewHeight = 0;
    const widthCache = new Map();
    function wordWidth(word) {
      if (!widthCache.has(word)) {
        if (widthCache.size > 256) widthCache.clear();
        widthCache.set(word, Math.max(1, measure.measureText(word).width - Array.from(word).length * 3.2));
      }
      return widthCache.get(word);
    }
    // Keep complete words intact for shaping. Mixed-direction rows still use the
    // browser's bidi algorithm, but a pure RTL phrase can reuse its word layers.
    const rtl = /[\u0590-\u08ff]/u;
    const rtlOnly = /^[\u0590-\u08ff\s،؟.!…]+$/u;
    function showPhrase(phrase, reset) {
      const text = phrase.trim().toLowerCase().replace(/\s+/gu, ' ');
      if (lastPhrase === text && !reset) return;
      if (reset || !text) stage.replaceChildren();
      lastPhrase = text;
      groups = text ? balancedRows(text.split(' ')) : [];
      fitPhrase();
    }
    function fitPhrase() {
      if (!groups.length) return;
      const width = viewWidth || stage.clientWidth, height = viewHeight || stage.clientHeight;
      if (!width || !height) return;
      const rows = groups.map(s => rtl.test(s) && !rtlOnly.test(s) ? [s] : s.split(' '));
      const gap = wordWidth(' ');
      const lengths = rows.map(row => row.reduce((n,word) => n + gap + wordWidth(word), -gap));
      const widest = Math.max(...lengths);
      const rowHeight = Math.min(height/rows.length, width*92/(widest*.72));
      const sy = rowHeight/96;
      const block = Math.min(width*.98, height*1.18, widest*sy*1.08);
      let index = 0;
      rows.forEach((row,i) => {
        const sx = Math.min(sy*1.12, block/lengths[i]);
        const y = rowHeight*(i+.5-rows.length/2);
        const direction = rtlOnly.test(groups[i]) ? -1 : 1;
        let x = -lengths[i]*sx/2;
        for (const word of row) {
          let node = stage.children[index++];
          if (!node) {
            node = h('div','brat-row');
            node.dir = 'auto';
            stage.append(node);
          }
          const span = wordWidth(word)*sx;
          if (node.textContent !== word) node.textContent = word;
          node.style.transform = 'translate(-50%, -50%) translate('+((x+span/2)*direction)+'px,'+y+'px) scale('+sx+','+sy+')';
          x += span + gap*sx;
        }
      });
      while (stage.children.length > index) stage.lastElementChild.remove();
    }
    let fitRaf = 0;
    const resizeStage = stage && typeof ResizeObserver !== 'undefined' ? new ResizeObserver(([entry]) => {
      viewWidth = entry.contentRect.width; viewHeight = entry.contentRect.height;
      if (fitRaf) return;
      fitRaf = requestAnimationFrame(() => { fitRaf = 0; if (stage.isConnected) fitPhrase(); });
    }) : null;
    if (resizeStage) resizeStage.observe(stage);
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    if (o.theme === 'brat') box.classList.add('brat');
    const list = h('div', 'ly-list');
    const note = h('div', 'ly-note');
    const credit = h('div', 'ly-credit');
    box.append(h('div', 'w-title', o.title || t('w.lyrics.title')), list, note, credit);
    const offset = Math.max(-5000, Math.min(5000, Number(o.offset) || 0)); // ms: a positive value shows the lines earlier
    const perPlayer = parsePlayerOffsets(o.playerOffsets); // a lead that depends on the player (Apple Music needs one, others don't)
    const plainToo = o.plain !== false;
    let track = '', result = null, lines = [], rows = [], shown = -2, loading = false, retryAt = 0, timedShown = null, requestGen = 0;
    const trackKey = (m) => (m?.title && !m.phone ? [m.app, m.title, m.artist, m.album, m.durMs].join('\n') : ''); // the agent only knows the computer's songs
    // a player that reports no timeline (no length) gives no position to follow
    const hasPosition = () => Number(media?.durMs) > 0;
    const say = (text) => { note.textContent = text; note.hidden = !text; };
    const asPage = (texts) => texts.map((l) => h('div', 'ly-line' + (l.trim() ? '' : ' gap'), l.trim() || ' '));
    const paint = () => {
      cancelCue();
      if (stage) showPhrase("");
      rows = []; shown = -2; timedShown = null; seekable = null;
      box.classList.remove('timed', 'plain');
      credit.textContent = result?.status === 'ok' ? (result.source || 'LRCLIB') : '';
      if (!track) { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
      if (loading || !result) { list.replaceChildren(); say(t('w.lyrics.loading')); return; }
      const s = result.status;
      if (s === 'off') { list.replaceChildren(); say(t('w.lyrics.off')); return; }
      // the agent found nothing to look up (a title that is all "(Official Video)", say): as with nothing playing
      if (s === 'idle') { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
      // an error, or a status this version of the panel does not know
      if (s !== 'ok' && s !== 'notfound') { list.replaceChildren(); say(t('w.lyrics.error')); return; }
      if (s === 'notfound' || (s === 'ok' && !result.instrumental && !lines.length && !(plainToo && result.plain))) {
        list.replaceChildren(); say(t('w.lyrics.notFound')); return;
      }
      if (result.instrumental && !lines.length) { list.replaceChildren(); say(t('w.lyrics.instrumental')); return; }
      if (lines.length && hasPosition()) {
        box.classList.add('timed');
        timedShown = true;
        // Wallpaper mode only draws the active phrase. No hidden song-sized DOM.
        if (!stage) rows = lines.map((l) => h('div', 'ly-line' + (l.text ? '' : ' gap'), l.text || icon('music')));
        list.replaceChildren(...rows);
        say('');
        follow(true);
        return;
      }
      box.classList.add('plain');
      if (lines.length) {
        // timed lyrics, but nothing to time them with: the words as a page, and why they don't move
        timedShown = false;
        list.replaceChildren(...asPage(lines.map((l) => l.text)));
        say(t('w.lyrics.noPosition'));
      } else {
        list.replaceChildren(...asPage(String(result.plain).split(/\r?\n/)));
        say(t('w.lyrics.plain'));
      }
      list.scrollTop = 0;
    };
    // a tap on a line plays the song from that line (#744), when the computer's player lets the agent move its position
    const canSeek = () => !!(media && !media.phone && media.canSeek && Number(media.durMs) > 0 && trackKey(media) === track);
    const seekTo = (row) => {
      const i = rows.indexOf(row);
      if (i < 0 || !canSeek()) return;
      // the line is lit when the position plus the offset reaches it, so the song goes to its time minus the offset
      const ms = Math.round(Math.max(0, Math.min(Number(media.durMs), lines[i].ms - offsetFor(perPlayer, media.app, offset))));
      haptic();
      // like the media bar: the new position stays until the agent's next samples have caught up with it
      seekMedia(ms);
      api('/media/seek?ms=' + ms, 'POST').catch(() => {});
      follow(true);
    };
    list.addEventListener('click', (e) => seekTo(e.target.closest('.ly-line')));
    // a keyboard reaches the lines too: each is a button while the player can be moved
    list.addEventListener('keydown', (e) => {
      if ((e.key === 'Enter' || e.key === ' ') && e.target.classList?.contains('ly-line')) { e.preventDefault(); seekTo(e.target); }
    });
    let seekable = null;
    const markSeekable = () => {
      const on = canSeek();
      if (on === seekable) return;
      seekable = on;
      box.classList.toggle('seekable', on);
      // a line without words (a music gap) stays a tap target only: as a button it would have nothing to say
      for (const r of rows) {
        if (on && !r.classList.contains('gap')) { r.tabIndex = 0; r.setAttribute('role', 'button'); } else { r.removeAttribute('tabindex'); r.removeAttribute('role'); }
      }
    };
    let lastPosition = -Infinity;
    const follow = (jump = false) => {
      if (!media || (stage ? !timedShown : !rows.length)) return;
      if (!stage) markSeekable();
      let pos = (stage ? lyricPosition(media) : mediaPosMs(media)) + offsetFor(perPlayer, media.app, offset);
      if (stage) {
        // Submit the next frame one 60 Hz refresh ahead of presentation.
        // Use song milliseconds so rate changes and user offsets still apply.
        if (media.playing && !(media.hold > performance.now())) pos += (1000 / 60) * mediaRate(media);
        // An older progress sample should not briefly erase a word we just
        // revealed. Do not smooth seeks, pauses or track changes.
        if (!jump && media.playing && !(media.hold > performance.now()) && lastPosition > pos && lastPosition - pos < 120)
          pos = lastPosition;
        lastPosition = pos;
      }
      const at = lyricAt(lines, pos);
      if (stage) {
        cancelCue();
        const changed = shown !== at;
        if (changed) {
          shown = at;
          cues = bratCues(lines[at], lines[at + 1]?.ms, media.durMs, result?.cues?.[at]);
        }
        const count = lyricAt(cues, pos) + 1;
        if (changed || count !== displayedCount) {
          displayedCount = count;
          showPhrase(cues.slice(0, count).map(p => p.text).join(''), changed);
        }
        // Recheck the actual player clock between the panel's 250 ms updates.
        const next = cues[count]?.ms ?? lines[at + 1]?.ms;
        const delay = (next - pos) / mediaRate(media);
        if (media.playing && !document.hidden && delay > 0 && Number.isFinite(delay)) {
          const tick = () => { phraseFrame = requestAnimationFrame(() => follow()); };
          if (delay <= 20) tick();
          else phraseTimer = setTimeout(tick, Math.min(delay - 18, 1000));
        }
        return;
      }
      if (at === shown && !jump) return;
      shown = at;
      rows.forEach((r, i) => { r.classList.toggle('now', i === at); r.classList.toggle('past', i < at); });
      const el = rows[Math.max(0, at)];
      const top = el.offsetTop - list.clientHeight / 2 + el.offsetHeight / 2;
      if (jump) list.scrollTop = top; else list.scrollTo?.({ top, behavior: scrollBehavior() });
    };
    const saved = () => {
      try { return JSON.parse(localStorage.getItem('pb-song-cache') || '[]'); } catch { return []; }
    };
    function remember(key, value) {
      const entries = saved().filter(([id]) => id !== key);
      if (value) entries.unshift([key, value]);
      try { localStorage.setItem('pb-song-cache', JSON.stringify(entries.slice(0, 40))); }
      catch { return false; }
      return true;
    }
    if (o.theme === 'brat') {
      const colors = {
        Brat: ['#8ace00', '#0b1100'], Midnight: ['#0c1017', '#fff'],
        Paper: ['#fff5dc', '#211e18'], Rose: ['#ffb4ca', '#250917'],
        Wallpaper: ['#080a1099', '#fff'],
      };
      function background(name) {
        const [paper, ink] = colors[name] || colors.Brat;
        box.style.setProperty('--paper', paper);
        box.style.setProperty('--ink', ink);
      }
      background('Brat');
      try { background(localStorage.getItem('pb-lyrics-bg')); } catch {}
      const menu = h('button', 'ly-options', '•••');
      menu.setAttribute('aria-label', 'Lyrics background and text');
      menu.onclick = () => {
        const key = track;
        const editor = h('div', 'ly-editor');
        const action = (label, fn) => {
          const b = h('button', '', label);
          b.onclick = fn;
          editor.append(b);
        };
        if (!stage) for (const name of Object.keys(colors)) action(name, () => {
          background(name);
          try { localStorage.setItem('pb-lyrics-bg', name); } catch {}
          editor.remove();
        });
        if (key) {
          const input = h('textarea');
          input.placeholder = 'Paste lyrics or timed LRC for this song';
          input.maxLength = 64000;
          if (result?.source === 'Local') input.value = result.synced || result.plain;
          editor.append(input);
          action('Save lyrics', () => {
            const text = input.value.trim();
            if (!text || key !== track) { input.placeholder = 'Select the song and paste lyrics first'; return; }
            const custom = { status: 'ok', source: 'Local', plain: text, synced: parseLrc(text).length ? text : null };
            if (!remember(key, custom)) { input.setCustomValidity('Storage full'); input.reportValidity(); return; }
            requestGen++; loading = false; result = custom; lines = parseLrc(text); paint(); editor.remove();
          });
          action('Retry online', () => { if (key === track) { remember(key, null); fetchFor(key); } editor.remove(); });
        }
        action('Close', () => editor.remove());
        box.append(editor);
      };
      box.append(menu);
      if (stage) {
        menu.hidden = true;
        box.addEventListener("dblclick", () => { if (!box.querySelector(".ly-editor")) menu.click(); });
      }
    }
    const fetchFor = async (key) => {
      // only the newest request counts: after A → B → A, the first request for A must not overwrite the second's answer
      const gen = ++requestGen;
      // each widget keeps to its own option, even when another one on the page has the lookup on
      if (o.lookup !== true) { loading = false; result = { status: 'off' }; lines = []; paint(); return; }
      const cached = saved().find(([id]) => id === key)?.[1];
      if (cached?.status === "ok" && (!stage || cached.source === "Local" || cached.cues)) {
        result = cached; lines = cached.synced ? parseLrc(cached.synced) : []; loading = false; paint(); return;
      }
      loading = true; result = null; lines = []; paint();
      let answer;
      try { answer = await api(`/lyrics?${wq}`, 'GET', 45_000); }
      catch (_) { answer = { status: 'error' }; }
      if (gen !== requestGen || key !== track) return; // a newer request (or another song) is under way
      loading = false;
      result = answer && typeof answer === 'object' ? answer : { status: 'error' };
      if (result.status === "ok" && (result.synced || result.plain)) remember(key, result);
      if (cached?.status === 'ok' && ['error', 'notfound'].includes(result.status)) result = cached;
      if (result.status === 'error') retryAt = Date.now() + 30_000;
      lines = result.synced ? parseLrc(result.synced) : [];
      paint();
    };
    paint(); // nothing playing yet: the idle note until the first update brings a track
    return {
      destroy() { cancelCue(); if (fitRaf) { cancelAnimationFrame(fitRaf); fitRaf = 0; } resizeStage?.disconnect(); requestGen++; },
      gapState() {
        if (!media || !track || loading || !result) return null;
        if (!lines.length) return result.instrumental ? { instrumental: true } : null;
        if (!timedShown) return null;
        const pos = (stage ? lyricPosition(media) : mediaPosMs(media)) + offsetFor(perPlayer, media.app, offset);
        const at = lyricAt(lines, pos);
        return { pos, lines, at, line: lines[at], next: lines[at + 1]?.ms ?? media.durMs, cues: result.cues?.[at] };
      },
      update(kind) {
        const key = trackKey(media);
        if (key !== track) {
          track = key;
          if (key) fetchFor(key); else { result = null; lines = []; paint(); }
          return;
        }
        if (key && result?.status === 'error' && !loading && Date.now() > retryAt) { fetchFor(key); return; }
        // the player started or stopped reporting a position: follow the lines, or show them as a page
        if (timedShown !== null && timedShown !== hasPosition()) { paint(); return; }
        if (kind === 'fast' || kind === 'state' || (stage && kind === 'media')) follow();
      },
    };
  },
};
