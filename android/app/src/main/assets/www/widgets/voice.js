import { API, PANEL_HEADERS, h, t, toast } from '../main.js';
import { W } from '../registry.js';
import { bindSpeech } from './dictate.js';

// ---------------------------------------------------------------- voice macros
// Separate widget reusing Dictation's speech bridge to trigger configured VoiceMacros
// limited to the shortcut IDs allowed by this widget's settings (no LLM, no free-text matching).

const MAX_CHARS = 1000;

W.voice = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    let overlay = null;
    const closeOverlay = () => { if (overlay) { overlay.remove(); overlay = null; } };

    const speech = bindSpeech(box, {
      o, page,
      tapKey: 'w.voice.tap',
      controlOffKey: 'w.voice.controlOff',
      onText: (text) => send(text, false),
    });

    function askConfirm(text, label) {
      closeOverlay();
      const ov = h('div', 'dc-confirm');
      ov.style.cssText = 'position:fixed;inset:0;z-index:120;background:rgba(0,0,0,.72);backdrop-filter:blur(6px);display:grid;place-items:center;padding:16px;';
      const card = h('div', '');
      card.style.cssText = 'width:100%;max-width:280px;background:var(--card,#14161c);border:1px solid var(--line,rgba(255,255,255,.15));border-radius:18px;padding:16px;display:flex;flex-direction:column;gap:10px;';
      const title = h('div', '', t('w.voice.confirm').replace('{label}', label));
      title.style.cssText = 'font-size:15px;font-weight:700;color:var(--text,#fff);';
      const bYes = h('button', 'btn', t('panel.confirm'));
      bYes.style.cssText = 'padding:10px;border-radius:10px;background:var(--accent,#3b82f6);color:#fff;font-weight:600;border:0;cursor:pointer;';
      const bNo = h('button', 'btn', t('s.cancel'));
      bNo.style.cssText = 'padding:10px;border-radius:10px;background:transparent;color:var(--muted,#94a3b8);font-weight:600;border:1px solid var(--line,rgba(255,255,255,.15));cursor:pointer;';
      bYes.onclick = async () => { closeOverlay(); await send(text, true); };
      bNo.onclick = () => { closeOverlay(); speech.say('w.voice.tap'); };
      ov.onclick = (ev) => { if (ev.target === ov) { closeOverlay(); speech.say('w.voice.tap'); } };
      card.append(title, bYes, bNo);
      ov.append(card);
      document.body.append(ov);
      overlay = ov;
    }

    async function send(text, confirmed = false) {
      if (o.control !== true) { speech.say('w.voice.controlOff'); return; }
      const query = encodeURIComponent(text);
      if (text.length > MAX_CHARS || query.length > 12_000) { speech.say('w.dictate.tooLong'); return; }
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 15_000);
      try {
        const conf = confirmed ? '&confirmed=true' : '';
        const r = await fetch(`${API}/voice?${wq}&text=${query}${conf}`, {
          method: 'POST', cache: 'no-store', signal: ctl.signal, headers: PANEL_HEADERS,
        });
        if (!r.ok) {
          let error = 'HTTP ' + r.status;
          try { error = (await r.json()).error || error; } catch (_) {}
          throw new Error(error);
        }
        const body = await r.json();
        if (!speech.isAlive()) return;
        if (body?.confirmRequired) {
          askConfirm(text, body.label || text);
          return;
        }
        speech.note.textContent = body?.label ? t('w.voice.ran').replace('{label}', body.label) : t('w.voice.tap');
      } catch (e) {
        if (speech.isAlive()) { speech.say(''); toast(e?.message || t('w.offline'), 'err'); }
      } finally { clearTimeout(timer); }
    }

    return {
      update: speech.update,
      destroy() {
        closeOverlay();
        speech.destroy();
      },
    };
  },
};
