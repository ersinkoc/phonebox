/* Multi-device Phone Speaker (Stereo / Left / Right) shared by Android app and Web/iOS PWAs. */

function defaultPwaName() {
  const ua = navigator.userAgent || '';
  if (/iPhone/i.test(ua)) return 'iPhone';
  if (/iPad/i.test(ua)) return 'iPad';
  if (/Android/i.test(ua)) return 'Android PWA';
  if (/Mac/i.test(ua)) return 'Mac Browser';
  if (/Windows/i.test(ua)) return 'PC Browser';
  return 'Web PWA';
}

function getOrCreatePwaId() {
  try {
    let id = localStorage.getItem('pb.speaker.id');
    if (!id) {
      const rand = (crypto?.randomUUID?.() || Math.random().toString(36).slice(2) + Date.now().toString(36))
        .replace(/[^a-z0-9]/gi, '').slice(0, 10);
      id = 'pwa-' + rand;
      localStorage.setItem('pb.speaker.id', id);
    }
    return id;
  } catch (_) {
    return 'pwa-' + Math.random().toString(36).slice(2, 10);
  }
}

function getSavedPwaName() {
  try {
    return localStorage.getItem('pb.speaker.name') || defaultPwaName();
  } catch (_) {
    return defaultPwaName();
  }
}

function savePwaName(name) {
  try { localStorage.setItem('pb.speaker.name', name); } catch (_) {}
}

// Minimal 0.1s silent WAV data URI so iOS Safari switches the hardware audio session to "playback"
// (bypassing the physical Ring/Silent switch) when played synchronously inside the tap gesture.
const SILENT_WAV = 'data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEARKwAAIhYAQACABAAZGF0YQAAAAA=';

/** Web Audio low-latency binary PCM player for Browser / iOS / Android PWAs (supports multiple simultaneous PWAs). */
class PwaSpeakerPlayer {
  constructor(onState, onStatus) {
    this.onState = onState;
    this.onStatus = onStatus;
    this.ws = null;
    this.ctx = null;
    this.keepAudio = null;
    this.nextTime = 0;
    this.running = false;
    this.retryTimer = 0;
    this.pingTimer = 0;
    this.id = getOrCreatePwaId();
    this.name = getSavedPwaName();
  }

  /** MUST be called synchronously inside a user tap/click handler for iOS Safari / PWA audio unlock. */
  unlockSync() {
    try {
      if (navigator.audioSession && 'type' in navigator.audioSession) {
        navigator.audioSession.type = 'playback';
      }
    } catch (_) {}
    try {
      if (!this.keepAudio) {
        const a = document.createElement('audio');
        a.src = SILENT_WAV;
        a.loop = true;
        a.playsInline = true;
        a.setAttribute('playsinline', '');
        a.setAttribute('webkit-playsinline', '');
        a.volume = 0.01;
        this.keepAudio = a;
      }
      const p = this.keepAudio.play();
      if (p && p.catch) p.catch(() => {});
    } catch (_) {}

    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return false;
    if (!this.ctx || this.ctx.state === 'closed') {
      try {
        this.ctx = new AC({ sampleRate: 48000, latencyHint: 'interactive' });
      } catch (_) {
        this.ctx = new AC();
      }
    }
    try {
      const r = this.ctx.resume();
      if (r && r.catch) r.catch(() => {});
    } catch (_) {}
    // Play a 1-sample silent buffer synchronously inside the tap to guarantee WebKit unlocks playback
    try {
      const b = this.ctx.createBuffer(2, 1, this.ctx.sampleRate);
      const s = this.ctx.createBufferSource();
      s.buffer = b;
      s.connect(this.ctx.destination);
      s.start(0);
    } catch (_) {}
    return true;
  }

  start() {
    if (this.running) {
      this.unlockSync();
      return;
    }
    if (!this.unlockSync()) {
      this.onStatus('Web Audio is not supported in this browser.');
      return;
    }
    this.running = true;
    this.nextTime = 0;
    this._connect();
  }

