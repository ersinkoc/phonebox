// PhoneBox browser extension, the toolbar button's panel: pick the browser-tab camera and send this tab's video to it.
'use strict';

const $ = (id) => document.getElementById(id);
const m = (key, sub) => chrome.i18n.getMessage(key, sub) || key;
for (const el of document.querySelectorAll('[data-msg]')) el.textContent = m(el.dataset.msg);

const ask = (msg) => chrome.runtime.sendMessage(msg);
let tabId = 0, tabs = [];

function say(key, kind = '') {
  $('status').textContent = m(key);
  $('status').className = kind;
}

async function render() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  tabId = tab?.id || 0;
  const { session, port } = await ask({ cmd: 'state', tabId });
  $('port').value = port;
  const list = await ask({ cmd: 'list' });
  tabs = list.tabs || [];
  $('camera').replaceChildren(...tabs.map((c, i) => {
    const o = document.createElement('option');
    o.value = c.id;
    o.textContent = c.name || m('cameraN', String(i + 1));
    return o;
  }));
  if (session && tabs.some((c) => c.id === session.camera)) $('camera').value = session.camera;
  $('cameraLabel').hidden = tabs.length < 2;
  $('start').hidden = !!session || !tabs.length || list.on === false;
  $('stop').hidden = !session;
  if (list.problem) return say('noAgent', 'problem');
  if (list.on === false) return say('off', 'problem');
  if (!tabs.length) return say('noCamera', 'problem');
  say(session ? 'sending' : 'ready', session ? 'live' : '');
}

$('start').onclick = async () => {
  const cam = tabs.find((c) => c.id === $('camera').value) || tabs[0];
  const r = await ask({ cmd: 'start', tabId, camera: cam.id, fps: cam.fps });
  if (r?.problem) return say(r.problem, 'problem');
  render();
};
$('stop').onclick = async () => { await ask({ cmd: 'stop', tabId }); render(); };
$('port').onchange = async () => {
  const port = Number($('port').value);
  if (Number.isInteger(port) && port >= 1024 && port <= 65535) { await ask({ cmd: 'port', port }); render(); }
};

render();
