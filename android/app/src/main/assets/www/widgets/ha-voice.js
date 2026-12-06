import { API, PANEL_HEADERS, bridge, curPage, h, haptic, icon, pages, t, toast } from '../main.js';
import { W } from '../registry.js';
import { dictationErrors, dictationSessions } from './dictation-session.js';

// Tap-to-talk for Home Assistant: the existing Android Dictation recognizer provides one-shot STT.
const MAX_CHARS = 1000;
const haVoiceSpeechHandlers = new Set();
let haVoiceSpeechOwner = null;
window.onHaVoiceSpeechChanged = (active) => {
  const owner = haVoiceSpeechOwner;
  const playing = Boolean(active);
  for (const handler of [...haVoiceSpeechHandlers]) handler(playing, owner);
  if (!playing) haVoiceSpeechOwner = null;
};

W['ha-voice'] = {
  needs: [],
  create(box, { o, page, w }) {
    box.classList.add('dc', 'ha-voice');
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    const mic = h('button', 'dc-mic', icon('mic'));
    mic.setAttribute('aria-label', t('w.haVoice.tap'));
    const said = h('div', 'dc-text');
    const reply = h('div', 'ha-voice-reply');
    const note = h('div', 'dc-note', t('w.haVoice.tap'));
    box.append(mic, said, reply, note);

    let alive = true;
    let session = 0;
    let watch = 0;
    let processing = false;
    let speechActive = false;
    let ownsSpeech = false;
    let requestGeneration = 0;
    let activeController = null;
    const can = !!(bridge && bridge.listen && bridge.canListen);
    const visible = () => !document.body.classList.contains('night') && pages[curPage] === page && !box.closest('.stack-item:not(.active)');

    const say = (key) => { note.textContent = key ? t(key) : ''; };
    const refreshWatch = () => {
      const active = alive && (session || processing || speechActive);
      if (active && !watch) watch = setInterval(guard, 500);
      else if (!active && watch) { clearInterval(watch); watch = 0; }
    };
    const endListening = () => {
      if (session) dictationSessions.delete(session);
      session = 0;
      mic.classList.remove('on');
      refreshWatch();
    };
    const invalidateRequest = () => {
      requestGeneration++;
      if (activeController) activeController.abort();
      activeController = null;
      processing = false;
      refreshWatch();
    };
    const stopSpeech = () => {
      if (ownsSpeech && bridge?.stopHaVoice) bridge.stopHaVoice();
      if (haVoiceSpeechOwner === speechChanged) haVoiceSpeechOwner = null;
      ownsSpeech = false;
      speechActive = false;
      refreshWatch();
    };
    const guard = () => {
      if (visible()) { refreshWatch(); return; }
      let changed = false;
      if (session) {
        bridge.cancelListening(session);
        endListening();
        changed = true;
      }
      if (processing || activeController) {
        invalidateRequest();
        changed = true;
      }
      if (speechActive) {
        stopSpeech();
        changed = true;
      }
      if (changed) say('w.haVoice.tap');
      refreshWatch();
    };
    const speechChanged = (active, owner) => {
      if (!alive) return;
      if (active && owner === speechChanged) {
        ownsSpeech = true;
        speechActive = true;
      } else {
        if (!active) ownsSpeech = false;
        speechActive = false;
      }
      refreshWatch();
    };
    haVoiceSpeechHandlers.add(speechChanged);

    async function process(text) {
      const clean = String(text).replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g, ' ').trim()
        .split(/\s+/).filter(Boolean).join(' ');
      if (!clean) { say('w.dictate.noMatch'); return; }
      if (clean.length > MAX_CHARS) { say('w.haVoice.tooLong'); return; }
      const query = encodeURIComponent(clean);
      if (query.length > 12_000) { say('w.haVoice.tooLong'); return; }

      invalidateRequest();
      const generation = ++requestGeneration;
      processing = true;
      refreshWatch();
      say('w.haVoice.processing');
      const ctl = new AbortController();
      activeController = ctl;
      const timer = setTimeout(() => ctl.abort(), 30_000);
      try {
        const r = await fetch(`${API}/conversation/process?${wq}&text=${query}`, {
          method: 'POST', cache: 'no-store', signal: ctl.signal, headers: PANEL_HEADERS,
        });
        let body = null;
        try { body = await r.json(); } catch (_) {}
        if (!alive || generation !== requestGeneration) return;
        if (!r.ok) throw new Error(body?.error || `HTTP ${r.status}`);
        const answer = typeof body?.reply === 'string' ? body.reply.trim() : '';
        if (!answer) throw new Error(t('w.haVoice.noReply'));
        if (alive && generation === requestGeneration) {
          reply.textContent = answer;
          say('w.haVoice.done');
          if (o.tts === true && bridge?.speakHaVoice) {
            haVoiceSpeechOwner = speechChanged;
            const started = bridge.speakHaVoice(answer, String(o.language || '').trim());
            if (started === true) {
              ownsSpeech = true;
              speechActive = true;
            } else if (haVoiceSpeechOwner === speechChanged) {
              haVoiceSpeechOwner = null;
              ownsSpeech = false;
              speechActive = false;
            }
            refreshWatch();
          }
        }
      } catch (e) {
        if (alive && generation === requestGeneration) {
          say('');
          toast(e?.message || t('w.offline'), 'err');
        }
      } finally {
        clearTimeout(timer);
        if (activeController === ctl) activeController = null;
        if (generation === requestGeneration) {
          processing = false;
          refreshWatch();
        }
      }
    }

    function onSpeech(kind, text) {
      if (!alive) return;
      if (kind === 'ready') {
        said.textContent = '';
        reply.textContent = '';
        say('w.dictate.listening');
      } else if (kind === 'partial') {
        said.textContent = text;
      } else if (kind === 'final') {
        endListening();
        said.textContent = text;
        if (text.trim()) process(text);
        else say('w.dictate.noMatch');
      } else if (kind === 'error') {
        endListening();
        say(text === 'cancelled' ? 'w.haVoice.tap' : dictationErrors[text] || 'w.dictate.noMatch');
      }
    }

    mic.onclick = () => {
      haptic();
      if (!can) { say('w.haVoice.update'); return; }
      invalidateRequest();
      if (speechActive) stopSpeech();
      if (session) { bridge.stopListening(session); return; }
      if (!bridge.canListen()) { say('w.dictate.unavailable'); return; }
      session = bridge.listen(String(o.language || '').trim(), o.offline === true) || 0;
      if (!session) return;
      dictationSessions.set(session, onSpeech);
      refreshWatch();
      mic.classList.add('on');
      said.textContent = '';
      reply.textContent = '';
      say('w.dictate.listening');
    };

    if (!can) say('w.haVoice.update');

    return {
      update() { guard(); },
      destroy() {
        alive = false;
        if (session) {
          bridge.cancelListening(session);
          endListening();
        }
        invalidateRequest();
        if (speechActive) stopSpeech();
        haVoiceSpeechHandlers.delete(speechChanged);
        if (watch) clearInterval(watch);
        watch = 0;
      },
    };
  },
};
