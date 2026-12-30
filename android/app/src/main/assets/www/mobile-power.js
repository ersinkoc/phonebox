/* PhoneBox on the local network. All power actions require a fresh paired session. */
import { installSpeakerUi } from './speaker.js';

export function installPowerMenu(api, headers) {
  const launcher = document.createElement('button');
  launcher.id = 'pbPower';
  launcher.type = 'button';
  launcher.setAttribute('aria-label','Device power');
  launcher.title = 'Device power';
  launcher.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M12 2v10M6.8 5.4a9 9 0 1 0 10.4 0"/></svg>';
  const dialog = document.createElement('dialog');
  dialog.id = 'pbPowerSheet';
  dialog.setAttribute('aria-labelledby','pbPowerTitle');
  dialog.innerHTML = `<header><img src="icon-180.png" width="40" height="40" alt=""><h2 id="pbPowerTitle">Device power</h2><button aria-label="Close" class="close">×</button></header>
    <div class="targets" role="group" aria-label="Devices">
      <button data-device="pc">Windows PC</button><button data-device="phone">Mi MIX 2S</button><button data-device="both">Both</button>
    </div>
    <p role="status"></p>
    <section class="actions"><button data-command="wake">Open screen</button><button data-command="lock">Lock screen</button><button data-command="off">Shut down</button></section>
    <button type="button" class="pb-pwa-reload" style="width:100%;margin-top:10px;min-height:40px;font-size:13px">Reload / Update PWA</button>
    <section class="verify" hidden><button class="cancel">Cancel</button><button class="execute" disabled>Confirm</button></section>`;
  document.body.append(launcher,dialog);
  const find = s => dialog.querySelector(s);
  const status = find('p'), actions = find('.actions'), verify = find('.verify'), execute = find('.execute');
  const names = {pc:'Windows PC',phone:'Mi MIX 2S',both:'both devices'};
  let device='pc', pending=null, generation=0, timer, busy=false;
  function reset(message) {
    clearInterval(timer); generation++; pending=null;
    verify.hidden=true; actions.hidden=false; execute.disabled=true;
    for (const b of dialog.querySelectorAll('button[data-device],button[data-command]')) {
      b.disabled=false;
      if (b.dataset.device) b.setAttribute('aria-pressed',String(device===b.dataset.device));
    }
    status.textContent=message || (device==='pc' ? 'Choose an action for this computer.' : 'The Mi MIX 2S needs USB. Screen sleep follows the phone’s lock settings.');
  }
  for (const type of ['pointerdown','touchstart','click']) {
    for (const el of [launcher,dialog]) el.addEventListener(type,e=>e.stopPropagation());
  }
  launcher.onclick=()=>{ if(!busy){device='pc';reset();dialog.showModal();} };
  dialog.onclose=()=>reset();
  dialog.addEventListener('click', (e) => { if (e.target === dialog) dialog.close(); });
  find('.close').onclick=()=>dialog.close();
  find('.pb-pwa-reload').onclick=()=>location.replace(location.pathname+'?u='+Date.now()+location.hash);
  find('.cancel').onclick=()=>reset();
  for (const button of dialog.querySelectorAll('[data-device]')) button.onclick=()=>{device=button.dataset.device;reset();};
  async function send(step, action, target, token) {
    const controller=new AbortController(), timeout=setTimeout(()=>controller.abort(),12000);
    try {
      const res=await fetch(api+'/browser/device-power?'+new URLSearchParams({step,action,target}),{
        method:'POST', credentials:'same-origin', cache:'no-store',signal:controller.signal,
        headers:{...headers,...(token?{'X-Power-Confirm':token}:{})}
      });
      const data=await res.json().catch(()=>({}));
      if(!res.ok) throw new Error(data.error || (res.status===401?'Pair this browser again.':'Device controls unavailable.'));
      return data;
    } finally {clearTimeout(timeout);}
  }
  for (const button of dialog.querySelectorAll('[data-command]')) button.onclick=async()=>{
    const action=button.dataset.command, target=device, id=++generation, off=action==='off', wake=action==='wake';
    for(const b of dialog.querySelectorAll('button[data-device],button[data-command]')) b.disabled=true;
    status.textContent=wake?'Waking '+names[target]+'…':'Checking connection…';
    try {
      const {token}=await send('prepare',action,target);
      if (id!==generation || !dialog.open) return;
      if(!token) throw new Error('Pair this browser again.');
      if (wake) {
        busy=true;
        try {
          await send('confirm',action,target,token);
          reset('Opened screen on '+names[target]+'.');
        } finally { busy=false; }
        return;
      }
      pending={token,action,target}; actions.hidden=true;verify.hidden=false;
      status.textContent=(off?'Shut down ':'Lock ')+names[target]+'?'+
        (off && target!=='pc'?' The power button is broken. Plugging in may not start the phone. Scheduled startup is 7 AM.':'')+
        (off && target!=='phone'?' Save your work. PhoneBox will go offline.':'');
      execute.classList.toggle('danger',off);
      const ready=Date.now()+(off?4000:0);
      function tick(){
        const seconds=Math.ceil((ready-Date.now())/1000);
        execute.disabled=seconds>0;
        execute.textContent=seconds>0?'Wait '+seconds+'s':off?'Shut down':'Lock now';
      }
      tick();timer=setInterval(tick,250);find('.cancel').focus();
    } catch(e){if(id===generation) reset(e.message);}
  };
  execute.onclick=async()=>{
    if(!pending||busy||execute.disabled)return;
    const {action,target,token}=pending;
    busy=true;pending=null;clearInterval(timer);execute.disabled=true;find('.cancel').disabled=true;
    status.textContent='Sending command…';
    try {
      await send('confirm',action,target,token);
      reset('Command sent to '+names[target]+'.');
    } catch(e){reset(e.name==='AbortError'||e instanceof TypeError?'Connection closed. Check the devices before retrying.':e.message);}
    finally {busy=false;find('.cancel').disabled=false;}
  };
  document.addEventListener('visibilitychange',()=>{if(document.hidden && dialog.open)dialog.close();});

  // ---- Desktop Mouse / Trackpad in PWA ----
  const mouseBtn = document.createElement('button');
  mouseBtn.id = 'pbMouse';
  mouseBtn.type = 'button';
  mouseBtn.setAttribute('aria-label', 'Desktop mouse');
  mouseBtn.title = 'Desktop mouse';
  mouseBtn.innerHTML = '<svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="6" y="3" width="12" height="18" rx="6"/><line x1="12" y1="7" x2="12" y2="11"/></svg>';
  const savedSens = Number(localStorage.getItem('pb.mouseSens') || '1.4') || 1.4;
  let showPcView = localStorage.getItem('pb.mouseView') !== '0';
  let bigPcView = localStorage.getItem('pb.mouseViewBig') === '1';
  let touchMode = localStorage.getItem('pb.mouseTouch') !== '0';
  const mouseSheet = document.createElement('dialog');
  mouseSheet.id = 'pbMouseSheet';
  if (bigPcView) mouseSheet.classList.add('pc-full');
  mouseSheet.innerHTML = `<header><h2>Desktop mouse</h2><span class="pb-mouse-status">Connecting…</span><button type="button" class="pb-pc-toggle" aria-pressed="${showPcView}" title="Toggle live PC view">🖥</button><button type="button" class="pb-touch-mode" aria-pressed="${touchMode}" title="${touchMode ? 'Direct touch mode (tap to switch to Pan)' : 'Pan mode (tap to switch to Direct touch)'}">${touchMode ? '👆' : '✋'}</button><button type="button" class="pb-kbd-focus" title="Type with your keyboard">⌨</button><label class="pb-sens"><span>${savedSens.toFixed(1)}×</span><input type="range" min="0.6" max="2.6" step="0.2" value="${savedSens}"></label><button aria-label="Close" class="close">×</button></header>
    <div class="pb-mouse-body">
      <div class="pb-pc-view${bigPcView ? ' big' : ''}"${showPcView ? '' : ' hidden'}>
        <div class="pb-pc-stage">
          <img alt="Live PC screen" decoding="async" draggable="false" />
        </div>
        <span class="pb-touch-ripple" aria-hidden="true"></span>
        <div class="pb-pc-tools">
          <button type="button" class="pb-zoom-out" aria-label="Zoom out">−</button>
          <button type="button" class="pb-zoom-reset" aria-label="Reset zoom">1.0×</button>
          <button type="button" class="pb-zoom-in" aria-label="Zoom in">+</button>
          <button type="button" class="pb-pc-size" aria-label="Toggle full view">${bigPcView ? '⤡' : '⤢'}</button>
        </div>
      </div>
      <div class="pb-mouse-controls">
        <div class="pb-kbd-bar">
          <input type="text" class="pb-kbd-input" placeholder="Type here with your phone keyboard…" autocomplete="off" autocorrect="off" autocapitalize="off" spellcheck="false" enterkeyhint="send" />
          <button type="button" class="pb-kbd-clear" hidden aria-label="Clear preview" title="Clear box">✕</button>
          <button type="button" class="pb-kbd-bksp" aria-label="Backspace" title="Backspace">⌫</button>
          <button type="button" class="pb-kbd-keys-toggle" aria-expanded="false" title="Special keys">Fn</button>
        </div>
        <div class="pb-kbd-extra" hidden>
          <button type="button" data-k="esc">Esc</button>
          <button type="button" data-k="tab">Tab</button>
          <button type="button" data-k="backspace">⌫</button>
          <button type="button" data-k="enter">↵</button>
          <button type="button" data-k="left">←</button>
          <button type="button" data-k="up">↑</button>
          <button type="button" data-k="down">↓</button>
          <button type="button" data-k="right">→</button>
          <button type="button" data-k="ctrl+c">Ctrl+C</button>
          <button type="button" data-k="ctrl+v">Ctrl+V</button>
          <button type="button" data-k="ctrl+a">Ctrl+A</button>
          <button type="button" data-k="ctrl+z">Ctrl+Z</button>
          <button type="button" data-k="win">Win</button>
        </div>
        <div class="pb-pad" aria-label="Touchpad"><span>Drag to move · Tap left click · 2-finger tap right click · 2-finger drag scroll</span></div>
        <div class="pb-mouse-btns">
          <button type="button" data-m="click">Left</button>
          <button type="button" data-m="drag" aria-pressed="false">Hold</button>
          <button type="button" data-m="rightclick">Right</button>
          <button type="button" data-m="scroll-up" aria-label="Scroll up">↑</button>
          <button type="button" data-m="scroll-down" aria-label="Scroll down">↓</button>
        </div>
      </div>
    </div>`;
  document.body.append(mouseBtn, mouseSheet);

  const pcViewBox = mouseSheet.querySelector('.pb-pc-view');
  const pcStage = mouseSheet.querySelector('.pb-pc-stage');
  const pcViewImg = mouseSheet.querySelector('.pb-pc-view img');
  const pcRipple = mouseSheet.querySelector('.pb-touch-ripple');
  const pcTools = mouseSheet.querySelector('.pb-pc-tools');
  const pcToggleBtn = mouseSheet.querySelector('.pb-pc-toggle');
  const touchModeBtn = mouseSheet.querySelector('.pb-touch-mode');
  const zoomOutBtn = mouseSheet.querySelector('.pb-zoom-out');
  const zoomResetBtn = mouseSheet.querySelector('.pb-zoom-reset');
  const zoomInBtn = mouseSheet.querySelector('.pb-zoom-in');
  const pcSizeBtn = mouseSheet.querySelector('.pb-pc-size');
  const kbdFocusBtn = mouseSheet.querySelector('.pb-kbd-focus');
  const kbdInput = mouseSheet.querySelector('.pb-kbd-input');
  const kbdClearBtn = mouseSheet.querySelector('.pb-kbd-clear');
  const kbdBkspBtn = mouseSheet.querySelector('.pb-kbd-bksp');
  const kbdExtraBtn = mouseSheet.querySelector('.pb-kbd-keys-toggle');
  const kbdExtraRow = mouseSheet.querySelector('.pb-kbd-extra');
  let pcTimer = 0, pcGen = 0, sws = null, swsRetry = 0, lastBlobUrl = '';
  let pcFpsCount = 0, pcFps = 0, pcFpsTimer = 0, pcLastWantedKey = '';
  let pcZoom = 1, pcPanX = 0, pcPanY = 0;

  const isPrivateLanHost = (h) => {
    const host = String(h || '').toLowerCase().replace(/^\[|\]$/g, '');
    if (host === 'localhost' || host === '127.0.0.1' || host === '::1' || host.endsWith('.local')) return true;
    if (/^192\.168\.\d+\.\d+$/.test(host)) return true;
    if (/^10\.\d+\.\d+\.\d+$/.test(host)) return true;
    const m172 = host.match(/^172\.(\d+)\.\d+\.\d+$/);
    if (m172) {
      const oct = Number(m172[1]);
      if (oct >= 16 && oct <= 31) return true;
    }
    return false;
  };
  const currentWsBase = () => `${location.protocol === 'https:' ? 'wss:' : 'ws:'}//${location.host}`;
  let lanTarget = { wsBase: currentWsBase(), wsQuery: '', usingLan: isPrivateLanHost(location.hostname) };
  let lanResolveId = 0;
  let lastLiveLabel = 'Live';

  const paintLiveStatus = () => {
    const base = lanTarget.usingLan ? 'LAN' : lastLiveLabel;
    if (showPcView && pcFps > 0 && (sws && sws.readyState === WebSocket.OPEN)) {
      setMouseStatus(`${base} · ${pcFps} fps`, 'live');
    } else if (mOpen() || (sws && sws.readyState === WebSocket.OPEN)) {
      setMouseStatus(base, 'live');
    }
  };
  const wantedPcQuality = () => (pcZoom > 1.35 || bigPcView)
    ? { w: 1440, q: 62, fps: 24 }
    : { w: 960, q: 54, fps: 24 };
  const sendSwsConfig = (forceNext = true) => {
    if (!sws || sws.readyState !== WebSocket.OPEN) return;
    const cfg = wantedPcQuality();
    pcLastWantedKey = `${cfg.w}:${cfg.q}`;
    sws.send(JSON.stringify({ w: cfg.w, q: cfg.q, fps: cfg.fps, next: forceNext }));
  };
  const maybeUpdateSwsQuality = () => {
    if (!sws || sws.readyState !== WebSocket.OPEN) return;
    const cfg = wantedPcQuality();
    const key = `${cfg.w}:${cfg.q}`;
    if (key !== pcLastWantedKey) sendSwsConfig(true);
  };

  const clampPan = () => {
    if (pcZoom <= 1.01) { pcPanX = 0; pcPanY = 0; return; }
    const vw = pcViewBox.clientWidth || 1;
    const vh = pcViewBox.clientHeight || 1;
    const maxX = Math.max(0, (vw * (pcZoom - 1)) / 2);
    const maxY = Math.max(0, (vh * (pcZoom - 1)) / 2);
    pcPanX = Math.max(-maxX, Math.min(maxX, pcPanX));
    pcPanY = Math.max(-maxY, Math.min(maxY, pcPanY));
  };
  const applyPcZoom = () => {
    pcZoom = Math.max(1, Math.min(4, pcZoom));
    clampPan();
    pcStage.style.transform = `translate3d(${pcPanX.toFixed(1)}px, ${pcPanY.toFixed(1)}px, 0) scale(${pcZoom.toFixed(3)})`;
    zoomResetBtn.textContent = `${pcZoom.toFixed(1)}×`;
    pcViewBox.classList.toggle('zoomed', pcZoom > 1.02);
    maybeUpdateSwsQuality();
  };
  const setZoomAround = (nextZoom, clientX, clientY) => {
    const oldZoom = pcZoom;
    const target = Math.max(1, Math.min(4, nextZoom));
    if (Math.abs(target - oldZoom) < 0.001) return;
    if (clientX != null && clientY != null) {
      const rect = pcViewBox.getBoundingClientRect();
      const ox = clientX - (rect.left + rect.width / 2);
      const oy = clientY - (rect.top + rect.height / 2);
      const ratio = target / oldZoom;
      pcPanX = ox - (ox - pcPanX) * ratio;
      pcPanY = oy - (oy - pcPanY) * ratio;
    } else if (target <= 1.01) {
      pcPanX = 0; pcPanY = 0;
    }
    pcZoom = target;
    applyPcZoom();
  };
  const resetPcZoom = () => { pcZoom = 1; pcPanX = 0; pcPanY = 0; applyPcZoom(); };

  const stopPcView = () => {
    pcGen++;
    if (pcTimer) { clearTimeout(pcTimer); pcTimer = 0; }
    if (swsRetry) { clearTimeout(swsRetry); swsRetry = 0; }
    if (pcFpsTimer) { clearInterval(pcFpsTimer); pcFpsTimer = 0; }
    pcFps = 0;
    pcFpsCount = 0;
    pcLastWantedKey = '';
    if (sws) {
      const closing = sws;
      sws = null;
      closing.onopen = closing.onmessage = closing.onerror = closing.onclose = null;
      try { closing.close(); } catch (_) {}
    }
    if (lastBlobUrl) {
      const u = lastBlobUrl;
      lastBlobUrl = '';
      setTimeout(() => { try { URL.revokeObjectURL(u); } catch (_) {} }, 250);
    }
  };
  const pollPcView = () => {
    if (mClosed || !showPcView || !mouseSheet.open) return;
    if (sws && sws.readyState === WebSocket.OPEN) return;
    const gen = ++pcGen;
    const img = new Image();
    img.onload = () => {
      if (gen !== pcGen || mClosed || !showPcView || !mouseSheet.open) return;
      if (sws && sws.readyState === WebSocket.OPEN) return;
      pcViewImg.src = img.src;
      pcTimer = setTimeout(pollPcView, 40);
    };
    img.onerror = () => {
      if (gen !== pcGen || mClosed || !showPcView || !mouseSheet.open) return;
      pcTimer = setTimeout(pollPcView, 900);
    };
    const cfg = wantedPcQuality();
    img.src = `${api}/browser/screen?w=${cfg.w}&q=${cfg.q}&t=${Date.now()}`;
  };
  const startPcStream = () => {
    if (mClosed || !showPcView || !mouseSheet.open) return;
    if (sws && (sws.readyState === WebSocket.OPEN || sws.readyState === WebSocket.CONNECTING)) return;
    if (swsRetry) { clearTimeout(swsRetry); swsRetry = 0; }
    if (!pcFpsTimer) {
      pcFpsTimer = setInterval(() => {
        pcFps = pcFpsCount;
        pcFpsCount = 0;
        if (!mClosed && mouseSheet.open) paintLiveStatus();
      }, 1000);
    }
    try {
      const url = `${lanTarget.wsBase}/api/browser/screen-ws${lanTarget.wsQuery}`;
      const sock = new WebSocket(url);
      sock.binaryType = 'blob';
      sws = sock;
      sock.onopen = () => {
        if (sock !== sws || mClosed || !showPcView || !mouseSheet.open) {
          try { sock.close(); } catch (_) {}
          return;
        }
        if (pcTimer) { clearTimeout(pcTimer); pcTimer = 0; }
        pcGen++;
        lastLiveLabel = 'Live';
        sendSwsConfig(true);
        paintLiveStatus();
      };
      sock.onmessage = (e) => {
        if (sock !== sws || mClosed || !showPcView || !mouseSheet.open) return;
        if (!(e.data instanceof Blob) || !e.data.size) return;
        const nextUrl = URL.createObjectURL(e.data);
        const oldUrl = lastBlobUrl;
        lastBlobUrl = nextUrl;
        if (oldUrl) {
          const revokeOld = () => { try { URL.revokeObjectURL(oldUrl); } catch (_) {} };
          pcViewImg.addEventListener('load', revokeOld, { once: true });
          pcViewImg.addEventListener('error', revokeOld, { once: true });
        }
        pcViewImg.src = nextUrl;
        pcFpsCount++;
        const cfg = wantedPcQuality();
        const key = `${cfg.w}:${cfg.q}`;
        if (key !== pcLastWantedKey) {
          sendSwsConfig(true);
        } else if (sock.readyState === WebSocket.OPEN) {
          sock.send('{"next":true}');
        }
      };
      const onDrop = () => {
        if (sock !== sws) return;
        sws = null;
        pcFps = 0;
        pcFpsCount = 0;
        if (!mClosed && showPcView && mouseSheet.open) {
          pollPcView();
          swsRetry = setTimeout(startPcStream, 2000);
        }
      };
      sock.onerror = () => { try { sock.close(); } catch (_) {} };
      sock.onclose = onDrop;
    } catch (_) {
      sws = null;
      pollPcView();
      if (!mClosed && showPcView && mouseSheet.open) swsRetry = setTimeout(startPcStream, 2000);
    }
  };
  pcToggleBtn.onclick = (e) => {
    e.stopPropagation();
    showPcView = !showPcView;
    try { localStorage.setItem('pb.mouseView', showPcView ? '1' : '0'); } catch (_) {}
    pcToggleBtn.setAttribute('aria-pressed', String(showPcView));
    pcViewBox.hidden = !showPcView;
    if (showPcView) startPcStream();
    else { stopPcView(); paintLiveStatus(); }
  };
  touchModeBtn.onclick = (e) => {
    e.stopPropagation();
    touchMode = !touchMode;
    try { localStorage.setItem('pb.mouseTouch', touchMode ? '1' : '0'); } catch (_) {}
    touchModeBtn.setAttribute('aria-pressed', String(touchMode));
    touchModeBtn.textContent = touchMode ? '👆' : '✋';
    touchModeBtn.title = touchMode ? 'Direct touch mode (tap to switch to Pan)' : 'Pan mode (tap to switch to Direct touch)';
  };
  zoomOutBtn.onclick = (e) => { e.stopPropagation(); setZoomAround(pcZoom - 0.5); };
  zoomInBtn.onclick = (e) => { e.stopPropagation(); setZoomAround(pcZoom + 0.5); };
  zoomResetBtn.onclick = (e) => { e.stopPropagation(); resetPcZoom(); };
  pcSizeBtn.onclick = (e) => {
    e.stopPropagation();
    bigPcView = !bigPcView;
    try { localStorage.setItem('pb.mouseViewBig', bigPcView ? '1' : '0'); } catch (_) {}
    pcViewBox.classList.toggle('big', bigPcView);
    mouseSheet.classList.toggle('pc-full', bigPcView);
    pcSizeBtn.textContent = bigPcView ? '⤡' : '⤢';
    maybeUpdateSwsQuality();
    requestAnimationFrame(applyPcZoom);
  };
  kbdExtraBtn.onclick = (e) => {
    e.stopPropagation();
    const open = kbdExtraRow.hidden;
    kbdExtraRow.hidden = !open;
    kbdExtraBtn.setAttribute('aria-expanded', String(open));
  };
  kbdFocusBtn.onclick = (e) => {
    e.stopPropagation();
    if (bigPcView) {
      bigPcView = false;
      try { localStorage.setItem('pb.mouseViewBig', '0'); } catch (_) {}
      pcViewBox.classList.remove('big');
      mouseSheet.classList.remove('pc-full');
      pcSizeBtn.textContent = '⤢';
      requestAnimationFrame(applyPcZoom);
    }
    kbdInput.focus();
  };

  const mouseStatus = mouseSheet.querySelector('.pb-mouse-status');
  const setMouseStatus = (text, cls = '') => {
    mouseStatus.textContent = text;
    mouseStatus.className = 'pb-mouse-status' + (cls ? ' ' + cls : '');
  };
  let mws = null, mClosed = true, mRetry = null, mDraining = false, mHolding = false;
  const mQueue = [];
  const mOpen = () => mws && mws.readyState === WebSocket.OPEN;
  const bindTrackpadSocket = (sock) => {
    mws = sock;
    sock.onopen = () => {
      if (sock !== mws || mClosed) return;
      lastLiveLabel = 'Live';
      paintLiveStatus();
    };
    sock.onclose = () => {
      if (sock !== mws) return;
      mws = null;
      if (!mClosed) {
        setMouseStatus('Reconnecting…');
        mRetry = setTimeout(mConnect, 1200);
      }
    };
    sock.onerror = () => { try { sock.close(); } catch (_) {} };
  };
  const mConnect = () => {
    if (mClosed) return;
    if (mws && (mws.readyState === WebSocket.OPEN || mws.readyState === WebSocket.CONNECTING)) return;
    setMouseStatus('Connecting…');
    try {
      const sock = new WebSocket(`${lanTarget.wsBase}/api/browser/trackpad${lanTarget.wsQuery}`);
      bindTrackpadSocket(sock);
    } catch (_) {
      if (!mClosed) { setMouseStatus('HTTP'); mRetry = setTimeout(mConnect, 1500); }
    }
  };
  const probeLanWs = (host, port, token) => new Promise((resolve) => {
    const cleanHost = host.includes(':') && !host.startsWith('[') ? `[${host}]` : host;
    const wsBase = `wss://${cleanHost}:${port}`;
    const wsQuery = `?lt=${encodeURIComponent(token)}`;
    let settled = false;
    let sock = null;
    const finish = (ok) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (ok) resolve({ wsBase, wsQuery, sock });
      else {
        if (sock) { try { sock.close(); } catch (_) {} }
        resolve(null);
      }
    };
    const timer = setTimeout(() => finish(false), 1500);
    try {
      sock = new WebSocket(`${wsBase}/api/browser/trackpad${wsQuery}`);
      sock.onopen = () => finish(true);
      sock.onerror = () => finish(false);
      sock.onclose = () => finish(false);
    } catch (_) {
      finish(false);
    }
  });
  const resolveLanTarget = async () => {
    const myId = ++lanResolveId;
    if (isPrivateLanHost(location.hostname)) {
      lanTarget = { wsBase: currentWsBase(), wsQuery: '', usingLan: true };
      mConnect();
      if (showPcView) startPcStream();
      return;
    }
    lanTarget = { wsBase: currentWsBase(), wsQuery: '', usingLan: false };
    mConnect();
    if (showPcView) startPcStream();
    try {
      const r = await fetch(`${api}/browser/lan-direct`, {
        credentials: 'same-origin', cache: 'no-store', headers: { ...headers },
      });
      if (!r.ok || mClosed || myId !== lanResolveId) return;
      const d = await r.json();
      if (!d?.port || !d?.token || !Array.isArray(d.hosts) || !d.hosts.length) return;
      const candidates = d.hosts.filter((h) => h && h !== location.hostname).slice(0, 4);
      for (const host of candidates) {
        if (mClosed || myId !== lanResolveId) return;
        const hit = await probeLanWs(host, d.port, d.token);
        if (!hit) continue;
        if (mClosed || myId !== lanResolveId) {
          try { hit.sock.close(); } catch (_) {}
          return;
        }
        lanTarget = { wsBase: hit.wsBase, wsQuery: hit.wsQuery, usingLan: true };
        if (mws) {
          const oldMws = mws;
          mws = null;
          oldMws.onopen = oldMws.onclose = oldMws.onerror = null;
          try { oldMws.close(); } catch (_) {}
        }
        bindTrackpadSocket(hit.sock);
        if (hit.sock.readyState === WebSocket.OPEN) paintLiveStatus();
        if (showPcView) {
          if (sws) {
            const oldSws = sws;
            sws = null;
            oldSws.onopen = oldSws.onmessage = oldSws.onerror = oldSws.onclose = null;
            try { oldSws.close(); } catch (_) {}
          }
          startPcStream();
        }
        return;
      }
    } catch (_) { /* stay on current origin */ }
  };
  const mDrain = async () => {
    if (mDraining) return;
    mDraining = true;
    while (mQueue.length) {
      const msg = mQueue.shift();
      if (mOpen()) { mws.send(JSON.stringify(msg)); continue; }
      try {
        const r = await fetch(api + '/browser/trackpad', {
          method: 'POST', credentials: 'same-origin', cache: 'no-store',
          headers: { ...headers, 'Content-Type': 'application/json' },
          body: JSON.stringify(msg),
        });
        if (r.status === 401) setMouseStatus('Pair again', 'err');
        else if (!r.ok) setMouseStatus('Offline', 'err');
        else setMouseStatus('HTTP', 'live');
      } catch (_) {
        setMouseStatus('Offline', 'err');
      }
    }
    mDraining = false;
  };
  const mSend = (msg) => {
    if (!mDraining && !mQueue.length && mOpen()) { mws.send(JSON.stringify(msg)); return; }
    const last = mQueue[mQueue.length - 1];
    if (last?.type === 'move' && msg.type === 'move') {
      mQueue[mQueue.length - 1] = { type: 'move', dx: last.dx + msg.dx, dy: last.dy + msg.dy };
    } else if (last?.type === 'moveto' && msg.type === 'moveto') {
      mQueue[mQueue.length - 1] = msg;
    } else if (last?.type === 'scroll' && msg.type === 'scroll') {
      mQueue[mQueue.length - 1] = { type: 'scroll', delta: last.delta + msg.delta };
    } else mQueue.push(msg);
    mDrain();
  };

  // ---- Direct Touch, Pinch-to-Zoom & Pan on Live PC Screen ----
  const clientToPcNorm = (clientX, clientY) => {
    const r = pcViewImg.getBoundingClientRect();
    const nw = pcViewImg.naturalWidth || 0;
    const nh = pcViewImg.naturalHeight || 0;
    if (!r.width || !r.height || !nw || !nh) return null;
    const imgRatio = nw / nh;
    const boxRatio = r.width / r.height;
    let dw = r.width, dh = r.height, ox = r.left, oy = r.top;
    if (imgRatio > boxRatio) {
      dh = r.width / imgRatio;
      oy = r.top + (r.height - dh) / 2;
    } else {
      dw = r.height * imgRatio;
      ox = r.left + (r.width - dw) / 2;
    }
    if (clientX < ox || clientX > ox + dw || clientY < oy || clientY > oy + dh) return null;
    return {
      x: Math.max(0, Math.min(1, (clientX - ox) / dw)),
      y: Math.max(0, Math.min(1, (clientY - oy) / dh)),
    };
  };
  let rippleTimer = 0;
  const showRipple = (clientX, clientY, right = false) => {
    const vr = pcViewBox.getBoundingClientRect();
    pcRipple.style.left = `${clientX - vr.left}px`;
    pcRipple.style.top = `${clientY - vr.top}px`;
    pcRipple.classList.toggle('right', right);
    pcRipple.classList.remove('play');
    void pcRipple.offsetWidth;
    pcRipple.classList.add('play');
    clearTimeout(rippleTimer);
    rippleTimer = setTimeout(() => pcRipple.classList.remove('play'), 380);
  };
  const pcPts = new Map();
  let pcOrig = null, pcStartAt = 0, pcMoved = false, pcLongPressed = false, pcLongTimer = 0;
  let pcMaxFingers = 0, pcPinchDist = 0, pcPinchMid = null, pcMoveRaf = 0, pcPendingNorm = null;
  let pcTouchHeld = false, pcLastTap = { at: 0, x: 0, y: 0 };
  const cancelPcLong = () => { if (pcLongTimer) { clearTimeout(pcLongTimer); pcLongTimer = 0; } };
  const flushPcMove = () => {
    pcMoveRaf = 0;
    if (pcPendingNorm) {
      mSend({ type: 'moveto', x: pcPendingNorm.x, y: pcPendingNorm.y });
      pcPendingNorm = null;
    }
  };
  const schedulePcMove = (norm) => {
    pcPendingNorm = norm;
    if (!pcMoveRaf) pcMoveRaf = requestAnimationFrame(flushPcMove);
  };
  pcTools.addEventListener('pointerdown', (e) => e.stopPropagation());
  pcViewBox.addEventListener('wheel', (e) => {
    if (e.target.closest?.('.pb-pc-tools')) return;
    e.preventDefault();
    e.stopPropagation();
    setZoomAround(pcZoom + (e.deltaY < 0 ? 0.35 : -0.35), e.clientX, e.clientY);
  }, { passive: false });
  pcViewBox.addEventListener('pointerdown', (e) => {
    if (e.target.closest?.('.pb-pc-tools')) return;
    e.preventDefault();
    e.stopPropagation();
    pcViewBox.setPointerCapture?.(e.pointerId);
    pcPts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    pcMaxFingers = Math.max(pcMaxFingers, pcPts.size);
    if (pcPts.size === 1) {
      pcOrig = { x: e.clientX, y: e.clientY };
      pcStartAt = Date.now();
      pcMoved = false;
      pcLongPressed = false;
      pcTouchHeld = false;
      pcPinchDist = 0;
      pcPinchMid = null;
      cancelPcLong();
      if (touchMode) {
        const startNorm = clientToPcNorm(e.clientX, e.clientY);
        if (startNorm) {
          const sx = e.clientX, sy = e.clientY;
          pcLongTimer = setTimeout(() => {
            pcLongTimer = 0;
            if (pcPts.size === 1 && !pcMoved && pcMaxFingers === 1) {
              pcLongPressed = true;
              mSend({ type: 'righttap', x: startNorm.x, y: startNorm.y });
              showRipple(sx, sy, true);
              navigator.vibrate?.(18);
            }
          }, 480);
        }
      }
    } else if (pcPts.size === 2) {
      cancelPcLong();
      const [a, b] = [...pcPts.values()];
      pcPinchDist = Math.hypot(b.x - a.x, b.y - a.y);
      pcPinchMid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
    }
  });
  pcViewBox.addEventListener('pointermove', (e) => {
    if (!pcPts.has(e.pointerId)) return;
    e.preventDefault();
    e.stopPropagation();
    const prev = pcPts.get(e.pointerId);
    pcPts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (pcPts.size === 2) {
      cancelPcLong();
      const [a, b] = [...pcPts.values()];
      const dist = Math.hypot(b.x - a.x, b.y - a.y);
      const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
      if (pcPinchMid) {
        const pdx = mid.x - pcPinchMid.x;
        const pdy = mid.y - pcPinchMid.y;
        if (Math.hypot(pdx, pdy) > 1.5 || Math.abs(dist - pcPinchDist) > 3) pcMoved = true;
        pcPanX += pdx;
        pcPanY += pdy;
        if (pcPinchDist > 12 && dist > 12) {
          setZoomAround(pcZoom * (dist / pcPinchDist), mid.x, mid.y);
        } else {
          applyPcZoom();
        }
      }
      pcPinchDist = dist;
      pcPinchMid = mid;
      return;
    }
    if (pcPts.size === 1 && pcMaxFingers === 1 && pcOrig) {
      const movedDist = Math.hypot(e.clientX - pcOrig.x, e.clientY - pcOrig.y);
      if (!pcMoved && movedDist > 8) {
        pcMoved = true;
        cancelPcLong();
        if (touchMode && mHolding) {
          const n0 = clientToPcNorm(pcOrig.x, pcOrig.y);
          if (n0) { pcTouchHeld = true; mSend({ type: 'touchdown', x: n0.x, y: n0.y }); }
        }
      }
      if (!pcMoved || pcLongPressed) return;
      if (!touchMode) {
        if (pcZoom > 1.01) {
          pcPanX += e.clientX - prev.x;
          pcPanY += e.clientY - prev.y;
          applyPcZoom();
        }
      } else {
        const norm = clientToPcNorm(e.clientX, e.clientY);
        if (norm) schedulePcMove(norm);
      }
    }
  });
  const onPcUp = (e) => {
    if (!pcPts.has(e.pointerId)) return;
    e.preventDefault();
    e.stopPropagation();
    const lastPt = pcPts.get(e.pointerId);
    pcPts.delete(e.pointerId);
    if (pcPts.size === 1) {
      const [rem] = [...pcPts.values()];
      pcOrig = { x: rem.x, y: rem.y };
      pcPinchDist = 0;
      pcPinchMid = null;
      return;
    }
    if (pcPts.size === 0) {
      cancelPcLong();
      if (pcMoveRaf) { cancelAnimationFrame(pcMoveRaf); flushPcMove(); }
      const dt = Date.now() - pcStartAt;
      if (pcTouchHeld) {
        pcTouchHeld = false;
        const norm = clientToPcNorm(lastPt.x, lastPt.y);
        mSend(norm ? { type: 'touchup', x: norm.x, y: norm.y } : { type: 'touchup' });
      } else if (!pcMoved && !pcLongPressed && dt < 320) {
        const norm = clientToPcNorm(lastPt.x, lastPt.y);
        if (norm) {
          if (pcMaxFingers >= 2) {
            mSend({ type: 'righttap', x: norm.x, y: norm.y });
            showRipple(lastPt.x, lastPt.y, true);
          } else {
            const now = Date.now();
            const isDbl = now - pcLastTap.at < 280 && Math.hypot(lastPt.x - pcLastTap.x, lastPt.y - pcLastTap.y) < 26;
            if (isDbl) {
              pcLastTap = { at: 0, x: 0, y: 0 };
              mSend({ type: 'doubletap', x: norm.x, y: norm.y });
            } else {
              pcLastTap = { at: now, x: lastPt.x, y: lastPt.y };
              mSend({ type: 'tap', x: norm.x, y: norm.y });
            }
            showRipple(lastPt.x, lastPt.y, false);
          }
        }
      }
      pcOrig = null;
      pcMaxFingers = 0;
      pcPinchDist = 0;
      pcPinchMid = null;
    }
  };
  pcViewBox.addEventListener('pointerup', onPcUp);
  pcViewBox.addEventListener('pointercancel', onPcUp);

  const pad = mouseSheet.querySelector('.pb-pad');
  const sensInput = mouseSheet.querySelector('input[type=range]');
  const sensLabel = mouseSheet.querySelector('.pb-sens span');
  const syncSensP = () => {
    const lo = Number(sensInput.min) || 0.4, hi = Number(sensInput.max) || 3, v = Number(sensInput.value) || 1.4;
    sensInput.style.setProperty('--p', Math.max(0, Math.min(100, ((v - lo) / (hi - lo)) * 100)) + '%');
  };
  syncSensP();
  sensInput.addEventListener('input', () => {
    const v = Number(sensInput.value) || 1.4;
    syncSensP();
    sensLabel.textContent = v.toFixed(1) + '×';
    try { localStorage.setItem('pb.mouseSens', String(v)); } catch (_) {}
  });
  const holdBtn = mouseSheet.querySelector('[data-m="drag"]');
  let pts = new Map(), origins = new Map(), moved = false, startAt = 0, maxFingers = 0, lastCenter = null;
  let remX = 0, remY = 0, remScroll = 0, emaX = 0, emaY = 0;
  let pendingDx = 0, pendingDy = 0, pendingScroll = 0, rafId = 0, lastSampleTs = 0;

  const flushFrame = () => {
    rafId = 0;
    remX += pendingDx;
    remY += pendingDy;
    pendingDx = 0;
    pendingDy = 0;
    const sx = Math.trunc(remX), sy = Math.trunc(remY);
    remX -= sx;
    remY -= sy;
    if (sx !== 0 || sy !== 0) mSend({ type: 'move', dx: sx, dy: sy });

    remScroll += pendingScroll;
    pendingScroll = 0;
    const ss = Math.trunc(remScroll);
    remScroll -= ss;
    if (ss !== 0) mSend({ type: 'scroll', delta: ss });
  };
  const scheduleFlush = () => {
    if (!rafId) rafId = requestAnimationFrame(flushFrame);
  };
  const resetMotion = () => {
    if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
    remX = 0; remY = 0; remScroll = 0;
    emaX = 0; emaY = 0;
    pendingDx = 0; pendingDy = 0; pendingScroll = 0;
    lastSampleTs = 0;
  };

  pad.addEventListener('pointerdown', (e) => {
    e.preventDefault();
    e.stopPropagation();
    pad.setPointerCapture?.(e.pointerId);
    pad.classList.add('active', 'used');
    pts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    origins.set(e.pointerId, { x: e.clientX, y: e.clientY });
    maxFingers = Math.max(maxFingers, pts.size);
    if (pts.size === 1) { moved = false; startAt = Date.now(); resetMotion(); lastSampleTs = performance.now(); }
    if (pts.size === 2) {
      const arr = [...pts.values()];
      lastCenter = { x: (arr[0].x + arr[1].x) / 2, y: (arr[0].y + arr[1].y) / 2 };
    }
  });
  pad.addEventListener('pointermove', (e) => {
    if (!pts.has(e.pointerId)) return;
    e.preventDefault();
    e.stopPropagation();
    const samples = typeof e.getCoalescedEvents === 'function' ? e.getCoalescedEvents() : [e];
    const events = samples && samples.length ? samples : [e];
    const sens = Number(sensInput.value) || 1.4;
    for (const s of events) {
      const prev = pts.get(e.pointerId);
      const orig = origins.get(e.pointerId) || prev;
      const dx = s.clientX - prev.x, dy = s.clientY - prev.y;
      pts.set(e.pointerId, { x: s.clientX, y: s.clientY });
      if (!moved && Math.hypot(s.clientX - orig.x, s.clientY - orig.y) > 5) {
        moved = true;
        emaX = 0;
        emaY = 0;
        lastSampleTs = s.timeStamp || performance.now();
        continue;
      }
      if (pts.size === 1 && maxFingers === 1 && moved) {
        const nowTs = s.timeStamp || performance.now();
        const dt = Math.max(4, Math.min(48, nowTs - (lastSampleTs || nowTs)));
        lastSampleTs = nowTs;
        const speed = Math.hypot(dx, dy) / dt; // px per ms
        const accel = 1 + Math.min(1.4, speed * 0.55);
        emaX = emaX * 0.28 + dx * 0.72;
        emaY = emaY * 0.28 + dy * 0.72;
        pendingDx += emaX * sens * 1.25 * accel;
        pendingDy += emaY * sens * 1.25 * accel;
        scheduleFlush();
      } else if (pts.size === 2 && lastCenter) {
        const arr = [...pts.values()];
        const c = { x: (arr[0].x + arr[1].x) / 2, y: (arr[0].y + arr[1].y) / 2 };
        const sdy = c.y - lastCenter.y;
        lastCenter = c;
        if (Math.abs(sdy) > 0.5) {
          moved = true;
          pendingScroll += sdy * 3.4;
          scheduleFlush();
        }
      }
    }
  });
  const onPadUp = (e) => {
    if (!pts.has(e.pointerId)) return;
    e.preventDefault();
    e.stopPropagation();
    pts.delete(e.pointerId);
    origins.delete(e.pointerId);
    if (pts.size === 0) {
      if (rafId || pendingDx || pendingDy || pendingScroll) {
        if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
        flushFrame();
      }
      pad.classList.remove('active');
      const dt = Date.now() - startAt;
      if (!moved && dt < 300) {
        if (maxFingers >= 2) mSend({ type: 'rightclick' });
        else mSend({ type: 'click' });
      }
      maxFingers = 0;
      lastCenter = null;
      resetMotion();
    }
  };
  pad.addEventListener('pointerup', onPadUp);
  pad.addEventListener('pointercancel', onPadUp);

  for (const b of mouseSheet.querySelectorAll('[data-m]')) {
    b.onclick = (e) => {
      e.stopPropagation();
      const act = b.dataset.m;
      if (act === 'drag') {
        mHolding = !mHolding;
        holdBtn.setAttribute('aria-pressed', String(mHolding));
        pad.classList.toggle('holding', mHolding);
        mSend({ type: mHolding ? 'mousedown' : 'mouseup' });
      } else if (act === 'scroll-up') mSend({ type: 'scroll', delta: 120 });
      else if (act === 'scroll-down') mSend({ type: 'scroll', delta: -120 });
      else mSend({ type: act });
    };
  }
  for (const b of mouseSheet.querySelectorAll('[data-k]')) {
    b.onclick = (e) => {
      e.stopPropagation();
      mSend({ type: 'key', key: b.dataset.k });
    };
  }
  // Native phone keyboard bridge: keeps typed text visible on the phone while diff-streaming live to the PC
  let kbdPrev = '';
  let kbdComposing = false;
  const syncClearBtn = () => { kbdClearBtn.hidden = !kbdInput.value; };
  const syncKbdDiff = () => {
    const cur = kbdInput.value || '';
    syncClearBtn();
    if (cur === kbdPrev) return;
    let common = 0;
    const lim = Math.min(kbdPrev.length, cur.length);
    while (common < lim && kbdPrev[common] === cur[common]) common++;
    const delCount = kbdPrev.length - common;
    const added = cur.slice(common);
    for (let i = 0; i < Math.min(delCount, 64); i++) mSend({ type: 'key', key: 'backspace' });
    if (added.length > 0) mSend({ type: 'text', text: added });
    kbdPrev = cur;
  };
  kbdClearBtn.onclick = (e) => {
    e.stopPropagation();
    kbdInput.value = '';
    kbdPrev = '';
    syncClearBtn();
    kbdInput.focus();
  };
  kbdBkspBtn.onclick = (e) => {
    e.stopPropagation();
    mSend({ type: 'key', key: 'backspace' });
    if (kbdInput.value.length > 0) {
      kbdInput.value = kbdInput.value.slice(0, -1);
      kbdPrev = kbdInput.value;
      syncClearBtn();
    }
  };
  kbdInput.addEventListener('focus', () => { kbdFocusBtn.setAttribute('aria-pressed', 'true'); });
  kbdInput.addEventListener('blur', () => {
    kbdFocusBtn.setAttribute('aria-pressed', 'false');
    kbdComposing = false;
  });
  kbdInput.addEventListener('compositionstart', () => { kbdComposing = true; });
  kbdInput.addEventListener('compositionend', () => {
    kbdComposing = false;
    syncKbdDiff();
  });
  kbdInput.addEventListener('input', (e) => {
    if (e.isComposing || kbdComposing) { syncClearBtn(); return; }
    syncKbdDiff();
  });
  kbdInput.addEventListener('keydown', (e) => {
    if (e.key === 'Backspace' && !kbdInput.value) {
      e.preventDefault();
      mSend({ type: 'key', key: 'backspace' });
      return;
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      kbdComposing = false;
      syncKbdDiff();
      mSend({ type: 'key', key: 'enter' });
      kbdInput.value = '';
      kbdPrev = '';
      syncClearBtn();
      return;
    }
    const navMap = { Tab: 'tab', Escape: 'esc', ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right' };
    if (navMap[e.key]) {
      e.preventDefault();
      mSend({ type: 'key', key: navMap[e.key] });
      return;
    }
    if ((e.ctrlKey || e.metaKey) && e.key.length === 1 && /^[a-z0-9]$/i.test(e.key)) {
      e.preventDefault();
      mSend({ type: 'key', key: `ctrl+${e.key.toLowerCase()}` });
    }
  });
  const closeMouse = () => {
    if (mHolding) {
      mHolding = false;
      holdBtn.setAttribute('aria-pressed', 'false');
      pad.classList.remove('holding');
      fetch(api + '/browser/trackpad', {
        method: 'POST', credentials: 'same-origin', cache: 'no-store',
        headers: { ...headers, 'Content-Type': 'application/json' },
        body: JSON.stringify({ type: 'mouseup' }),
      }).catch(() => {});
    }
    mClosed = true;
    lanResolveId++;
    stopPcView();
    cancelPcLong();
    if (pcMoveRaf) { cancelAnimationFrame(pcMoveRaf); pcMoveRaf = 0; }
    pcPendingNorm = null;
    pcPts.clear();
    resetPcZoom();
    clearTimeout(mRetry);
    if (mws) {
      const closing = mws;
      mws = null;
      closing.onopen = closing.onclose = closing.onerror = null;
      try { closing.close(); } catch (_) {}
    }
  };
  mouseSheet.onclose = closeMouse;
  mouseSheet.addEventListener('click', (e) => { if (e.target === mouseSheet) mouseSheet.close(); });
  mouseSheet.querySelector('.close').onclick = () => mouseSheet.close();
  mouseBtn.onclick = () => { mClosed = false; mouseSheet.showModal(); resolveLanTarget(); };

  // ---- Switch Android Screens from PWA ----
  const androidBtn = document.createElement('button');
  androidBtn.id = 'pbAndroid';
  androidBtn.type = 'button';
  androidBtn.setAttribute('aria-label', 'Switch Android screen');
  androidBtn.title = 'Switch Android screen';
  androidBtn.innerHTML = '<svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="5" y="2" width="14" height="20" rx="3"/><line x1="10" y1="18" x2="14" y2="18"/></svg>';
  const androidSheet = document.createElement('dialog');
  androidSheet.id = 'pbAndroidSheet';
  androidSheet.innerHTML = `<header><h2>Android screen</h2><span class="pb-android-badge" id="pbAndroidLockBadge">Unlocked</span><button aria-label="Close" class="close">×</button></header>
    <button type="button" class="pb-android-lock" aria-pressed="false">
      <span class="pb-lock-label"><svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 7.5-1.9"/></svg><span>Lock screen (no auto-return)</span></span>
      <span class="pb-lock-state">Off</span>
    </button>
    <div class="pb-android-step"><button type="button" data-step="prev">‹ Prev</button><button type="button" data-step="next">Next ›</button></div>
    <div class="pb-android-pages"></div>
    <p class="pb-android-status" role="status"></p>`;
  document.body.append(androidBtn, androidSheet);

  const aPages = androidSheet.querySelector('.pb-android-pages');
  const aStatus = androidSheet.querySelector('.pb-android-status');
  const aLockBtn = androidSheet.querySelector('.pb-android-lock');
  const aLockBadge = androidSheet.querySelector('#pbAndroidLockBadge');
  const aLockState = androidSheet.querySelector('.pb-lock-state');
  let aGen = 0, aCurrentId = null, aLocked = false;
  const paintLock = () => {
    aLockBtn.setAttribute('aria-pressed', String(aLocked));
    aLockBadge.textContent = aLocked ? 'Locked' : 'Unlocked';
    aLockBadge.classList.toggle('locked', aLocked);
    aLockState.textContent = aLocked ? 'On' : 'Off';
    aLockBtn.querySelector('path').setAttribute('d', aLocked ? 'M8 11V7a4 4 0 0 1 8 0v4' : 'M8 11V7a4 4 0 0 1 7.5-1.9');
  };
  const paintAndroidCurrent = () => {
    for (const b of aPages.querySelectorAll('button[data-page]')) {
      b.setAttribute('aria-current', String(b.dataset.page === aCurrentId));
    }
  };
  const switchAndroid = async (params, label, onSuccess) => {
    const mine = ++aGen;
    aStatus.textContent = label + '…';
    try {
      const r = await fetch(api + '/browser/android-page?' + new URLSearchParams(params), {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { ...headers },
      });
      const data = await r.json().catch(() => ({}));
      if (mine !== aGen) return;
      if (!r.ok) throw new Error(data.error || (r.status === 401 ? 'Pair this browser again.' : 'Could not update Android screen.'));
      if (params.page) { aCurrentId = params.page; paintAndroidCurrent(); }
      if (onSuccess) onSuccess();
      aStatus.textContent = label + ' done.';
    } catch (e) {
      if (mine === aGen) aStatus.textContent = e.message || 'Could not update Android screen.';
    }
  };
  aLockBtn.onclick = () => {
    const next = !aLocked;
    switchAndroid({ lock: next ? 'on' : 'off' }, next ? 'Locking Android screen' : 'Unlocking Android screen', () => {
      aLocked = next;
      paintLock();
    });
  };
  for (const b of androidSheet.querySelectorAll('[data-step]')) {
    b.onclick = () => {
      const params = { step: b.dataset.step };
      if (aLocked) params.lock = 'on';
      switchAndroid(params, b.dataset.step === 'prev' ? 'Previous screen' : 'Next screen');
    };
  }
  const loadAndroidPages = async () => {
    aStatus.textContent = '';
    if (!aPages.childElementCount) {
      aPages.innerHTML = '<div style="grid-column:1/-1;text-align:center;color:#8e8e93;padding:12px">Loading pages…</div>';
    }
    try {
      const r = await fetch(api + '/config', { credentials: 'same-origin', cache: 'no-store', headers: { ...headers } });
      if (!r.ok) throw new Error(r.status === 401 ? 'Pair this browser again.' : 'Could not load pages.');
      const d = await r.json();
      const list = (d.pages || []).filter(p => p.enabled !== false && !p.subPage);
      aPages.replaceChildren(...list.map(p => {
        const b = document.createElement('button');
        b.type = 'button';
        b.dataset.page = p.id;
        const iconPrefix = p.icon && !/^[a-z0-9-]+$/i.test(p.icon) ? p.icon + ' ' : '';
        b.textContent = iconPrefix + (p.title || p.id);
        b.onclick = () => {
          const params = { page: p.id };
          if (aLocked) params.lock = 'on';
          switchAndroid(params, 'Switch to ' + (p.title || p.id));
        };
        return b;
      }));
      paintAndroidCurrent();
    } catch (e) {
      aStatus.textContent = e.message || 'Could not load pages.';
      const retry = document.createElement('button');
      retry.type = 'button';
      retry.style.gridColumn = '1 / -1';
      retry.style.textAlign = 'center';
      retry.textContent = 'Retry';
      retry.onclick = loadAndroidPages;
      aPages.replaceChildren(retry);
    }
  };
  androidSheet.addEventListener('click', (e) => { if (e.target === androidSheet) androidSheet.close(); });
  androidSheet.querySelector('.close').onclick = () => androidSheet.close();
  androidBtn.onclick = () => { loadAndroidPages(); androidSheet.showModal(); };

  // ---- Multi-Device Phone Speaker (Web Audio PWA + Remote Android L/R) ----
  installSpeakerUi({ api, headers, isAndroid: false });

  for (const type of ['pointerdown', 'touchstart', 'click']) {
    for (const el of [mouseBtn, mouseSheet, androidBtn, androidSheet]) el.addEventListener(type, e => e.stopPropagation());
  }
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) {
      if (mouseSheet.open) mouseSheet.close();
      if (androidSheet.open) androidSheet.close();
    }
  });
}
