import { bridge, h, PREVIEW } from './main.js';
import { W } from './registry.js';
import { dialEl } from './widgets/helpers.js';

const browser = ['localhost', '127.0.0.1'].includes(location.hostname) && location.port === '8790';
const previewStatus = {
  device: { model: 'Android phone', android: '10', cpu: { phoneBoxPercent: 7.5 },
    battery: { level: 78, plugged: true, temp: 29.8 },
    memory: { availableBytes: '1181116006', totalBytes: '2818572288' }, storage: { availableBytes: '9000000000' },
    network: { transport: 'Wi-Fi', lan: [{ address: '192.168.43.1', interface: 'wlan0' }] },
    traffic: { receiveBytesPerSecond: '280000', sendBytesPerSecond: '96800' } },
  service: { state: 'running' },
  touchGuard: { enabled: false, height: .2, holdMs: 3000 },
  plan: { enabled: true, remainingBytes: '11450000000', totalBytes: '20000000000',
    startsAt: Date.now() - 216000000, expiresAt: Date.now() + 552000000 },
  proxy: { running: true, endpoint: '192.168.43.1:10808', address: '192.168.43.1', state: 'running',
    mode: 'direct',
    publicIp: { ip: '203.0.113.42', countryCode: 'US' },
    diagnostic: { latencyMs: 95, downloadMbps: 19.2 },
    profiles: [{ username: 'example', label: 'Laptop', sessions: 2, uploadBytes: '70000000', downloadBytes: '1882000000' }] },
};
let cached = null, sampledAt = 0, reading = null;

function phoneStatus(force = false) {
  if (PREVIEW) return Promise.resolve(previewStatus);
  if (!force && Date.now() - sampledAt < 1700) return Promise.resolve(cached);
  if (reading) return reading;
  reading = (async () => {
    if (bridge?.pocketBoxStatus) return JSON.parse(bridge.pocketBoxStatus());
    if (browser) {
      const response = await fetch('/api/pocketbox/status', { cache: 'no-store', credentials: 'same-origin' });
      if (response.status === 401) location.replace('/login');
      if (response.ok) return response.json();
    }
    return null;
  })().catch(() => null).then(value => {
    cached = value?.device ? value : null;
    if (cached) window.pocketBoxReady = true;
    sampledAt = Date.now();
    return cached;
  }).finally(() => { reading = null; });
  return reading;
}

async function proxyAction(action, argument = '') {
  let result;
  if (bridge?.pocketBoxProxyAction) {
    result = JSON.parse(bridge.pocketBoxProxyAction(action, argument));
  } else if (browser) {
    const res = await fetch('/api/pocketbox/proxy/action', {
      method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action, argument }),
    });
    if (!res.ok) throw new Error('Phone service unavailable');
    result = await res.json();
  }
  if (!result || result.error) throw new Error(result?.error || 'Open this control on the phone');
  sampledAt = 0;
  return result;
}

const human = (bytes, digits = 1) => {
  if (bytes == null || !Number.isFinite(Number(bytes))) return 'Unavailable';
  const count = Number(bytes);
  const unit = count >= 1e9 ? [1e9, 'GB'] : count >= 1e6 ? [1e6, 'MB'] : count >= 1e3 ? [1e3, 'KB'] : [1, 'B'];
  return (count / unit[0]).toFixed(unit[0] === 1 ? 0 : digits) + ' ' + unit[1];
};
const rate = n => n == null ? 'Unavailable' : human(n) + '/s';
const row = (label, value) => h('div', 'm-row pb-metric', h('span', '', label), h('span', 'pb-value', value));
const control = label => {
  const button = h('button', 'deck-button pb-button', label);
  button.type = 'button';
  return button;
};
const unavailable = () => h('p', 'pb-note', 'Open this layout on the phone.');

function metrics(title, rows) {
  return {
    needs: ['tick'],
    create(box) {
      const area = h('div', 'pb-widget');
      box.append(h('div', 'w-title', title), area);
      let last;
      return { update() { phoneStatus().then(value => {
        if (!box.isConnected) return;
        const next = value ? rows(value) : [unavailable()];
        const key = next.map(item => item.textContent).join('\n');
        if (key !== last) { area.replaceChildren(...next); last = key; }
      }); } };
    },
  };
}

