// Gaming and work tools: game server ping, FPS counter, game mode, clipboard history, mouse DPI and local music.
// Each one reads its own agent endpoint; the agent does nothing for a widget that is not on an enabled page.
import { API, PANEL_HEADERS, api, h, haptic, toast, emo, tp, shortDur, idle, pages, curPage } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

const call = async (path, method = 'GET', timeout = 4000) => {
  try { return await api(path, method, timeout); } catch (e) { return { error: e.status ? tp('The computer refused it') : tp('The computer did not answer') }; }
};
const head = (title, extra) => h('div', 'w-head', h('span', 's-label', title), extra || h('span'));
const style = (el, css) => { el.style.cssText = css; return el; };

// Game server ping: latest round trip, average, jitter and loss per host; red when the last reply spiked.
W['game-ping'] = {
  needs: ['tick'],
  create(box, { o }) {
    const list = style(h('div'), 'display:flex;flex-direction:column;gap:6px;margin-top:4px;overflow:hidden');
    box.append(head(o.title || 'Ping'), list);
    let data = null;
    const render = () => {
      const hosts = data?.hosts || [];
      if (!hosts.length) { list.replaceChildren(h('div', 'empty', tp('Add servers in the widget settings'))); return; }
      list.replaceChildren(...hosts.map((p) => {
        const col = p.ms == null ? '#ef4444' : p.spike ? '#f59e0b' : '#22c55e';
        return style(h('div', null,
          style(h('span', null, p.host), 'flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:12px'),
          style(h('b', null, p.ms == null ? tp('lost') : `${Math.round(p.ms)} ms`), `color:${col};font-size:15px`),
          style(h('small', null, `avg ${p.avgMs ?? '—'} · ±${p.jitterMs ?? '—'}${p.lossPct ? ` · ${p.lossPct}% loss` : ''}`), 'color:var(--muted);font-size:10.5px;white-space:nowrap')),
        'display:flex;align-items:center;gap:8px');
      }));
    };
    const tick = every(2000, async () => { data = await call('/game-ping'); render(); });
    render();
    return { update: tick };
  },
};

// FPS counter: frame rate of the busiest game (PresentMon on the computer), with the frame time and the 1% low.
W.fps = {
  needs: ['tick'],
  create(box, { o }) {
    const big = style(h('b'), 'font-size:34px;line-height:1;font-variant-numeric:tabular-nums');
    const sub = style(h('small'), 'color:var(--muted);font-size:11px');
    const play = style(h('small'), 'color:var(--muted);font-size:10.5px;font-variant-numeric:tabular-nums');
    const app = style(h('span'), 'font-size:11px;color:var(--muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap');
    // a one-minute FPS line under the number (hidden on a small card)
    const spark = style(h('canvas'), 'width:100%;height:26px;display:block;margin-top:2px');
    box.append(head('FPS', app), style(h('div', null, big, sub, play, spark), 'display:flex;flex-direction:column;justify-content:center;flex:1;gap:3px;min-height:0'));
    const breakMin = Math.max(0, Number(o.breakMin) || 0);
    let reminded = 0; // break reminders shown in this game
    const drawSpark = (values, color) => {
      const show = values.length > 1 && box.clientHeight > 150;
      spark.style.display = show ? 'block' : 'none';
      if (!show) return;
      const dpr = window.devicePixelRatio || 1, w = Math.max(1, spark.clientWidth * dpr), hh = Math.max(1, spark.clientHeight * dpr);
      if (spark.width !== w) spark.width = w;
      if (spark.height !== hh) spark.height = hh;
      const g = spark.getContext('2d');
      g.clearRect(0, 0, w, hh);
      const min = Math.min(...values), max = Math.max(...values), span = Math.max(1, max - min);
      g.strokeStyle = color; g.lineWidth = 1.5 * dpr; g.globalAlpha = 0.85;
      g.beginPath();
      values.forEach((v, i) => {
        const x = (i / (values.length - 1)) * w, y = hh - ((v - min) / span) * (hh - 3 * dpr) - 1.5 * dpr;
        if (i) g.lineTo(x, y); else g.moveTo(x, y);
      });
      g.stroke();
    };
    const clock = (ms) => { const m = Math.floor(ms / 60000); return m >= 60 ? `${Math.floor(m / 60)} h ${m % 60} min` : `${m} min`; };
    const tick = every(1000, async () => {
      const d = await call('/fps');
      if (d.game) {
        const col = d.game.fps >= 120 ? '#22c55e' : d.game.fps >= 60 ? '#eab308' : '#ef4444';
        big.textContent = Math.round(d.game.fps);
        big.style.fontSize = '';
        big.style.color = col;
        sub.textContent = `${d.game.frameMs} ms · 1% low ${Math.round(d.game.low1Fps)}`;
        play.textContent = d.playMs != null ? `${tp('Playing for')} ${clock(d.playMs)}` : '';
        app.textContent = d.game.app;
        drawSpark(d.history || [], col);
        // break reminder every N minutes of play (off unless set in the widget's options)
        if (breakMin && d.playMs != null) {
          const due = Math.floor(d.playMs / (breakMin * 60000));
          if (due > reminded) { reminded = due; toast(`${tp('Time for a short break')} · ${clock(d.playMs)}`, '', '🕹️', 8); }
        }
      } else {
        reminded = 0;
        drawSpark([], '');
        app.textContent = '';
        if (!d.error && d.last) {
          // the last game's summary, until another one starts
          big.textContent = d.last.app;
          big.style.color = 'var(--text)';
          big.style.fontSize = '18px';
          sub.textContent = `${clock(d.last.durationMs)} · avg ${Math.round(d.last.avgFps)} FPS · 1% low ${Math.round(d.last.low1Fps)}`;
          play.textContent = tp('Last game');
        } else {
          // plain words instead of a dash: not in a game (or why there is no reading)
          big.textContent = d.error ? tp('No reading') : tp('Not in a game');
          big.style.color = 'var(--muted)';
          big.style.fontSize = '20px';
          sub.textContent = d.error || tp('Start a game from your library to see its FPS');
          play.textContent = '';
        }
      }
    });
    return { update: tick };
  },
};

