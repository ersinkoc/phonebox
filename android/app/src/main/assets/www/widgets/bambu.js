import { LOCALE, agentClock, ago, api, fmtDur, fmtHM, h, icon, ringSvg, t } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

// ---------------------------------------------------------------- Bambu Lab printers: the print's progress and time left
// The agent holds the connection to each printer (Settings › General › Bambu Lab printers) and keeps its last report; the
// widget reads /api/bambu: the printers' names, the connections' states and the reports, never an address or a code. The
// time left counts down here between reports, from when the printer last sent it, and the finish time follows from it.

const STATUS = { RUNNING: 'printing', PREPARE: 'preparing', SLICING: 'preparing', INIT: 'preparing', PAUSE: 'paused', FINISH: 'finished', FAILED: 'failed' };
const ERR = (kind) => 'w.bambu.err.' + (['dns', 'refused', 'timeout'].includes(kind) ? 'network' : ['tls', 'pinChanged', 'auth', 'config', 'notLocal'].includes(kind) ? kind : 'other');
const temp = (v, target) => (v == null ? null : Math.round(v) + (target ? '/' + Math.round(target) : '') + '°');

/** The finish time: the clock time, with the weekday when it is not today. */
function finishAt(ms) {
  const d = new Date(Date.now() + ms);
  const day = d.toDateString() === new Date().toDateString() ? '' : d.toLocaleDateString(LOCALE, { weekday: 'short' }) + ' ';
  return day + fmtHM(d);
}

function card(p, o) {
  const job = p.job || {};
  const kind = p.state !== 'connected' ? null : STATUS[job.status] || 'idle';
  const active = kind === 'printing' || kind === 'paused' || kind === 'preparing';
  const head = h('div', 'bb-head', h('span', 'mq-dot'), h('b', 'bb-name', p.name),
    h('span', 'bb-status', kind ? t('w.bambu.' + kind) + (active && job.percent != null ? ' · ' + job.percent + '%' : '')
      : p.state === 'error' ? t('w.offline') : p.state === 'connecting' ? t('panel.connecting') : t('w.bambu.off')));
  head.classList.add(p.state === 'connected' ? 'connected' : p.state);
  const rows = [head];
  if (p.state === 'error') rows.push(h('div', 'st-error', t(ERR(p.errorKind))));
  if (kind) {
    const fill = h('i');
    fill.style.width = (kind === 'finished' ? 100 : active ? job.percent || 0 : 0) + '%';
    const bar = h('div', 'bb-bar', fill);
    bar.classList.add(kind);
    rows.push(bar);
    if (active && job.remainingMin != null) {
      // counted from when the printer sent it, on the agent's clock: a report a minute old shows a minute less. A paused
      // print does not count down: its time left is what the printer said
      const since = kind === 'printing' ? Math.max(0, agentClock() - (job.remainingAt || agentClock())) : 0;
      const left = Math.max(0, job.remainingMin * 60000 - since);
      rows.push(h('div', 'bb-time', h('b', null, t('w.bambu.left', { dur: fmtDur(left) })),
        kind === 'paused' ? null : h('span', null, t('w.bambu.done', { time: finishAt(left) }))));
    } else if (kind === 'failed' && job.errorCode) rows.push(h('div', 'st-error', t('w.bambu.error', { code: job.errorCode.toString(16).toUpperCase() })));
    const info = [];
    if (active && job.layers) info.push(t('w.bambu.layer', { n: job.layer || 0, total: job.layers }));
    if (o.file !== false && job.file && (active || kind === 'finished' || kind === 'failed')) info.push(job.file);
    if (info.length) { const line = h('div', 'bb-info', info.join(' · ')); line.dir = 'auto'; rows.push(line); }
    if (o.temps !== false) {
      const temps = [[t('w.bambu.nozzle'), temp(job.nozzle, job.nozzleTarget)], [t('w.bambu.bed'), temp(job.bed, job.bedTarget)], [t('w.bambu.chamber'), temp(job.chamber)]]
        .filter(([, v]) => v).map(([label, v]) => h('span', null, label + ' ', h('b', null, v)));
      if (temps.length) rows.push(h('div', 'bb-temps', ...temps));
    }
  }
  return h('div', 'bb-card', ...rows);
}