W['phone-status'] = metrics('Phone status', ({ device }) => {
  const battery = device.battery || {};
  const cpu = device.cpu?.phoneBoxPercent;
  const ram = device.memory ? human(Math.max(0, Number(device.memory.totalBytes) - Number(device.memory.availableBytes)))
    + ' / ' + human(device.memory.totalBytes) : 'Unavailable';
  return [
    row(device.model || 'Phone', device.android ? 'Android ' + device.android : ''),
    row('PhoneBox CPU', cpu == null ? 'Sampling' : Number(cpu).toFixed(1) + '%'),
    row('RAM used', ram),
    row('Battery', battery.level >= 0 ? battery.level + '%' + (battery.plugged ? ' · charging' : '') : 'Unavailable'),
    row('Battery temperature', battery.temp == null ? 'Unavailable' : battery.temp + ' °C'),
    row('Free storage', human(device.storage?.availableBytes)),
  ];
});

W['phone-network'] = metrics('Phone network', ({ device, proxy }) => {
  const net = device.network || {}, traffic = device.traffic || {}, test = proxy?.diagnostic || {};
  return [
    row('Active network', net.transport || 'Unavailable'),
    ...(net.lan || []).map(item => row(item.interface, item.address + (item.prefix != null ? '/' + item.prefix : ''))),
    row('Phone receive rate', rate(traffic.receiveBytesPerSecond)),
    row('Phone send rate', rate(traffic.sendBytesPerSecond)),
    row('Proxy latency', test.latencyMs == null ? 'Run the proxy test' : test.latencyMs + ' ms'),
  ];
});

const PLAN_DATA = 'plan-data', PLAN_TIME = 'plan-time';
const remainingPercent = (quantity, total) => total > 0 ? Math.max(0, Math.min(100, quantity * 100 / total)) : 0;

function planReading(plan, metric) {
  const data = metric === PLAN_DATA;
  const label = data ? 'Data left' : 'Time left';
  const color = data ? 'var(--ram)' : 'var(--net, var(--accent))';
  if (!plan?.enabled) return { label, color, pct: 0, value: '—', unit: '', detail: 'Set a plan in laptop settings' };
  if (data) {
    if (plan.remainingBytes == null) return { label, color, pct: 0, value: '—', unit: '', detail: 'Mobile counters unavailable' };
    const [value, unit] = human(plan.remainingBytes, 2).split(' ');
    return { label, color, value: String(Number(value)), unit, pct: remainingPercent(Number(plan.remainingBytes), Number(plan.totalBytes)),
      detail: 'of ' + human(plan.totalBytes) };
  }
  const start = plan.startsAt || plan.baselineAt;
  const now = Date.now();
  const left = Math.max(0, plan.expiresAt - Math.max(now, start || now));
  const minutes = Math.ceil(left / 60000);
  const days = Math.floor(minutes / 1440), hours = Math.floor(minutes / 60) % 24;
  const value = days ? String(days) : hours ? String(hours) : String(minutes);
  const unit = days ? 'd' : hours ? 'h' : 'min';
  const detail = minutes === 0 ? 'Expired' : start > now ? 'Starts ' + new Date(start).toLocaleDateString()
    : days ? days + ' d ' + hours + ' h' : hours ? hours + ' h ' + minutes % 60 + ' min' : '';
  return { label, color, value, unit, detail, pct: remainingPercent(left, plan.expiresAt - start) };
}

function planDial(label) {
  const dial = dialEl(), title = h('div', 'g-label', label), detail = h('div', 'g-sub');
  dial.classList.add('pb-plan-dial');
  const center = dial.querySelector('.g-val');
  const range = document.createRange();
  let fitKey = '';
  return { nodes: [dial, title, detail], paint(reading) {
    dial.style.setProperty('--q', reading.color);
    title.style.setProperty('--q', reading.color);
    dial.set(reading.pct, reading.value, reading.unit);
    detail.textContent = reading.detail;
    const width = dial.clientWidth;
    const key = [width, reading.value, reading.unit].join('|');
    if (!width || fitKey === key) return;
    fitKey = key;
    const fontSize = Math.min(34, width * .24);
    center.style.fontSize = fontSize + 'px';
    range.selectNodeContents(center);
    const textWidth = range.getBoundingClientRect().width;
    if (textWidth > center.clientWidth)
      center.style.fontSize = Math.floor(fontSize * (center.clientWidth - 2) / textWidth) + 'px';
  } };
}