// Game mode: one tap = fastest power plan, listed apps closed, phone on the game page; tap again to undo.
W['game-mode'] = {
  needs: ['tick'],
  create(box) {
    const btn = style(h('button', 'btn'), 'flex:1;border-radius:14px;font-size:16px;font-weight:700;border:none;color:#fff;cursor:pointer');
    const info = style(h('small'), 'color:var(--muted);font-size:11px;text-align:center;min-height:14px');
    box.append(style(h('div', null, btn, info), 'display:flex;flex-direction:column;gap:6px;height:100%'));
    let state = null, busy = false;
    const render = () => {
      const on = !!state?.active;
      btn.replaceChildren(emo(on ? '🛑' : '🎮'), ' ', on ? tp('Stop game mode') : tp('Game mode'));
      btn.style.background = on ? 'linear-gradient(135deg,#dc2626,#9f1239)' : 'linear-gradient(135deg,#16a34a,#0f766e)';
      btn.disabled = busy;
      info.textContent = state?.error || (on ? [state.plan, state.closed?.length ? `closed ${state.closed.join(', ')}` : ''].filter(Boolean).join(' · ')
        : state?.plan ? `${tp('back to')} ${state.plan}` : '');
    };
    btn.addEventListener('click', async () => {
      if (busy) return;
      haptic(); busy = true; render();
      const r = await call('/gamemode', 'POST', 15000);
      busy = false;
      if (r.error && !('active' in r)) toast(r.error, 'err');
      state = r; render();
    });
    const tick = every(5000, async () => { if (!busy) { state = await call('/gamemode'); render(); } });
    render();
    return { update: tick };
  },
};