// ---------------------------------------------------------------- the enlarged view (hold the widget)
// One row per printer: a progress ring, then the file, the time left and the finish time, the layers, and each temperature
// against its target. Sized from the row (container query units), so one printer fills the screen and two share it.

// Not sent by the agent yet: a sketch of what the enlarged view could show. The printer's report (the same "print"
// message BambuReport.Merge reads) carries these too; BambuJob would need them as fields:
//   spd_lvl (1 silent … 4 ludicrous) and spd_mag (%)                 → speedLevel, speedPct
//   cooling_fan_speed, big_fan1_speed, big_fan2_speed (0–15 steps)  → fans: { part, aux, chamber } in %
//   ams.ams[].tray[] (tray_type, tray_color, remain) and ams.tray_now → ams: [{ type, color, remain, active }]
//   lights_report[] (node chamber_light, mode on/off)                → light
//   wifi_signal ("-45dBm")                                           → wifi (dBm)
// Each item is drawn only when its field is there, so today's agent shows none of them. Icons and numbers only for now:
// words (the speed level's name, which fan is which) would need new strings in every language first.
function extras(job) {
  const chips = [];
  if (Number.isFinite(job.speedPct)) chips.push(h('span', null, icon('zap'), `${Math.round(job.speedPct)}%`));
  // part cooling · aux · chamber
  const fans = job.fans ? ['part', 'aux', 'chamber'].filter((k) => Number.isFinite(job.fans[k])).map((k) => `${Math.round(job.fans[k])}%`) : [];
  if (fans.length) chips.push(h('span', null, icon('fan'), fans.join(' · ')));
  if (job.light === true) chips.push(h('span', null, icon('lightbulb')));
  if (Number.isFinite(job.wifi)) chips.push(h('span', null, icon('wifi'), `${Math.round(job.wifi)} dBm`));
  const trays = (Array.isArray(job.ams) ? job.ams : []).slice(0, 8).map((tr) => {
    const dot = h('i');
    // a colour from the printer is data: only a plain hex colour is used
    if (/^[0-9a-f]{6}/i.test(tr.color || '')) dot.style.background = '#' + tr.color.slice(0, 6);
    return h('span', 'bbz-tray' + (tr.active ? ' on' : ''), dot, String(tr.type || '?') + (Number.isFinite(tr.remain) && tr.remain >= 0 ? ` ${tr.remain}%` : ''));
  });
  if (!chips.length && !trays.length) return null;
  return h('div', 'bbz-extra', ...chips, trays.length ? h('span', 'bbz-ams', ...trays) : null);
}