export function planGauge(box, metric) {
  if (metric !== PLAN_DATA && metric !== PLAN_TIME) return null;
  const visual = planDial(planReading(null, metric).label);
  box.append(...visual.nodes);
  return { update() { phoneStatus().then(value => {
    if (box.isConnected) visual.paint(planReading(value?.plan, metric));
  }); } };
}

W['phone-plan'] = {
  needs: ['tick'],
  create(box, { w }) {
    const rings = w.w >= 4 && w.h >= 4;
    const tracks = !rings && w.w * w.h >= 8;
    const body = h('div', rings ? 'pb-plan-rings' : 'meters pb-plan-bars');
    const source = h('div', 'pb-note pb-plan-source');
    const dials = rings ? [planDial('Data left'), planDial('Time left')] : [];
    if (rings) body.append(...dials.map(dial => h('div', 'pb-plan-ring', ...dial.nodes)));
    box.append(h('div', 'w-title', 'Mobile data plan'), body, source);
    return { update() { phoneStatus().then(value => {
      if (!box.isConnected) return;
      const plan = value?.plan;
      const readings = [planReading(plan, PLAN_DATA), planReading(plan, PLAN_TIME)];
      source.textContent = plan?.enabled ? 'Estimate from Android mobile counters' : 'Set a plan in laptop settings.';
      if (rings) dials.forEach((dial, index) => dial.paint({ ...readings[index], detail: plan?.enabled ? readings[index].detail : '' }));
      else body.replaceChildren(...readings.map(reading => {
        const meter = h('div', 'meter', row(reading.label, reading.value + (reading.unit ? ' ' + reading.unit : '')));
        if (tracks) {
          const value = h('i');
          value.style.width = reading.pct + '%';
          value.style.setProperty('--c', reading.color);
          meter.append(h('div', 'track', value));
        }
        return meter;
      }));
    }); } };
  },
};

W['proxy-service'] = {
  needs: ['tick'],
  create(box) {
    const status = h('div', 'pb-widget'), error = h('p', 'pb-note');
    const test = control('Speed test (1 MiB)');
    test.disabled = true;
    let nextLookup = 0;
    let sourceKey = '';
    test.onclick = async () => {
      test.disabled = true;
      error.textContent = '';
      try { await proxyAction('test'); await render(true); }
      catch (failure) { error.textContent = failure.message; test.disabled = false; }
    };
    box.append(h('div', 'w-title', 'Proxy server'), status, test, error);
    if (browser && !PREVIEW) {
      const logout = control('Sign out');
      logout.onclick = async () => { await fetch('/api/pocketbox/logout', { method: 'POST', credentials: 'same-origin' }); location.replace('/login'); };
      box.append(logout);
    }
    const render = async force => {
      const model = await phoneStatus(force);
      if (!box.isConnected) return;
      const proxy = model?.proxy || {};
      const diagnostic = proxy.diagnostic || {};
      const egress = proxy.publicIp || {};
      const chosen = [proxy.mode, proxy.source, proxy.sourceProtocol].join('|');
      if (sourceKey !== chosen) { sourceKey = chosen; nextLookup = 0; }
      if (!PREVIEW && proxy.running && !proxy.checkingIp && Date.now() >= nextLookup &&
          (!egress.sampledAt || Date.now() - egress.sampledAt >= (egress.ip ? 300000 : 60000))) {
        nextLookup = Date.now() + 60000;
        void proxyAction('ip').catch(() => {});
      }
      const code = egress.countryCode;
      const flag = /^[A-Z]{2}$/.test(code || '') ? String.fromCodePoint(...Array.from(code, c => c.charCodeAt(0) + 127397)) : '';
      const identity = egress.ip ? h('span', 'pb-egress', h('bdi', '', egress.ip), flag ? h('span', '', flag) : null)
        : egress.error ? 'Unavailable' : proxy.running ? 'Checking…' : '—';
      if (flag && egress.ip) identity.title = code;
      status.replaceChildren(
        row('Phone service', model?.service?.state || 'Unavailable'),
        row('Listener', proxy.running ? proxy.endpoint : proxy.state || 'Off'),
        ...(proxy.running ? [row('Client protocols', 'SOCKS5 · HTTP')] : []),
        row('Internet source', proxy.mode === 'upstream' ? 'Upstream proxy' : 'Phone internet'),
        row('Public IP', identity),
        ...(proxy.error ? [h('p', 'pb-note', proxy.error)] : []),
        ...(proxy.sourceOnLan ? [h('p', 'pb-note', 'The source proxy also accepts LAN connections.')] : []),
        row('HTTPS latency', diagnostic.latencyMs == null ? '—' : diagnostic.latencyMs + ' ms'),
        row('Download', diagnostic.downloadMbps == null ? '—' : Number(diagnostic.downloadMbps).toFixed(1) + ' Mbps'),
        ...(diagnostic.error ? [h('p', 'pb-note', diagnostic.error)] : []));
      test.disabled = PREVIEW || !model || !!proxy.testing;
      test.textContent = proxy.testing ? 'Testing…' : 'Speed test (1 MiB)';
    };
    return { update: () => render(false) };
  },
};