// Clipboard history: the last texts copied on the computer; a tap copies one back (and pastes it, when set).
W.clipboard = {
  needs: ['tick'],
  create(box, { o }) {
    const clear = style(h('button', 'btn'), 'font-size:11px;padding:2px 8px');
    clear.textContent = tp('Clear');
    const list = style(h('div'), 'display:flex;flex-direction:column;gap:4px;overflow-y:auto;flex:1;min-height:0;margin-top:4px;touch-action:pan-y');
    box.append(head(o.title || tp('Clipboard'), clear), list);
    let sig = '';
    const load = async () => {
      const d = await call('/clipboard');
      const key = JSON.stringify(d);
      if (key === sig) return; sig = key;
      if (d.error) { list.replaceChildren(h('div', 'empty', d.error)); return; }
      if (!d.items?.length) { list.replaceChildren(h('div', 'empty', tp('Copy some text on the computer'))); return; }
      list.replaceChildren(...d.items.map((it) => {
        const row = style(h('div', null,
          style(h('span', null, it.text.replace(/\s+/g, ' ')), 'flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:12.5px'),
          style(h('small', null, shortDur(Date.now() - it.at)), 'color:var(--muted);font-size:10px;white-space:nowrap')),
        'display:flex;gap:8px;align-items:center;padding:5px 7px;border-radius:8px;background:rgba(255,255,255,.05);cursor:pointer;flex:0 0 auto');
        row.addEventListener('click', async () => {
          haptic();
          const r = await call(`/clipboard/${it.id}?paste=${o.paste !== false}`, 'POST');
          toast(r.error || (o.paste !== false ? tp('Pasted') : tp('Copied')), r.error ? 'err' : undefined);
        });
        return row;
      }));
    };
    clear.addEventListener('click', async () => { haptic(); await call('/clipboard/clear', 'POST'); sig = ''; load(); });
    const tick = every(2000, load);
    return { update: tick };
  },
};

// Mouse DPI (Logitech): the working DPI and preset buttons; in onboard-profile mode it only shows the value.
W['mouse-dpi'] = {
  needs: ['tick'],
  create(box) {
    const name = style(h('span'), 'font-size:11px;color:var(--muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap');
    const value = style(h('b'), 'font-size:24px;font-variant-numeric:tabular-nums');
    const buttons = style(h('div'), 'display:flex;gap:5px;flex-wrap:wrap');
    const note = style(h('small'), 'color:var(--muted);font-size:10.5px');
    box.append(head(tp('Mouse DPI'), name), style(h('div', null, value, buttons, note), 'display:flex;flex-direction:column;gap:6px;margin-top:4px'));
    let data = null, busy = false;
    const render = () => {
      if (!data || data.error && !data.dpi) { value.textContent = '—'; buttons.replaceChildren(); note.textContent = data?.error || ''; name.textContent = ''; return; }
      value.textContent = `${data.dpi} DPI`;
      name.textContent = data.name || '';
      note.textContent = data.error || (data.onboard ? tp('Onboard profile: change DPI in G HUB') : '');
      buttons.replaceChildren(...(data.presets || []).map((d) => {
        const b = style(h('button', 'btn' + (d === data.dpi ? ' on' : ''), String(d)), 'flex:1;min-width:46px;font-size:12px;padding:6px 4px' + (d === data.dpi ? ';outline:2px solid var(--c, #22c55e)' : ''));
        b.disabled = busy || data.onboard;
        b.addEventListener('click', async () => {
          haptic(); busy = true; render();
          const r = await call(`/mouse-dpi?dpi=${d}`, 'POST', 6000);
          busy = false;
          if (r.dpi) data = r; else toast(r.error || tp('The mouse did not answer'), 'err');
          render();
        });
        return b;
      }));
    };
    const tick = every(30_000, async () => { if (!busy) { data = await call('/mouse-dpi', 'GET', 6000); render(); } });
    return { update: tick };
  },
};