function detailCard(p, o) {
  const job = p.job || {};
  const kind = p.state !== 'connected' ? null : STATUS[job.status] || 'idle';
  const active = kind === 'printing' || kind === 'paused' || kind === 'preparing';
  const pct = kind === 'finished' ? 100 : active ? job.percent || 0 : 0;
  const ring = h('div', 'bbz-ring', h('div', 'bbz-pct', active || kind === 'finished' ? [String(pct), h('small', null, '%')] : '—'));
  ring.insertAdjacentHTML('afterbegin', ringSvg(pct)); // numbers only
  const status = kind ? t('w.bambu.' + kind) : p.state === 'error' ? t('w.offline') : p.state === 'connecting' ? t('panel.connecting') : t('w.bambu.off');
  const main = [h('div', 'bbz-head', h('span', 'mq-dot'), h('b', 'bbz-name', p.name), h('span', 'bbz-status', status))];
  if (p.state === 'error') main.push(h('div', 'st-error', t(ERR(p.errorKind))));
  if (o.file !== false && job.file && (active || kind === 'finished' || kind === 'failed')) {
    const file = h('div', 'bbz-file', job.file);
    file.dir = 'auto';
    main.push(file);
  }
  if (active && job.remainingMin != null) {
    const since = kind === 'printing' ? Math.max(0, agentClock() - (job.remainingAt || agentClock())) : 0;
    const left = Math.max(0, job.remainingMin * 60000 - since);
    main.push(h('div', 'bbz-time', h('b', null, t('w.bambu.left', { dur: fmtDur(left) })),
      kind === 'paused' ? null : h('span', null, t('w.bambu.done', { time: finishAt(left) }))));
  } else if (kind === 'failed' && job.errorCode) main.push(h('div', 'st-error', t('w.bambu.error', { code: job.errorCode.toString(16).toUpperCase() })));
  if (active && job.layers) {
    const fill = h('i');
    fill.style.width = Math.min(100, ((job.layer || 0) / job.layers) * 100) + '%';
    main.push(h('div', 'bbz-layer', h('span', null, t('w.bambu.layer', { n: job.layer || 0, total: job.layers })), h('div', 'bb-bar ' + kind, fill)));
  }
  if (o.temps !== false && kind) {
    // each temperature with its target, and how far it has come towards it
    const tile = (label, v, target) => {
      if (v == null) return null;
      const el = h('div', 'bbz-temp', h('span', null, label), h('div', null, h('b', null, Math.round(v) + '°'), target ? h('small', null, ' / ' + Math.round(target) + '°') : null));
      if (target) {
        const fill = h('i');
        fill.style.width = Math.min(100, (v / target) * 100) + '%';
        el.append(h('div', 'bbz-heat', fill));
      }
      return el;
    };
    const temps = [tile(t('w.bambu.nozzle'), job.nozzle, job.nozzleTarget), tile(t('w.bambu.bed'), job.bed, job.bedTarget), tile(t('w.bambu.chamber'), job.chamber)].filter(Boolean);
    if (temps.length) main.push(h('div', 'bbz-temps', ...temps));
  }
  const more = kind ? extras(job) : null;
  if (more) main.push(more);
  const c = h('div', 'bbz-card', ring, h('div', 'bbz-main', ...main));
  c.classList.add(kind || p.state);
  return c;
}

W.bambu = {
  needs: ['tick'],
  zoom: 'detail',
  create(box, { o, zoomed }) {
    let data = null, failed = false, lastKey = '';
    const load = () => api('/bambu', 'GET', 5000).then((r) => { data = r; failed = false; }, () => { failed = true; });
    const render = () => {
      // the countdown is in minutes: draw again when the minute changes, not on every tick
      const key = JSON.stringify([data, failed, Math.floor(Date.now() / 60000)]);
      if (key === lastKey) return;
      lastKey = key;
      if (!data) { box.replaceChildren(h('div', 'empty', t(failed ? 'w.unavailable' : 'w.loading'))); return; }
      if (!data.enabled) { box.replaceChildren(h('div', 'empty', t('w.bambu.turnOn'))); return; }
      const want = String(o.printer || '').trim().toLowerCase();
      const printers = (data.printers || []).filter((p) => !want || p.name.toLowerCase() === want);
      if (!printers.length) { box.replaceChildren(h('div', 'empty', t(want ? 'w.bambu.notFound' : 'w.bambu.none'))); return; }
      const list = zoomed ? h('div', 'bbz-list', ...printers.map((p) => detailCard(p, o))) : h('div', 'bb-list', ...printers.map((p) => card(p, o)));
      // a request that failed keeps the last answer on screen, and says how old it is
      box.replaceChildren(...[failed && data.at ? h('div', 'st-error', t('w.bambu.stale', { age: ago(data.at) })) : null, list].filter(Boolean));
    };
    const tick = every(10000, async () => { await load(); if (data && !failed) data.at = Date.now(); render(); });
    return { update: () => { tick(); render(); } };
  },
};