W['proxy-devices'] = {
  needs: ['tick'],
  create(box) {
    const list = h('div', 'pb-widget'), error = h('p', 'pb-note');
    box.append(h('div', 'w-title', 'Authenticated proxy devices'), list, error);
    let last = '';
    return { update() { phoneStatus().then(value => {
      if (!box.isConnected) return;
      const profiles = value?.proxy?.profiles;
      const key = JSON.stringify(profiles || null);
      if (last === key) return;
      last = key;
      if (!profiles?.length) {
        list.replaceChildren(value ? h('p', 'pb-note', 'No enrolled devices') : unavailable());
        return;
      }
      list.replaceChildren(...profiles.map(profile => {
        const revoke = control('Revoke');
        revoke.disabled = PREVIEW;
        revoke.setAttribute('aria-label', 'Revoke ' + profile.label);
        revoke.onclick = async () => {
          if (revoke.textContent === 'Revoke') { revoke.textContent = 'Confirm revoke'; return; }
          revoke.disabled = true;
          try { await proxyAction('revoke', profile.username); error.textContent = ''; }
          catch (failure) { error.textContent = failure.message; revoke.disabled = false; }
        };
        return h('div', 'pb-device',
          row(profile.label, profile.sessions + ' active'), row('Uploaded', human(profile.uploadBytes)),
          row('Downloaded', human(profile.downloadBytes)),
          profile.lastSeen ? row('Last connected', new Date(profile.lastSeen).toLocaleString()) : null, revoke);
      }));
    }); } };
  },
};