  stop() {
    this.running = false;
    clearTimeout(this.retryTimer);
    clearInterval(this.pingTimer);
    this.retryTimer = 0;
    this.pingTimer = 0;
    if (this.ws) {
      try { this.ws.onclose = null; this.ws.close(); } catch (_) {}
      this.ws = null;
    }
    this.nextTime = 0;
    if (this.keepAudio) {
      try { this.keepAudio.pause(); } catch (_) {}
    }
    if (this.ctx && this.ctx.state === 'running') {
      try { this.ctx.suspend(); } catch (_) {}
    }
    this.onStatus('');
  }

  setName(name) {
    this.name = (name || '').trim() || defaultPwaName();
    savePwaName(this.name);
    if (this.ws && this.ws.readyState === WebSocket.OPEN) {
      try { this.ws.send(JSON.stringify({ type: 'hello', name: this.name })); } catch (_) {}
    }
  }

  _connect() {
    if (!this.running) return;
    clearTimeout(this.retryTimer);
    if (this.ws) {
      try { this.ws.onclose = null; this.ws.close(); } catch (_) {}
      this.ws = null;
    }
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    const qs = new URLSearchParams({ id: this.id, name: this.name, kind: 'pwa' });
    this.onStatus('Connecting speaker…');
    try {
      const ws = new WebSocket(`${proto}//${location.host}/api/speaker/ws?${qs}`);
      ws.binaryType = 'arraybuffer';
      this.ws = ws;
      ws.onopen = () => {
        this.nextTime = 0;
        clearInterval(this.pingTimer);
        this.pingTimer = setInterval(() => {
          if (this.ws && this.ws.readyState === WebSocket.OPEN) {
            try { this.ws.send(JSON.stringify({ type: 'ping', t: Date.now() })); } catch (_) {}
          }
        }, 10000);
        const audioOk = this.ctx && this.ctx.state === 'running';
        this.onStatus(audioOk ? 'Streaming live PC audio.' : 'Connected — tap Listen again if audio is muted.');
      };
      ws.onmessage = (e) => {
        if (typeof e.data === 'string') {
          try {
            const msg = JSON.parse(e.data);
            if (msg.type === 'state' && msg.state) this.onState(msg.state);
          } catch (_) {}
          return;
        }
        if (e.data instanceof ArrayBuffer) this._playPacket(e.data);
      };
      ws.onerror = () => {
        if (this.running) this.onStatus('Connection hiccup, reconnecting…');
      };
      ws.onclose = () => {
        this.ws = null;
        if (!this.running) return;
        this.onStatus('Reconnecting speaker…');
        this.retryTimer = setTimeout(() => this._connect(), 1500);
      };
    } catch (_) {
      if (this.running) {
        this.onStatus('Could not open speaker stream.');
        this.retryTimer = setTimeout(() => this._connect(), 2500);
      }
    }
  }

  _playPacket(buf) {
    if (!this.running || !this.ctx || buf.byteLength < 8) return;
    const view = new DataView(buf);
    const sampleRate = view.getUint16(4, true) || 48000;
    const flags = view.getUint8(7);
    if ((flags & 0x01) !== 0 || buf.byteLength <= 8) return; // silent keepalive

    const pcmBytes = buf.byteLength - 8;
    const frames = pcmBytes >> 2; // 2 channels * 2 bytes
    if (frames <= 0) return;

    if (this.ctx.state === 'suspended') {
      this.ctx.resume().catch(() => {});
    }

    const audioBuf = this.ctx.createBuffer(2, frames, sampleRate);
    const chL = audioBuf.getChannelData(0);
    const chR = audioBuf.getChannelData(1);
    const int16 = new Int16Array(buf, 8, frames * 2);
    const inv = 1 / 32768;
    for (let i = 0, j = 0; i < frames; i++, j += 2) {
      chL[i] = int16[j] * inv;
      chR[i] = int16[j + 1] * inv;
    }

    const now = this.ctx.currentTime;
    // Keep tight ~40ms jitter buffer; snap back if drift exceeds 160ms
    if (this.nextTime < now + 0.012 || this.nextTime > now + 0.16) {
      this.nextTime = now + 0.04;
    }
    const src = this.ctx.createBufferSource();
    src.buffer = audioBuf;
    src.connect(this.ctx.destination);
    src.start(this.nextTime);
    this.nextTime += frames / sampleRate;
  }
}

