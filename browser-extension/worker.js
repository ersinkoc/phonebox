// PhoneBox browser extension, service worker: starts and stops sending a tab's video, and carries its pictures to the
// PhoneBox agent on this computer (http://127.0.0.1, the agent's own port only). The page's script (grab.js) can't reach
// the agent itself: an https page may not call a local http address. Nothing goes anywhere else.
'use strict';

const DEFAULT_PORT = 8765;

async function port() {
  const { port } = await chrome.storage.local.get('port');
  return Number.isInteger(port) && port >= 1024 && port <= 65535 ? port : DEFAULT_PORT;
}
const agent = async (path) => `http://127.0.0.1:${await port()}${path}`;

// tabId -> { camera, frameId }, kept across the worker's restarts
async function sessions() { return (await chrome.storage.session.get('sessions')).sessions || {}; }
// Changes go one after another: two at once (two tabs closed together) would each write back what it read, and one
// change would be lost.
let changes = Promise.resolve();
function keep(tabId, session) {
  const change = changes.then(async () => {
    const all = await sessions();
    if (session) all[tabId] = session; else delete all[tabId];
    await chrome.storage.session.set({ sessions: all });
    await chrome.action.setBadgeText({ tabId, text: session ? '●' : '' }).catch(() => {});
    if (session) await chrome.action.setBadgeBackgroundColor({ tabId, color: '#dc2626' }).catch(() => {});
  });
  changes = change.catch(() => {});
  return change;
}

// The browser-tab cameras set up in PhoneBox (Settings › General › Cameras), and whether their switch is on.
async function list() {
  try {
    const r = await fetch(await agent('/api/camera/tabs'), { cache: 'no-store' });
    if (!r.ok) return { problem: 'noAgent' };
    return await r.json();
  } catch (_) {
    return { problem: 'noAgent' };
  }
}

// How big the largest playing (or ready) video in a frame is; run in each frame of the tab.
function measure() {
  let best = 0;
  for (const v of document.querySelectorAll('video')) {
    if (v.readyState < 2 || !v.videoWidth) continue;
    const r = v.getBoundingClientRect();
    const area = Math.max(1, r.width * r.height) * (v.paused ? 1 : 4);
    if (area > best) best = area;
  }
  return best;
}

async function start(tabId, camera, fps) {
  let found;
  try {
    found = await chrome.scripting.executeScript({ target: { tabId, allFrames: true }, func: measure });
  } catch (_) {
    return { problem: 'noAccess' };
  }
  const best = found.filter((f) => f.result > 0).sort((a, b) => b.result - a.result)[0];
  if (!best) return { problem: 'noVideo' };
  const old = (await sessions())[tabId];
  if (old) await chrome.tabs.sendMessage(tabId, { cmd: 'stop' }, { frameId: old.frameId }).catch(() => {});
  await chrome.scripting.executeScript({ target: { tabId, frameIds: [best.frameId] }, files: ['grab.js'] });
  await chrome.tabs.sendMessage(tabId, { cmd: 'start', camera, fps }, { frameId: best.frameId });
  await keep(tabId, { camera, frameId: best.frameId });
  return { ok: true };
}

async function stop(tabId) {
  const s = (await sessions())[tabId];
  if (s) await chrome.tabs.sendMessage(tabId, { cmd: 'stop' }, { frameId: s.frameId }).catch(() => {});
  await keep(tabId, null);
  return { ok: true };
}

// One picture (a JPEG as a data: URL), or none just to ask whether a Camera widget wants this camera now.
async function send(camera, data) {
  const body = data ? await (await fetch(data)).blob() : new Blob([]);
  try {
    const r = await fetch(await agent('/api/camera/tab?id=' + encodeURIComponent(camera)), {
      method: 'POST', cache: 'no-store', headers: { 'Content-Type': 'image/jpeg' }, body,
    });
    if (r.status === 404) return { problem: 'missing' };
    if (r.status === 403) return { problem: 'off' };
    return { wanted: !!(await r.json().catch(() => ({}))).wanted };
  } catch (_) {
    return { problem: 'noAgent' };
  }
}

chrome.runtime.onMessage.addListener((msg, sender, reply) => {
  const run = async () => {
    switch (msg.cmd) {
      case 'list': return list();
      case 'state': return { session: (await sessions())[msg.tabId] || null, port: await port() };
      case 'port': await chrome.storage.local.set({ port: msg.port }); return { ok: true };
      case 'start': return start(msg.tabId, msg.camera, msg.fps);
      case 'stop': return stop(msg.tabId);
      case 'frame': return send(msg.camera, msg.data);
      // the page's script gave up (the video was removed, or the site doesn't allow copying its picture)
      case 'ended': if (sender.tab) await keep(sender.tab.id, null); return { ok: true };
      default: return { problem: 'unknown' };
    }
  };
  run().then(reply, () => reply({ problem: 'unknown' }));
  return true; // the reply comes later
});

chrome.tabs.onRemoved.addListener((tabId) => { keep(tabId, null); });
// a page that loads again loses its script, and the sending stops with it (a site that only changes its address, like
// YouTube going to the next video, keeps it): ask the script, and forget the tab if it's gone
chrome.tabs.onUpdated.addListener(async (tabId, info) => {
  if (info.status !== 'complete') return;
  const s = (await sessions())[tabId];
  if (s) await chrome.tabs.sendMessage(tabId, { cmd: 'ping' }, { frameId: s.frameId }).catch(() => keep(tabId, null));
});
