// The browser panel (#41): this panel in a browser on another device (an iPhone or iPad without the app, an old tablet,
// a desktop browser), served by the agent on its Wi-Fi / Tailscale port. Nothing here runs in the Android or iOS app or
// in the layout editor's preview (main.js decides, see BROWSER there).
//  - Pairing: without a session the agent answers 401 to /browser/session, and this shows a small screen for the
//    one-time code from Settings. The agent answers a good code with a cookie (HttpOnly: this script never sees the key).
//  - The screen stays on while the panel is shown (Screen Wake Lock), taken again whenever the page comes back.

let wakeLock = null;
async function keepAwake() {
  if (wakeLock || document.visibilityState !== 'visible' || !navigator.wakeLock?.request) return;
  try {
    const lock = await navigator.wakeLock.request('screen');
    wakeLock = lock;
    lock.addEventListener?.('release', () => { if (wakeLock === lock) wakeLock = null; });
  } catch (_) { /* refused (battery saver, no user gesture yet in some browsers): tried again on the next tap */ }
}

/** A short name for this device, for its entry in Settings (the user may change it on the pairing screen). */
function guessName() {
  const ua = navigator.userAgent || '';
  const device = /iPad/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1) ? 'iPad'
    : /iPhone/.test(ua) ? 'iPhone' : /Android/.test(ua) ? 'Android' : /Mac OS X/.test(ua) ? 'Mac'
      : /Windows/.test(ua) ? 'Windows' : /CrOS/.test(ua) ? 'Chromebook' : /Linux/.test(ua) ? 'Linux' : '';
  const browser = /Edg\//.test(ua) ? 'Edge' : /Firefox\//.test(ua) ? 'Firefox' : /Chrome\//.test(ua) ? 'Chrome'
    : /Safari\//.test(ua) ? 'Safari' : '';
  return [device, browser].filter(Boolean).join(' · ') || 'Browser';
}

function el(tag, attrs = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (k === 'text') e.textContent = v;
    else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else e.setAttribute(k, v);
  }
  e.append(...kids.filter(Boolean));
  return e;
}

function pairingScreen(api, t) {
  const status = el('p', { class: 'bp-status', role: 'status' });
  const code = el('input', { id: 'bpCode', type: 'text', autocomplete: 'one-time-code', autocapitalize: 'characters', spellcheck: 'false', maxlength: '16', inputmode: 'text', required: '' });
  const name = el('input', { id: 'bpName', type: 'text', autocomplete: 'off', maxlength: '40' });
  name.value = guessName();
  code.placeholder = 'XXXX-XXXX';
  code.value = window.__phoneBoxPair || '';
  delete window.__phoneBoxPair;
  const button = el('button', { type: 'submit', text: t('bp.pair') });
  const form = el('form', {
    onsubmit: async (e) => {
      e.preventDefault();
      const prevLabel = button.textContent;
      button.disabled = true;
      button.textContent = 'Pairing…';
      status.textContent = '';
      try {
        const r = await fetch(api + '/pair/browser', {
          method: 'POST', cache: 'no-store', credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json', 'X-PhoneBox-Panel': '1' },
          body: JSON.stringify({ code: code.value.trim(), name: name.value.trim() }),
        });
        if (r.ok) { location.reload(); return; }
        status.textContent = t(r.status === 403 ? 'bp.wrong' : 'bp.failed');
      } catch (_) {
        status.textContent = t( 'bp.failed');
      }
      button.disabled = false;
      button.textContent = prevLabel;
    },
  },
  el('label', { for: 'bpCode', text: t('bp.code') }), code,
  el('label', { for: 'bpName', text: t('bp.name') }), name,
  button, status);
  const screen = el('div', { id: 'browserPair', role: 'dialog', 'aria-modal': 'true', 'aria-labelledby': 'bpTitle' },
    el('div', { class: 'bp-card' },
      el('img', {src:'phonebox-touch-v3.png',width:'76',height:'76',alt:'PhoneBox'}),
      el('h1', { id: 'bpTitle', text: t('bp.title') }),
      el('p', { text: t('bp.lead') }),
      form));
  document.body.append(screen);
  if (code.value) button.focus(); else code.focus();
}