const SPEAKER_ICON = '<svg viewBox="0 0 24 24" width="19" height="19" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"/><path d="M15.54 8.46a5 5 0 0 1 0 7.07"/><path d="M19.07 4.93a10 10 0 0 1 0 14.14"/></svg>';

/**
 * Installs the Phone Speaker sheet and button.
 * - On PWA (`isAndroid = false`): mounts `#pbSpeaker` button in the top-right dock and streams via Web Audio API.
 * - On Android (`isAndroid = true`): returns `{ open, syncButton, button }` so main.js can place the button cleanly in `#dots` and use native AudioTrack.
 */
export function installSpeakerUi({ api, headers = {}, isAndroid = false, bridge = null } = {}) {
  const sheet = document.createElement('dialog');
  sheet.id = 'pbSpeakerSheet';
  sheet.innerHTML = `<header>
      <h2>Phone Speakers</h2>
      <span class="pb-spk-badge" id="pbSpkBadge">Off</span>
      <button type="button" aria-label="Close" class="close">×</button>
    </header>
    <button type="button" class="pb-spk-listen" id="pbSpkListen" aria-pressed="false">
      <span class="pb-spk-listen-l">${SPEAKER_ICON}<span>Listen on this device</span></span>
      <span class="pb-spk-pill" id="pbSpkListenPill">Off</span>
    </button>
    <div class="pb-spk-meters" aria-hidden="true">
      <div class="pb-spk-meter"><span>L</span><div><i id="pbSpkMeterL"></i></div></div>
      <div class="pb-spk-meter"><span>R</span><div><i id="pbSpkMeterR"></i></div></div>
    </div>
    <div class="pb-spk-presets">
      <button type="button" data-op="split-lr">Split L / R</button>
      <button type="button" data-op="swap-lr">Swap L ↔ R</button>
      <button type="button" data-op="all-stereo">All Stereo</button>
    </div>
    <div class="pb-spk-self-name" id="pbSpkSelfWrap" hidden>
      <label for="pbSpkSelfName">This device name</label>
      <input id="pbSpkSelfName" type="text" maxlength="32" autocomplete="off" spellcheck="false" />
    </div>
    <div class="pb-spk-list" id="pbSpkList"></div>
    <p class="pb-spk-status" id="pbSpkStatus" role="status"></p>`;
  document.body.append(sheet);

  let btn = null;
  if (!isAndroid) {
    btn = document.createElement('button');
    btn.id = 'pbSpeaker';
    btn.type = 'button';
    btn.setAttribute('aria-label', 'Phone speakers');
    btn.title = 'Phone speakers';
    btn.innerHTML = SPEAKER_ICON;
    document.body.append(btn);
  }

  const badge = sheet.querySelector('#pbSpkBadge');
  const listenBtn = sheet.querySelector('#pbSpkListen');
  const listenPill = sheet.querySelector('#pbSpkListenPill');
  const meterL = sheet.querySelector('#pbSpkMeterL');
  const meterR = sheet.querySelector('#pbSpkMeterR');
  const selfWrap = sheet.querySelector('#pbSpkSelfWrap');
  const selfNameInput = sheet.querySelector('#pbSpkSelfName');
  const listEl = sheet.querySelector('#pbSpkList');
  const statusEl = sheet.querySelector('#pbSpkStatus');

  let pollTimer = 0;
  let lastState = null;

  const setStatus = (msg) => { statusEl.textContent = msg || ''; };

  const pwaPlayer = isAndroid ? null : new PwaSpeakerPlayer(
    (st) => renderState(st),
    (msg) => setStatus(msg),
  );

  const selfId = () => isAndroid ? (bridge?.speakerDeviceId?.() || '') : pwaPlayer.id;
  const isListeningLocal = () => isAndroid ? !!bridge?.speakerIsRunning?.() : pwaPlayer.running;

  if (!isAndroid) {
    selfWrap.hidden = false;
    selfNameInput.value = pwaPlayer.name;
    let nameDebounce = 0;
    selfNameInput.addEventListener('input', () => {
      clearTimeout(nameDebounce);
      nameDebounce = setTimeout(() => {
        const val = selfNameInput.value.trim();
        if (!val) return;
        pwaPlayer.setName(val);
        sendAction({ op: 'set', id: pwaPlayer.id, name: val, kind: 'pwa' }, true);
      }, 400);
    });
  }

  const paintLocalButton = () => {
    const on = isListeningLocal();
    listenBtn.setAttribute('aria-pressed', String(on));
    listenPill.textContent = on ? 'Live' : 'Off';
    if (btn) btn.classList.toggle('live', on);
  };

  async function fetchState() {
    try {
      const r = await fetch(api + '/speaker/state', { credentials: 'same-origin', cache: 'no-store', headers });
      if (!r.ok) return;
      const st = await r.json();
      renderState(st);
    } catch (_) {}
  }

  async function sendAction(payload, quiet = false) {
    try {
      const r = await fetch(api + '/speaker/action', {
        method: 'POST',
        credentials: 'same-origin',
        cache: 'no-store',
        headers: { ...headers, 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      });
      const st = await r.json().catch(() => null);
      if (!r.ok) throw new Error(st?.error || 'Could not update speaker.');
      if (st) renderState(st);
    } catch (e) {
      if (!quiet) setStatus(e.message || 'Speaker update failed.');
    }
  }

  function renderState(st) {
    if (!st) return;
    lastState = st;
    paintLocalButton();
    const count = st.connectedCount || 0;
    badge.textContent = st.active ? `${count} Live` : count > 0 ? `${count} Ready` : 'Off';
    badge.classList.toggle('live', !!st.active);
    meterL.style.width = `${Math.min(100, st.levelLeft || 0)}%`;
    meterR.style.width = `${Math.min(100, st.levelRight || 0)}%`;
    if (st.error) setStatus(st.error);

    const myId = selfId();
    const devices = Array.isArray(st.devices) ? st.devices : [];
    if (!devices.length) {
      listEl.innerHTML = '<div class="pb-spk-empty">Tap <strong>Listen on this device</strong> above, or open PhoneBox on another phone/PWA to pair Left &amp; Right speakers.</div>';
      return;
    }

    listEl.replaceChildren(...devices.map((d) => {
      const row = document.createElement('div');
      row.className = 'pb-spk-dev' + (d.connected ? ' on' : '');
      const isMe = d.id === myId;
      const head = document.createElement('div');
      head.className = 'pb-spk-dev-head';

      const titleWrap = document.createElement('div');
      titleWrap.className = 'pb-spk-dev-title';
      const dot = document.createElement('i');
      dot.className = 'pb-spk-dot' + (d.connected ? ' on' : '');
      const nameSpan = document.createElement('strong');
      nameSpan.textContent = d.name || d.id;
      const tag = document.createElement('span');
      tag.className = 'pb-spk-tag';
      tag.textContent = (d.kind === 'android' ? 'Android' : 'PWA') + (isMe ? ' · This' : '');
      titleWrap.append(dot, nameSpan, tag);
      head.append(titleWrap);

      if (d.kind === 'android' && !isMe) {
        const rem = document.createElement('button');
        rem.type = 'button';
        rem.className = 'pb-spk-mini' + (d.connected ? ' on' : '');
        rem.textContent = d.connected ? 'Stop' : 'Start';
        rem.onclick = () => sendAction({ op: 'remote-listen', id: d.id, name: d.name, kind: 'android', listen: !d.connected });
        head.append(rem);
      } else if (!d.connected && !isMe) {
        const del = document.createElement('button');
        del.type = 'button';
        del.className = 'pb-spk-mini';
        del.textContent = '×';
        del.title = 'Remove offline device';
        del.onclick = () => sendAction({ op: 'remove', id: d.id });
        head.append(del);
      }

      const chSeg = document.createElement('div');
      chSeg.className = 'pb-spk-ch';
      for (const [val, lbl] of [['left', 'L'], ['stereo', 'L + R'], ['right', 'R']]) {
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = lbl;
        b.setAttribute('aria-pressed', String((d.channel || 'stereo') === val));
        b.onclick = () => sendAction({ op: 'set', id: d.id, channel: val });
        chSeg.append(b);
      }

      const sliders = document.createElement('div');
      sliders.className = 'pb-spk-sliders';

      const setP = (el) => {
        const lo = Number(el.min) || 0, hi = Number(el.max) || 100, v = Number(el.value) || 0;
        el.style.setProperty('--p', (hi > lo ? Math.max(0, Math.min(100, ((v - lo) / (hi - lo)) * 100)) : 0) + '%');
      };
      const volWrap = document.createElement('label');
      const volTxt = document.createElement('span');
      volTxt.textContent = d.muted ? 'Muted' : `Vol ${d.volume}%`;
      const volIn = document.createElement('input');
      volIn.type = 'range'; volIn.min = '0'; volIn.max = '150'; volIn.step = '5'; volIn.value = String(d.volume ?? 100);
      setP(volIn);
      volIn.oninput = () => { setP(volIn); volTxt.textContent = `Vol ${volIn.value}%`; };
      volIn.onchange = () => sendAction({ op: 'set', id: d.id, volume: Number(volIn.value), muted: false });
      const muteBtn = document.createElement('button');
      muteBtn.type = 'button';
      muteBtn.className = 'pb-spk-mini' + (d.muted ? ' on' : '');
      muteBtn.textContent = d.muted ? 'Unmute' : 'Mute';
      muteBtn.onclick = () => sendAction({ op: 'set', id: d.id, muted: !d.muted });
      volWrap.append(volTxt, volIn, muteBtn);

      const delWrap = document.createElement('label');
      const delTxt = document.createElement('span');
      delTxt.textContent = `Sync ${d.delayMs || 0}ms`;
      const delIn = document.createElement('input');
      delIn.type = 'range'; delIn.min = '0'; delIn.max = '250'; delIn.step = '5'; delIn.value = String(d.delayMs || 0);
      setP(delIn);
      delIn.oninput = () => { setP(delIn); delTxt.textContent = `Sync ${delIn.value}ms`; };
      delIn.onchange = () => sendAction({ op: 'set', id: d.id, delayMs: Number(delIn.value) });
      delWrap.append(delTxt, delIn);

      sliders.append(volWrap, delWrap);
      row.append(head, chSeg, sliders);
      return row;
    }));
  }

  listenBtn.onclick = () => {
    const next = !isListeningLocal();
    if (isAndroid) {
      bridge?.speakerSetEnabled?.(next);
      if (next) sendAction({ op: 'enable' }, true);
      paintLocalButton();
      setTimeout(fetchState, 350);
    } else {
      if (next) {
        // CRITICAL for iOS Safari/PWA: unlock AudioContext SYNCHRONOUSLY before any async fetch!
        pwaPlayer.start();
        sendAction({ op: 'enable' }, true);
      } else {
        pwaPlayer.stop();
      }
      paintLocalButton();
      setTimeout(fetchState, 250);
    }
  };

  for (const pb of sheet.querySelectorAll('.pb-spk-presets button')) {
    pb.onclick = () => sendAction({ op: pb.dataset.op });
  }

  const startPoll = () => {
    clearInterval(pollTimer);
    fetchState();
    pollTimer = setInterval(fetchState, 1200);
  };
  const stopPoll = () => { clearInterval(pollTimer); pollTimer = 0; };

  const open = () => {
    paintLocalButton();
    if (!sheet.open) sheet.showModal();
    startPoll();
  };

  sheet.onclose = stopPoll;
  sheet.addEventListener('click', (e) => { if (e.target === sheet) sheet.close(); });
  sheet.querySelector('.close').onclick = () => sheet.close();
  if (btn) btn.onclick = open;

  for (const type of ['pointerdown', 'touchstart', 'click']) {
    for (const el of [btn, sheet]) if (el) el.addEventListener(type, (e) => e.stopPropagation());
  }

  return {
    open,
    paint: paintLocalButton,
    isRunning: isListeningLocal,
    stop: () => { if (pwaPlayer) pwaPlayer.stop(); },
  };
}
