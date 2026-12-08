import { API, PANEL_HEADERS, bridge, curPage, h, haptic, icon, pages, t } from '../main.js';
import { W } from '../registry.js';
import { dictationErrors, dictationSessions } from './dictation-session.js';

// Tap-to-talk for Home Assistant: the existing Android Dictation recognizer provides one-shot STT.
const MAX_CHARS = 1000;
const VOICE_REQUEST_TIMEOUT_MS = 40_000;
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
    const note = h('div', 'dc-note');
    box.append(mic, said, note);
    note.textContent = '';

    let alive = true;
    let session = 0;
    let watch = 0;
    let processing = false;
    let speechActive = false;
    let ownsSpeech = false;
    let requestGeneration = 0;
    let activeController = null;
    let successTimer = 0;
    const can = !!(bridge && bridge.listen && bridge.canListen);
    const visible = () => !document.body.classList.contains('night') && pages[curPage] === page && !box.closest('.stack-item:not(.active)');

    const refreshWatch = () => {
      const active = alive && (session || processing || speechActive);
      if (active && !watch) watch = setInterval(guard, 500);
      else if (!active && watch) { clearInterval(watch); watch = 0; }
    };
    const endListening = (utteranceId = session) => {
      if (!utteranceId || utteranceId !== session) return;
      dictationSessions.delete(utteranceId);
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
      if (session) {
        bridge.cancelListening(session);
        endListening();
      }
      if (processing || activeController) {
        invalidateRequest();
      }
      if (speechActive) {
        stopSpeech();
      }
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
      if (!alive || !visible()) { guard(); return; }
      if (o.control !== true) { said.textContent = ''; note.textContent = t('w.haVoice.controlOff'); return; }
      // The recognized transcript is sent directly to the Agent and then to Home Assistant as free text.
      const clean = String(text).replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g, ' ').trim()
        .split(/\s+/).filter(Boolean).join(' ');
      if (!clean) { said.textContent = ''; note.textContent = t('w.dictate.noMatch'); return; }
      if (clean.length > MAX_CHARS) { said.textContent = ''; note.textContent = t('w.haVoice.tooLong'); return; }

      invalidateRequest();
      const generation = ++requestGeneration;
      processing = true;
      said.textContent = '';
      note.textContent = '';
      mic.classList.add('processing');
      refreshWatch();
      const ctl = new AbortController();
      activeController = ctl;
      let deadlineExpired = false;
      const timer = setTimeout(() => {
        deadlineExpired = true;
        ctl.abort();
      }, VOICE_REQUEST_TIMEOUT_MS);
      let body = null;
      let responseStatus = 0;
      try {
        const r = await fetch(`${API}/conversation/process?${wq}`, {
          method: 'POST', cache: 'no-store', signal: ctl.signal,
          body: JSON.stringify({ text: clean }),
          headers: { ...PANEL_HEADERS, 'X-PhoneBox-Timeout': String(VOICE_REQUEST_TIMEOUT_MS) },
        });
        responseStatus = r.status;
        try { body = await r.json(); } catch (_) {}
        if (!alive || generation !== requestGeneration) return;
        if (!visible()) { guard(); return; }
        if (!r.ok) throw new Error(body?.error || `HTTP ${r.status}`);
        const answer = typeof body?.reply === 'string' ? body.reply.trim() : '';
        if (!answer) throw new Error(t('w.haVoice.noReply'));
        if (alive && visible() && generation === requestGeneration) {
          said.textContent = answer;
          note.textContent = '';
          mic.classList.remove('success');
          void mic.offsetWidth;
          mic.classList.add('success');
          clearTimeout(successTimer);
          successTimer = setTimeout(() => mic.classList.remove('success'), 900);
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
        if (alive && visible() && generation === requestGeneration) {
          const errorCode = body?.errorCode;
          let message = '';
          if (e?.name === 'AbortError' && deadlineExpired) message = t('w.haVoice.timeout');
          else if (errorCode === 'status') message = t('w.haVoice.status', { status: body?.status || responseStatus || '—' });
          else if (errorCode) {
            const key = ({
              widgetDisabled: 'w.haVoice.widgetDisabled',
              nothingRecognized: 'w.haVoice.nothingRecognized',
              textTooLong: 'w.haVoice.tooLong',
              setupRequired: 'w.haVoice.setupRequired',
              responseTooLarge: 'w.haVoice.responseTooLarge',
              noReply: 'w.haVoice.noReply',
              timeout: 'w.haVoice.timeout',
              upstream: 'w.haVoice.didNotAnswer',
              unreadable: 'w.haVoice.unreadable',
              didNotAnswer: 'w.haVoice.didNotAnswer',
            })[errorCode];
            message = key ? t(key) : '';
          }
          if (!message) {
            const legacy = String(body?.error || e?.message || '').trim();
            const legacyKey = ({
              'the Home Assistant voice widget is not enabled': 'w.haVoice.widgetDisabled',
              'voice control is turned off': 'w.haVoice.controlOff',
              'nothing was recognized': 'w.haVoice.nothingRecognized',
              'the text is too long': 'w.haVoice.tooLong',
              'Set up Home Assistant in Settings › General': 'w.haVoice.setupRequired',
              'Home Assistant returned too much text': 'w.haVoice.responseTooLarge',
              'Home Assistant returned no spoken reply': 'w.haVoice.noReply',
              'Home Assistant did not answer': 'w.haVoice.didNotAnswer',
              'Home Assistant returned an unreadable answer': 'w.haVoice.unreadable',
            })[legacy];
            message = legacyKey ? t(legacyKey) : (legacy || t('w.offline'));
          }
          said.textContent = '';
          note.textContent = message;
        }
      } finally {
        clearTimeout(timer);
        mic.classList.remove('processing');
        if (activeController === ctl) activeController = null;
        if (generation === requestGeneration) {
          processing = false;
          refreshWatch();
        }
      }
    }

    function onSpeech(kind, text, utteranceId) {
      if (!alive || utteranceId !== session) return;
      if (kind === 'ready') {
        said.textContent = '';
        note.textContent = t('w.dictate.listening');
      } else if (kind === 'partial') {
        said.textContent = text;
        note.textContent = '';
      } else if (kind === 'final') {
        endListening(utteranceId);
        if (!visible()) { guard(); return; }
        if (text.trim()) process(text);
        else { said.textContent = ''; note.textContent = t('w.dictate.noMatch'); }
      } else if (kind === 'error') {
        endListening(utteranceId);
        if (!visible()) { guard(); return; }
        said.textContent = '';
        if (text !== 'cancelled') note.textContent = t(dictationErrors[text] || 'w.dictate.noMatch');
        else note.textContent = t('w.haVoice.tap');
      }
    }

    mic.onclick = () => {
      haptic();
      if (o.control !== true) { said.textContent = ''; note.textContent = t('w.haVoice.controlOff'); return; }
      if (!can) { said.textContent = ''; note.textContent = t('w.haVoice.update'); return; }
      invalidateRequest();
      mic.classList.remove('success');
      said.textContent = '';
      note.textContent = t('w.haVoice.tap');
      clearTimeout(successTimer);
      if (speechActive) stopSpeech();
      if (session) { bridge.stopListening(session); return; }
      if (!bridge.canListen()) { said.textContent = ''; note.textContent = t('w.dictate.unavailable'); return; }
      session = bridge.listen(String(o.language || '').trim(), o.offline === true) || 0;
      if (!session) return;
      dictationSessions.set(session, onSpeech);
      refreshWatch();
      mic.classList.add('on');
    };

    if (!can) mic.setAttribute('aria-description', t('w.haVoice.update'));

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
        clearTimeout(successTimer);
        haVoiceSpeechHandlers.delete(speechChanged);
        if (watch) clearInterval(watch);
        watch = 0;
      },
    };
  },
};
