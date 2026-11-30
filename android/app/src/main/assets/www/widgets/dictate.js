import { API, PANEL_HEADERS, bridge, curPage, h, haptic, icon, pages, t, toast } from '../main.js';
import { W } from '../registry.js';

// ---------------------------------------------------------------- dictation
// Tap the microphone, speak, and the text is typed into the app in front on the PC. The phone's own speech recognizer
// (Android, through the app's bridge) turns speech into text; the agent types it, and only when this widget's own
// "Type the text on the computer" option is on. The microphone is open only while the button shows it, at most a
// minute, and never while the widget is out of sight. Nothing is stored.

// Each recognition session has an id from the bridge; its events go to the widget that started it, so one widget's
// session never ends or answers another's.
const sessions = new Map();
window.onAndroidSpeech = (kind, text, id) => { const handler = sessions.get(id); if (handler) handler(kind, text); };

const MAX_CHARS = 1000; // Dictation.MaxChars on the agent

const ERRORS = {
  '1': 'w.dictate.network', '2': 'w.dictate.network', '4': 'w.dictate.network', '13': 'w.dictate.network',
  '6': 'w.dictate.noMatch', '7': 'w.dictate.noMatch',
  '9': 'w.dictate.permission', permission: 'w.dictate.permission', 'permission-blocked': 'w.dictate.permissionBlocked',
  unavailable: 'w.dictate.unavailable', 'offline-unsupported': 'w.dictate.offlineUnsupported', 'offline-unavailable': 'w.dictate.network',
};

/** Shared speech-recognition setup used by Dictation and Voice macros. */
export function bindSpeech(box, { o, page, tapKey = 'w.dictate.tap', controlOffKey = 'w.dictate.controlOff', onText }) {
  box.classList.add('dc');
  const mic = h('button', 'dc-mic', icon('mic'));
  mic.setAttribute('aria-label', t(tapKey));
  const said = h('div', 'dc-text');
  const note = h('div', 'dc-note', t(tapKey));
  box.append(mic, said, note);

  let alive = true, session = 0;
  const can = !!(bridge && bridge.listen && bridge.canListen);
  const visible = () => !document.body.classList.contains('night') && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
  let watch = 0;
  const done = () => { sessions.delete(session); session = 0; mic.classList.remove('on'); clearInterval(watch); watch = 0; };
  // update() reaches only widgets near the shown page and stops at night, so a session watches by itself
  const guard = () => { if (session && !visible()) { bridge.cancelListening(session); done(); say(tapKey); } };
  const say = (key) => { note.textContent = key ? t(key) : ''; };

  function onSpeech(kind, text) {
    if (!alive) return;
    if (kind === 'ready') { said.textContent = ''; say('w.dictate.listening'); }
    else if (kind === 'partial') said.textContent = text;
    else if (kind === 'final') {
      done();
      said.textContent = text;
      if (text.trim()) onText(text, { say, isAlive: () => alive }); else say('w.dictate.noMatch');
    } else if (kind === 'error') {
      done();
      say(text === 'cancelled' ? tapKey : ERRORS[text] || 'w.dictate.noMatch');
    }
  }

  mic.onclick = () => {
    haptic();
    if (!can) { say('w.dictate.update'); return; }
    if (session) { bridge.stopListening(session); return; }
    if (!bridge.canListen()) { say('w.dictate.unavailable'); return; }
    // a session another widget runs is cancelled by the bridge, and that widget hears so through its own id
    session = bridge.listen(String(o.language || '').trim(), o.offline === true) || 0;
    if (!session) return;
    sessions.set(session, onSpeech);
    watch = setInterval(guard, 500);
    mic.classList.add('on');
    said.textContent = '';
    say('w.dictate.listening');
  };

  if (!can) say('w.dictate.update');
  else if (o.control !== true) say(controlOffKey);

  return {
    say,
    note,
    isAlive: () => alive,
    update: guard,
    destroy() {
      alive = false;
      if (session) bridge.cancelListening(session);
      done();
    },
  };
}

W.dictate = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    const speech = bindSpeech(box, {
      o, page,
      tapKey: 'w.dictate.tap',
      controlOffKey: 'w.dictate.controlOff',
      onText: send,
    });

    async function send(text) {
      if (o.control !== true) { speech.say('w.dictate.controlOff'); return; }
      // in the query: the app's transport sends no request bodies. Nothing is cut short: a text the agent wouldn't take
      // whole (Dictation.MaxChars, its 16 KB request line) isn't sent at all
      const query = encodeURIComponent(text);
      if (text.length > MAX_CHARS || query.length > 12_000) { speech.say('w.dictate.tooLong'); return; }
      // the agent may take up to 25 s for the longest text (typing plus the queue); the app's transport waits 30 s
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 30_000);
      try {
        const r = await fetch(`${API}/dictate?${wq}&text=${query}`, { method: 'POST', cache: 'no-store', signal: ctl.signal,
          headers: PANEL_HEADERS });
        if (!r.ok) {
          let error = 'HTTP ' + r.status;
          try { error = (await r.json()).error || error; } catch (_) {}
          throw new Error(error);
        }
        if (speech.isAlive()) speech.say('w.dictate.sent');
      } catch (e) {
        if (speech.isAlive()) { speech.say(''); toast(e?.message || t('w.offline'), 'err'); }
      } finally { clearTimeout(timer); }
    }

    return { update: speech.update, destroy: speech.destroy };
  },
};
