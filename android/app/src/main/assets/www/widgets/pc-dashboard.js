import { bridge, curPage, h, idle, nightOn, pages, pairedPcs, PREVIEW, t, tp, tpv, LOCALE } from '../main.js';

const READ_EVERY = 5000;
const READ_TIMEOUT = 6500;
const samples = new Map();
const requestPrefix = Math.random().toString(36).slice(2);
let requestSequence = 0;
const routeLabels = new Map([['usb', 'USB'], ['wifi', 'Wi-Fi']]);
const hintKeys = new Map([
  ['credentials', 'pcs.credentials'],
  ['unreachable', 'pcs.unreachable'],
  ['usb', 'pcs.usbUnavailable'],
  ['response', 'pcs.badResponse'],
  ['timeout', 'pcs.timeout'],
]);

window.onPcDashboard = (request, id, json) => {
  const sample = samples.get(id);
  if (sample?.request !== request) return;
  sample.request = null;
  let result;
  try { result = JSON.parse(json); } catch (_) {}
  sample.connected = !!result?.metrics;
  sample.route = result?.route;
  sample.reason = result?.reason || 'response';
  if (sample.connected) {
    sample.metrics = result.metrics;
    sample.updated = Date.now();
  }
};

const previewPcs = [{ id: 'workstation', name: 'Workstation' }, { id: 'laptop', name: 'Laptop' }];
const previewSample = (id) => ({
  connected: id === 'workstation',
  route: 'wifi',
  reason: 'unreachable',
  metrics: id === 'workstation' ? { cpu: 24, ram: 48, gpu: 62 } : null,
});

function read(id, sample, now) {
  if (sample.request && now < sample.requestAt + READ_TIMEOUT) return;
  if (sample.request) {
    sample.request = null;
    sample.connected = false;
    sample.route = null;
    sample.reason = 'timeout';
  }
  if (now < sample.requestAt + READ_EVERY) return;
  const request = requestPrefix + '-' + (++requestSequence).toString(36);
  if (bridge.readPcDashboard(id, request)) {
    sample.request = request;
    sample.requestAt = now;
  }
}

function computerCard(pc) {
  const name = h('strong', 'pcs-name', pc.name || t('panel.computer'));
  name.title = name.textContent;
  const status = h('span', 'pcs-status');
  const route = h('span', 'pcs-route');
  const hint = h('div', 'pcs-hint');
  const metrics = h('div', 'pcs-metrics');
  const stale = h('div', 'pcs-stale');
  const updatedLabel = h('span', 'pcs-updated-label');
  const updatedTime = h('span', 'pcs-updated-time');
  updatedTime.setAttribute('aria-hidden', 'true');
  const updated = h('div', 'pcs-updated', updatedLabel, updatedTime);
  const card = h('div', 'pcs-card', name, h('div', 'pcs-connection', status, route), hint, stale, metrics, updated);
  let rendered = '';
  return { card, show(sample, formatTime) {
    const key = JSON.stringify([sample.connected, sample.route, sample.reason, sample.metrics, sample.updated]);
    if (key === rendered) return;
    rendered = key;
    status.textContent = sample.connected == null ? t('w.loading') : sample.connected ? t('s.cd.connected') : t('w.offline');
    route.textContent = routeLabels.get(sample.route) || '';
    const hintKey = sample.route === 'wifi' && sample.reason === 'credentials'
      ? 'pcs.wifiCredentials' : hintKeys.get(sample.reason) || 'pcs.badResponse';
    hint.textContent = sample.connected === false ? t(hintKey) : '';
    card.classList.toggle('connected', sample.connected === true);
    metrics.replaceChildren(...['CPU', 'RAM', 'GPU'].flatMap((label) => {
      const value = sample.metrics?.[label.toLowerCase()];
      return Number.isFinite(value) ? [h('span', '', label + ' ', h('b', '', Math.round(value) + '%'))] : [];
    }));
    stale.textContent = sample.connected === false && metrics.childElementCount ? t('pcs.stale') : '';
    updated.hidden = sample.connected == null;
    updatedTime.textContent = sample.updated == null ? '—' : formatTime.format(sample.updated);
    updatedLabel.textContent = tpv('Last updated {time}', { time: updatedTime.textContent });
    updated.title = updatedLabel.textContent;
  } };
}

export function computerDashboard(box, page, o) {
  box.classList.add('pcs-dashboard');
  const list = h('div', 'pcs-cards');
  box.append(o.title === '' ? '' : h('div', 'w-title', o.title || tp('Computers')), list);
  if (!PREVIEW && !bridge?.readPcDashboard) {
    list.append(h('div', 'empty', tp('Available in the Android app')));
    return { needs: [] };
  }
  const formatTime = new Intl.DateTimeFormat(LOCALE, { hour: 'numeric', minute: '2-digit', second: '2-digit' });
  let pcs = [];
  let cards = [];
  let refreshListAt = 0;
  let pairingKey;
  const update = () => {
    if (idle() || nightOn || pages[curPage] !== page || !box.isConnected || box.closest('.stack-item:not(.active)')) {
      refreshListAt = 0;
      return;
    }
    const now = performance.now();
    if (now >= refreshListAt) {
      refreshListAt = now + 1000;
      pcs = PREVIEW ? previewPcs : bridge.dashboardPcs ? JSON.parse(bridge.dashboardPcs()) : pairedPcs();
      const key = JSON.stringify(pcs.map(({ id, name }) => [id, name]));
      if (key !== pairingKey) {
        pairingKey = key;
        cards = pcs.map(computerCard);
        list.replaceChildren(...(cards.length ? cards.map(({ card }) => card)
          : [h('div', 'empty', tp('No computer paired over Wi-Fi'))]));
      }
      for (const id of samples.keys()) if (!pcs.some((pc) => pc.id === id)) samples.delete(id);
    }
    pcs.forEach(({ id }, i) => {
      let sample = samples.get(id);
      if (!sample) {
        sample = PREVIEW ? { ...previewSample(id), updated: Date.now() } : { requestAt: -Infinity };
        samples.set(id, sample);
      }
      if (!PREVIEW) read(id, sample, now);
      cards[i].show(sample, formatTime);
    });
  };
  return { needs: ['tick'], update };
}