// Local music: the tracks of a folder on the computer; Play starts there, + queues, and Now Playing controls them.
W['local-music'] = {
  needs: ['tick'],
  create(box, { o, w }) {
    const id = encodeURIComponent(w.id);
    const qBtn = style(h('button', 'btn'), 'font-size:11px;padding:2px 8px');
    const shuffle = style(h('button', 'btn', '🔀'), 'font-size:12px;padding:2px 8px');
    const filter = style(h('input'), 'width:100%;margin:4px 0;font-size:12px');
    filter.type = 'search'; filter.placeholder = tp('Search');
    const list = style(h('div'), 'display:flex;flex-direction:column;gap:3px;overflow-y:auto;flex:1;min-height:0;touch-action:pan-y');
    box.append(head(o.title || tp('Music'), style(h('span', null, shuffle, qBtn), 'display:flex;gap:4px')), filter, list);
    let data = null;
    const act = async (action, index) => {
      haptic();
      const r = await call(`/local-music/${id}/${action}${index != null ? '?index=' + index : ''}`, 'POST', 6000);
      if (r.error) toast(r.error, 'err');
      data = await call(`/local-music/${id}`, 'GET', 8000); render();
    };
    const render = () => {
      const queue = data?.queue || [];
      qBtn.textContent = queue.length ? `▶ ${tp('Queue')} (${queue.length})` : tp('Queue empty');
      qBtn.disabled = !queue.length;
      if (!data) { list.replaceChildren(h('div', 'empty', tp('Loading…'))); return; }
      if (data.error) { list.replaceChildren(h('div', 'empty', data.error)); return; }
      const q = filter.value.trim().toLowerCase();
      const tracks = data.tracks.filter((t) => !q || t.name.toLowerCase().includes(q) || t.folder.toLowerCase().includes(q)).slice(0, 150);
      list.replaceChildren(...tracks.map((t) => {
        const add = style(h('button', 'btn', queue.includes(t.index) ? '✓' : '+'), 'font-size:12px;padding:2px 8px');
        add.addEventListener('click', (e) => { e.stopPropagation(); act('queue', t.index); });
        const row = style(h('div', null,
          style(h('span', null, t.name), 'flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:12.5px'),
          style(h('small', null, t.folder), 'color:var(--muted);font-size:10px;max-width:30%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap'), add),
        'display:flex;gap:6px;align-items:center;padding:4px 6px;border-radius:7px;background:rgba(255,255,255,.04);cursor:pointer;flex:0 0 auto');
        row.addEventListener('click', () => act('play', t.index));
        return row;
      }));
    };
    qBtn.addEventListener('click', () => act('playqueue'));
    shuffle.addEventListener('click', () => act('shuffle'));
    filter.addEventListener('input', render);
    const tick = every(60_000, async () => { data = await call(`/local-music/${id}`, 'GET', 8000); render(); });
    render();
    return { update: tick };
  },
};

// Window mirror: a view-only picture of a window on the computer, refreshed a few times a second while it is on screen.
// Tap it to bring that window to the front on the computer.
W['window-mirror'] = {
  needs: [], // it loads its own pictures (see load below), no shared data
  create(box, { o, w, page }) {
    const id = encodeURIComponent(w.id);
    const img = style(h('img'), 'width:100%;height:100%;object-fit:contain;display:block;border-radius:8px;min-height:0');
    const msg = style(h('div', 'empty', tp('Loading…')), 'position:absolute;inset:0;display:flex;align-items:center;justify-content:center;text-align:center;padding:12px');
    const frame = style(h('div', null, img, msg), 'position:relative;flex:1;min-height:0;cursor:pointer');
    if (o.title) box.append(head(o.title));
    box.append(frame);
    const fps = Math.min(5, Math.max(1, Number(o.fps) || 3));
    let url = '', timer = 0, gone = false;
    const shown = () => box.isConnected && !idle() && !document.body.classList.contains('night') && pages[curPage]?.id === page?.id; // by id: the page objects are rebuilt when the settings change
    const next = (ms) => { if (!gone) timer = setTimeout(load, ms); };
    async function load() {
      // not in the page yet (pages are built before they are attached) or on another page: look again shortly
      if (!shown()) { next(1000); return; } // off screen: no pictures taken
      const width = Math.round(frame.clientWidth * (window.devicePixelRatio || 1));
      try {
        const r = await fetch(`${API}/mirror/${id}?w=${width}`, { cache: 'no-store', headers: PANEL_HEADERS });
        if (r.ok) {
          const blob = await r.blob();
          const old = url; url = URL.createObjectURL(blob); img.src = url;
          if (old) setTimeout(() => URL.revokeObjectURL(old), 1000);
          msg.style.display = 'none';
        } else {
          const e = await r.json().catch(() => ({}));
          msg.textContent = e.error || tp('Window not found'); msg.style.display = 'flex'; img.removeAttribute('src');
        }
      } catch (_) { msg.textContent = tp('The computer did not answer'); msg.style.display = 'flex'; }
      next(1000 / fps);
    }
    frame.addEventListener('click', async () => {
      haptic();
      const r = await call(`/mirror/${id}/focus`, 'POST');
      toast(r.error || tp('Brought to the front on the computer'), r.error ? 'err' : undefined);
    });
    load();
    return { update() {}, destroy() { gone = true; clearTimeout(timer); if (url) URL.revokeObjectURL(url); } };
  },
};