W['proxy-enroll'] = {
  needs: ['tick'],
  create(box) {
    const add = control('Add proxy device');
    add.disabled = true;
    const info = h('p', 'pb-note');
    box.append(add, info);
    let dialog = null;
    const close = () => { dialog?.remove(); dialog = null; };
    const hide = () => { if (document.hidden) close(); };
    document.addEventListener('visibilitychange', hide);
    add.onclick = () => {
      if (dialog) return;
      const sheet = h('dialog', 'pb-enroll');
      dialog = sheet;
      const name = h('input', '');
      name.required = true;
      name.maxLength = 48;
      name.autocomplete = 'off';
      const create = control('Create credentials');
      create.type = 'submit';
      const dismiss = control('Close');
      dismiss.onclick = close;
      sheet.addEventListener('cancel', close);
      sheet.addEventListener('close', close);
      const output = h('div', 'pb-enroll-result');
      const error = h('p', 'pb-note');
      const form = h('form', '', h('h2', '', 'Add proxy device'), h('label', '', 'Device name', name), create, dismiss, error, output);
      form.onsubmit = async event => {
        event.preventDefault();
        create.disabled = true;
        error.textContent = '';
        try {
          const result = await proxyAction('enroll', name.value);
          if (dialog !== sheet) return;
          const types = [
            { label: 'SOCKS5', uri: result.uri, qr: result.qr },
            { label: 'HTTP', uri: result.httpUri, qr: result.httpQr },
          ].filter(type => type.uri);
          const select = h('select', '', ...types.map(type => h('option', '', type.label)));
          const qr = h('img', '');
          name.disabled = true;
          create.hidden = true;
          const copy = control('');
          const showProtocol = () => {
            const type = types[select.selectedIndex];
            qr.alt = type.label + ' proxy configuration QR code';
            qr.hidden = !/^data:image\/png;base64,[A-Za-z0-9+/=]+$/.test(type.qr || '');
            if (qr.hidden) qr.removeAttribute('src'); else qr.src = type.qr;
            copy.textContent = 'Copy ' + type.label + ' URL';
          };
          select.onchange = showProtocol;
          showProtocol();
          copy.onclick = async () => {
            const type = types[select.selectedIndex];
            try {
              await navigator.clipboard.writeText(type.uri);
              if (type === types[select.selectedIndex]) copy.textContent = 'Copied';
            }
            catch (_) { copy.textContent = 'Copy the address and credentials shown here'; }
          };
          output.replaceChildren(h('p', 'pb-note', 'Both protocols use the same login. Save it now. The QR code contains the password.'),
            row('Address', result.endpoint), row('Username', result.username), row('Password', result.password),
            h('label', '', 'Proxy type', select), qr, copy);
        } catch (failure) { if (dialog === sheet) { error.textContent = failure.message; create.disabled = false; } }
      };
      sheet.append(form);
      document.body.append(sheet);
      if (sheet.showModal) sheet.showModal(); else sheet.setAttribute('open', '');
      name.focus();
    };
    return { update() { phoneStatus().then(value => {
      if (!box.isConnected) return;
      const proxy = value?.proxy;
      add.disabled = PREVIEW || !proxy?.running;
      info.textContent = proxy?.running
        ? proxy.endpoint + (proxy.address === '127.0.0.1' ? ' · phone only' : '')
        : !proxy ? 'Open this widget on the phone.'
        : proxy.error || value?.service?.error || (proxy.enabled ? 'Waiting for the proxy listener.' : 'Enable the proxy server in laptop General settings.');
    }); }, destroy() { close(); document.removeEventListener('visibilitychange', hide); } };
  },
};

async function unlockGuard() {
  const guard = (await phoneStatus())?.touchGuard;
  if (bridge?.setPocketBoxGuard && guard) bridge.setPocketBoxGuard(false, guard.height, guard.holdMs);
  sampledAt = 0;
  window.onPocketBoxState?.();
}

W['phone-touch'] = {
  needs: ['tick'],
  create(box) {
    const state = h('p', 'pb-note'), unlock = control('Unlock');
    unlock.onclick = unlockGuard;
    box.append(h('div', 'w-title', 'Touch protection'), state, unlock);
    return { update() { phoneStatus().then(value => {
      if (!box.isConnected) return;
      const guard = value?.touchGuard;
      state.textContent = guard ? (guard.enabled ? 'On · top ' + Math.round(guard.height * 100) + '%' : 'Off') : 'Unavailable';
      unlock.hidden = !guard?.enabled || PREVIEW || !bridge;
    }); } };
  },
};

// The escape control stays available even on layouts without the touch widget.
export function installTouchIndicator() {
  if (PREVIEW) return;
  if (!bridge?.pocketBoxStatus) {
    if (browser) phoneStatus();
    return;
  }
  const indicator = h('button', 'pb-guard', 'Touch guard on · unlock');
  indicator.type = 'button';
  indicator.hidden = true;
  indicator.onclick = unlockGuard;
  document.body.append(indicator);
  let countdown = false;
  const refresh = async force => {
    const status = await phoneStatus(force);
    if (!status) return;
    if (!countdown) indicator.hidden = !status.touchGuard?.enabled;
  };
  window.onPocketBoxState = () => refresh(true);
  window.onPocketBoxUnlock = time => {
    countdown = time > 0;
    indicator.textContent = countdown ? 'Toggling in ' + time.toFixed(1) + 's…' : 'Touch guard on · unlock';
    if (countdown) indicator.hidden = false; else refresh(true);
  };
  refresh(true);
  setInterval(() => { if (!document.hidden) refresh(false); }, 3000);
}
