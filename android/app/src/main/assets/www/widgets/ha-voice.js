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
    box.append(mic);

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
      // The recognized transcript is sent directly to the Agent and then to Home Assistant as free text.
      const clean = String(text).replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]+/g, ' ').trim()
        .split(/\s+/).filter(Boolean).join(' ');
      if (!clean) { toast(t('w.dictate.noMatch'), 'err'); return; }
      if (clean.length > MAX_CHARS) { toast(t('w.haVoice.tooLong'), 'err'); return; }
      const query = encodeURIComponent(clean);
      if (query.length > 12_000) { toast(t('w.haVoice.tooLong'), 'err'); return; }

      invalidateRequest();
      const generation = ++requestGeneration;
      processing = true;
      refreshWatch();
      const ctl = new AbortController();
      activeController = ctl;
      const timer = setTimeout(() => ctl.abort(), 30_000);
      let body = null;
      let responseStatus = 0;
      try {
        const r = await fetch(`${API}/conversation/process?${wq}&text=${query}`, {
          method: 'POST', cache: 'no-store', signal: ctl.signal,
          headers: { ...PANEL_HEADERS, 'X-PhoneBox-Timeout': '30000' },
        });
        responseStatus = r.status;
        try { body = await r.json(); } catch (_) {}
        if (!alive || generation !== requestGeneration) return;
        if (!visible()) { guard(); return; }
        if (!r.ok) throw new Error(body?.error || `HTTP ${r.status}`);
        const answer = typeof body?.reply === 'string' ? body.reply.trim() : '';
        if (!answer) throw new Error(t('w.haVoice.noReply'));
        if (alive && visible() && generation === requestGeneration) {
          toast(answer, 'ok', '', 2.6, () => {
            toast(answer, 'ok', '', Infinity, () => {
              document.getElementById('toast')?.classList.remove('reply-open');
            });
            document.getElementById('toast')?.classList.add('reply-open');
          });
          document.getElementById('toast')?.classList.remove('reply-open');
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
          if (e?.name === 'AbortError') message = t('w.haVoice.timeout');
          else if (errorCode === 'status') message = t('w.haVoice.status', { status: body?.status || responseStatus || '—' });
          else if (errorCode) {
            const key = ({
              widgetDisabled: 'w.haVoice.widgetDisabled',
              sendingOff: 'w.haVoice.sendingOff',
              nothingRecognized: 'w.haVoice.nothingRecognized',
              textTooLong: 'w.haVoice.tooLong',
              requestNotAllowed: 'w.haVoice.requestNotAllowed',
              setupRequired: 'w.haVoice.setupRequired',
              responseTooLarge: 'w.haVoice.responseTooLarge',
              noReply: 'w.haVoice.noReply',
              timeout: 'w.haVoice.timeout',
              unreadable: 'w.haVoice.unreadable',
              didNotAnswer: 'w.haVoice.didNotAnswer',
            })[errorCode];
            message = key ? t(key) : '';
          }
          if (!message) {
            const legacy = String(body?.error || e?.message || '').trim();
            const legacyKey = ({
              'the Home Assistant voice widget is not enabled': 'w.haVoice.widgetDisabled',
              'voice sending is off: turn on "Send voice requests to Home Assistant" in this widget\'s settings': 'w.haVoice.sendingOff',
              'nothing was recognized': 'w.haVoice.nothingRecognized',
              'the text is too long': 'w.haVoice.tooLong',
              'this voice request is not allowed': 'w.haVoice.requestNotAllowed',
              'Set up Home Assistant in Settings › General': 'w.haVoice.setupRequired',
              'Home Assistant returned too much text': 'w.haVoice.responseTooLarge',
              'Home Assistant returned no spoken reply': 'w.haVoice.noReply',
              'Home Assistant did not answer': 'w.haVoice.didNotAnswer',
              'Home Assistant returned an unreadable answer': 'w.haVoice.unreadable',
            })[legacy];
            message = legacyKey ? t(legacyKey) : (legacy || t('w.offline'));
          }
          toast(message, 'err');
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

    function onSpeech(kind, text, utteranceId) {
      if (!alive || utteranceId !== session) return;
      if (kind === 'final') {
        endListening(utteranceId);
        if (!visible()) { guard(); return; }
        if (text.trim()) process(text);
        else toast(t('w.dictate.noMatch'), 'err');
      } else if (kind === 'error') {
        endListening(utteranceId);
        if (!visible()) { guard(); return; }
        if (text !== 'cancelled') toast(t(dictationErrors[text] || 'w.dictate.noMatch'), 'err');
      }
    }

    mic.onclick = () => {
      haptic();
      if (!can) { toast(t('w.haVoice.update'), 'err'); return; }
      invalidateRequest();
      mic.classList.remove('success');
      clearTimeout(successTimer);
      if (speechActive) stopSpeech();
      if (session) { bridge.stopListening(session); return; }
      if (!bridge.canListen()) { toast(t('w.dictate.unavailable'), 'err'); return; }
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