function isLocalHostname() {
  return ['127.0.0.1', 'localhost', '::1', '[::1]'].includes(location.hostname);
}

/** Asks the agent whether this browser has a session and whether it is view only (window.__pbViewOnly); gives the status. */
export async function refreshAccess(api, headers) {
  const r = await fetch(api + '/browser/session', { cache: 'no-store', credentials: 'same-origin', headers });
  if (r.ok) {
    const j = await r.json();
    window.__pbViewOnly = !!(j && j.viewOnly === true);
    window.__pbHostPc = !!(j && j.hostPc === true) || isLocalHostname();
    document.body.classList.toggle('pb-host-pc', window.__pbHostPc);
  }
  return r.status;
}

/**
 * Starts the browser panel's own parts: the pairing screen when this browser has no session, and the wake lock.
 * @param {{ api: string, headers: Record<string, string>, t: (key: string) => string }} env
 */
export function startBrowserPanel({ api, headers, t }) {
  window.__pbHostPc = isLocalHostname();
  document.body.classList.toggle('pb-host-pc', window.__pbHostPc);
  const build = document.querySelector('meta[name="phonebox-build"]')?.content;
  let controls = false, checking = false, retry, updating = false;
  async function updateOnOpen() {
    if (checking || updating || document.hidden || !/^[a-f0-9]{32}$/.test(build)) return;
    checking = true;
    clearTimeout(retry);
    const ctrl = new AbortController(), limit = setTimeout(()=>ctrl.abort(),5000);
    try {
      const res = await fetch('./version.json', {cache:'no-store',signal:ctrl.signal});
      if (!res.ok) throw Error();
      const current = (await res.json()).build;
      if (/^[a-f0-9]{32}$/.test(current) && current !== build) {
        updating = true;
        // iOS standalone PWAs often serve cached modules on plain location.reload(); use a cache-busting URL
        location.replace(location.pathname + '?u=' + current + location.hash);
      }
    } catch { retry = setTimeout(updateOnOpen, 10000); }
    finally { checking = false; clearTimeout(limit); }
  }
  updateOnOpen();
  setInterval(updateOnOpen, 30_000);
  for (const event of ['pageshow','online','focus']) window.addEventListener(event,updateOnOpen);
  document.addEventListener('visibilitychange',updateOnOpen);
  keepAwake();
  document.addEventListener('visibilitychange', keepAwake);
  // some browsers grant the lock only after a tap
  document.addEventListener('pointerdown', keepAwake, { passive: true });
  // asked at the start and again every minute: a browser revoked in Settings, or a cookie the browser dropped, shows
  // the pairing screen instead of "PC not connected" for good
  const check = () => {
    if (document.getElementById('browserPair') || document.hidden) return;
    refreshAccess(api, headers)
      .then((status) => {
        if (status === 401 && !document.getElementById('browserPair')) pairingScreen(api, t);
        if (status >= 200 && status < 300 && !controls && !window.__pbViewOnly) {
          controls = true;
          const qs = /^[a-f0-9]{32}$/.test(build || '') ? ('?v=' + build) : '';
          import('./mobile-power.js' + qs).then((m) => m.installPowerMenu(api, headers)).catch(() => { controls = false; });
        }
      })
      .catch(() => { /* not reachable: the panel says "PC not connected" itself */ });
  };
  check();
  setInterval(check, 60_000);
  document.addEventListener('visibilitychange', check);
  window.addEventListener('online',check);
  window.addEventListener('pageshow',e=>{if(e.persisted)check()});
}

/** True when a web-page widget's address is on this page's own origin: in a browser it would share the panel's session. */
export function sameOriginFrame(url) {
  try { return new URL(url, location.href).origin === location.origin; } catch (_) { return false; }
}
