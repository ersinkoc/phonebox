import { bridge, h, PREVIEW } from './main.js';
import { W } from './registry.js';

const browser = ['localhost', '127.0.0.1'].includes(location.hostname) && location.port === '8790';
const previewStatus = { device: {}, touchGuard: { enabled: false } };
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

const control = label => {
  const button = h('button', 'deck-button pb-button', label);
  button.type = 'button';
  return button;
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
