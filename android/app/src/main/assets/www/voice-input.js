/* Arabic & English speech-to-text controls for PhoneBox prompt and approval inputs. */
const LANG_KEY = 'pb_voice_lang';
const LANGS = [
  { code: 'en-US', label: 'EN', title: 'English voice input' },
  { code: 'ar-EG', label: 'عربي', title: 'Arabic voice input' },
];

export function createVoiceControls(input, onStatus) {
  if (input) input.setAttribute('dir', 'auto');
  const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
  let langIdx = localStorage.getItem(LANG_KEY) === 'ar-EG' ? 1 : 0;
  let rec = null;
  let listening = false;
  let baseText = '';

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
    const cur = LANGS[langIdx];
    langBtn.textContent = cur.label;
    langBtn.title = cur.title;
    langBtn.setAttribute('aria-label', cur.title);
    try { localStorage.setItem(LANG_KEY, cur.code); } catch (_) {}
  };
  syncLang();

  const stop = () => {
    listening = false;
    micBtn.classList.remove('listening');
    micBtn.setAttribute('aria-pressed', 'false');
    if (rec) {
      const r = rec;
      rec = null;
      try { r.stop(); } catch (_) {}
    }
  };

  langBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    const wasListening = listening;
    if (wasListening) stop();
    langIdx = (langIdx + 1) % LANGS.length;
    syncLang();
    if (onStatus) onStatus(LANGS[langIdx].code === 'ar-EG' ? 'Voice: العربية' : 'Voice: English');
    if (wasListening) start();
  });

  const start = () => {
    if (!SR) {
      if (onStatus) onStatus('Browser speech recognition unavailable — use keyboard mic.');
      if (input) input.focus();
      return;
    }
    stop();
    const cur = LANGS[langIdx];
    baseText = (input?.value || '').trim();
    const instance = new SR();
    instance.lang = cur.code;
    instance.interimResults = true;
    instance.continuous = false;
    instance.maxAlternatives = 1;
    rec = instance;
    listening = true;
    micBtn.classList.add('listening');
    micBtn.setAttribute('aria-pressed', 'true');
    if (onStatus) onStatus(cur.code === 'ar-EG' ? 'جارٍ الاستماع… (عربي)' : 'Listening… (English)');

    instance.onresult = (ev) => {
      if (rec !== instance) return;
      let transcript = '';
      for (let i = 0; i < ev.results.length; i++) {
        transcript += ev.results[i][0]?.transcript || '';
      }
      transcript = transcript.trim();
      if (input && transcript) {
        input.value = baseText ? baseText + ' ' + transcript : transcript;
        input.dispatchEvent(new Event('input', { bubbles: true }));
      }
    };

    instance.onerror = (ev) => {
      if (rec !== instance) return;
      const err = ev?.error || 'error';
      stop();
      if (onStatus) {
        if (err === 'not-allowed' || err === 'service-not-allowed')
          onStatus('Allow microphone access in Safari/Settings, or use keyboard mic.');
        else if (err === 'no-speech')
          onStatus(cur.code === 'ar-EG' ? 'لم يتم التقاط صوت.' : 'No speech heard.');
        else
          onStatus('Voice error: ' + err);
      }
    };

    instance.onend = () => {
      if (rec !== instance) return;
      stop();
      if (onStatus && input?.value?.trim())
        onStatus(cur.code === 'ar-EG' ? 'جاهز للإرسال.' : 'Ready to send.');
    };

    try {
      instance.start();
    } catch (_) {
      stop();
      if (onStatus) onStatus('Could not start mic. Try again or use keyboard mic.');
    }
  };

  micBtn.addEventListener('click', (e) => {
    e.stopPropagation();
    if (listening) {
      stop();
      if (onStatus) onStatus('');
    } else {
      start();
    }
  });

  wrap.append(langBtn, micBtn);
  return { el: wrap, stop };
}
