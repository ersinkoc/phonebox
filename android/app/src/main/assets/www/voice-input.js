/* Arabic & English speech-to-text controls for PhoneBox prompt and approval inputs. */
import { bridge } from './main.js';
import { dictationSessions } from './widgets/dictation-session.js';
const LANG_KEY = 'pb_voice_lang';
const LANGS = [
  { code: 'en-US', label: 'EN', title: 'English voice input' },
  { code: 'ar-EG', label: 'عربي', title: 'Arabic voice input' },
];

export function createVoiceControls(input, onStatus) {
  if (input) input.setAttribute('dir', 'auto');
  const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
  const isIOS = /iPhone|iPad|iPod/i.test(navigator.userAgent || '')
    || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  const choices = bridge ? LANGS : [...LANGS, { code: 'keyboard', label: '⌨', title: 'Keyboard dictation' }];
  let langIdx = 0;
  try { langIdx = Math.max(0, choices.findIndex(l => l.code === localStorage.getItem(LANG_KEY))); } catch {}
  let nativeId = 0;
  let rec = null;
  let listening = false;
  let baseText = '';
  let stopTimer = 0;

  const wrap = document.createElement('span');
  wrap.className = 'pb-voice-controls';

  const langBtn = document.createElement('button');
  langBtn.type = 'button';
  langBtn.className = 'pb-voice-lang';

  const micBtn = document.createElement('button');
  micBtn.type = 'button';
  micBtn.className = 'pb-voice-mic';
  micBtn.setAttribute('aria-label', 'Voice input');
  micBtn.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="9" y="2" width="6" height="11" rx="3"/><path d="M5 10a7 7 0 0 0 14 0"/><line x1="12" y1="17" x2="12" y2="22"/><line x1="8" y1="22" x2="16" y2="22"/></svg>';

  const syncLang = () => {
    const cur = choices[langIdx];
    langBtn.textContent = cur.label;
    langBtn.title = cur.title;
    langBtn.setAttribute('aria-label', cur.title);
    try { localStorage.setItem(LANG_KEY, cur.code); } catch (_) {}
  };
  syncLang();

  const cleanupState = () => {
    clearTimeout(stopTimer);
    stopTimer = 0;
    listening = false;
    micBtn.classList.remove('listening');
    micBtn.setAttribute('aria-pressed', 'false');
    rec = null;
  };

  const stop = () => {
    if (nativeId) {
      dictationSessions.delete(nativeId);
      bridge.cancelListening(nativeId);
      nativeId = 0;
    }
    const r = rec;
    cleanupState();
    if (r) {
      try { r.abort ? r.abort() : r.stop(); } catch (_) {}
    }
  };

  langBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    const wasListening = listening;
    if (wasListening) stop();
    langIdx = (langIdx + 1) % choices.length;
    syncLang();
    if (onStatus) onStatus(choices[langIdx].code === 'keyboard' ? 'Keyboard dictation' : choices[langIdx].code === 'ar-EG' ? 'Voice: العربية' : 'Voice: English');
    if (wasListening) start();
  });

  const start = () => {
    const choice = choices[langIdx];
    if (choice.code === 'keyboard') {
      input?.focus();
      onStatus?.('Tap the microphone on the keyboard for Arabic or English.');
      return;
    }
    if (bridge?.canListen?.()) {
      stop();
      baseText = (input?.value || '').trim();
      nativeId = bridge.listen(choice.code, false);
      if (!nativeId) { onStatus?.('Voice unavailable. Use the keyboard microphone.'); return; }
      listening = true;
      micBtn.classList.add('listening');
      micBtn.setAttribute('aria-pressed', 'true');
      onStatus?.(choice.code === 'ar-EG' ? 'جارٍ الاستماع…' : 'Listening…');
      dictationSessions.set(nativeId, (kind, text, id) => {
        if (nativeId !== id) return;
        if ((kind === 'partial' || kind === 'final') && text && input) {
          input.value = [baseText, text].filter(Boolean).join(' ');
          input.dispatchEvent(new Event('input', { bubbles: true }));
        }
        if (kind === 'final' || kind === 'error') {
          dictationSessions.delete(id);
          nativeId = 0;
          stop();
          onStatus?.(kind === 'error' ? 'Try again or use the keyboard mic.' : '');
        }
      });
      return;
    }
    if (!SR) {
      if (onStatus) onStatus('Tap the mic on your keyboard to dictate.');
      if (input) input.focus();
      return;
    }
    stop();
    const cur = choices[langIdx];
    baseText = (input?.value || '').trim();
    const instance = new SR();
    instance.lang = cur.code;
    instance.interimResults = true;
    // iOS Safari / WebKit breaks or duplicates text when continuous=true
    instance.continuous = !isIOS;
    instance.maxAlternatives = 1;
    rec = instance;
    listening = true;
    micBtn.classList.add('listening');
    micBtn.setAttribute('aria-pressed', 'true');
    if (onStatus) onStatus(cur.code === 'ar-EG' ? 'جارٍ الاستماع… (عربي)' : 'Listening… (English)');

    instance.onresult = (ev) => {
      if (rec !== instance) return;
      const finals = [];
      const interims = [];
      for (let i = 0; i < ev.results.length; i++) {
        const res = ev.results[i];
        const txt = (res?.[0]?.transcript || '').trim();
        if (!txt) continue;
        if (res.isFinal) finals.push(txt);
        else interims.push(txt);
      }
      const transcript = [...finals, ...interims].join(' ').trim();
      if (input && transcript) {
        input.value = baseText ? baseText + ' ' + transcript : transcript;
        input.dispatchEvent(new Event('input', { bubbles: true }));
      }
    };

    instance.onerror = (ev) => {
      if (rec !== instance) return;
      const err = ev?.error || 'error';
      cleanupState();
      if (err === 'not-allowed' || err === 'service-not-allowed' || err === 'audio-capture') {
        if (input) input.focus();
        if (onStatus) onStatus(isIOS
          ? 'iOS blocked web mic — tap the mic on your keyboard.'
          : 'Allow microphone access in browser settings, or use keyboard mic.');
      } else if (err === 'no-speech') {
        if (onStatus) onStatus(cur.code === 'ar-EG' ? 'لم يتم التقاط صوت.' : 'No speech heard.');
      } else if (err !== 'aborted') {
        if (isIOS && input) input.focus();
        if (onStatus) onStatus('Voice error (' + err + ') — use keyboard mic.');
      }
    };

    instance.onend = () => {
      if (rec !== instance) return;
      cleanupState();
      if (onStatus && input?.value?.trim())
        onStatus(cur.code === 'ar-EG' ? 'جاهز للإرسال.' : 'Ready to send.');
      else if (onStatus) onStatus('');
    };

    try {
      instance.start();
    } catch (_) {
      cleanupState();
      if (input) input.focus();
      if (onStatus) onStatus('Could not start mic — tap the mic on your keyboard.');
    }
  };

  micBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    if (listening) {
      if (nativeId) { bridge.stopListening(nativeId); return; }
      const r = rec;
      if (r) {
        try { r.stop(); } catch (_) { stop(); }
        stopTimer = setTimeout(() => { if (rec === r) cleanupState(); }, 400);
      } else {
        cleanupState();
      }
    } else {
      start();
    }
  });

  wrap.append(langBtn, micBtn);
  return { el: wrap, stop };
}
