// FPS counter: the frame rate of the game in front (FpsMonitor.cs on the agent, measured by Intel PresentMon), a
// one-minute graph, play time and, when the game closes, a summary. Outside the app it shows what the agent answers
// (the web demo has a mock), so it never throws without a computer.
import { api, h, toast, tp } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

const call = async (path) => {
  try { return await api(path, 'GET', 4000); } catch (e) { return { error: e.status ? tp('The computer refused it') : tp('The computer did not answer') }; }
};
const head = (title, extra) => h('div', 'w-head', h('span', 's-label', title), extra || h('span'));
const style = (el, css) => { el.style.cssText = css; return el; };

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
