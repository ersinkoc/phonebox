// Shared language resolution and translation for the panel and settings editor.
(() => {
  'use strict';

  const LANGUAGES = Object.freeze([
    { code: 'en', name: 'English', nativeName: 'English', locale: 'en-GB' },
    { code: 'tr', name: 'Turkish', nativeName: 'Türkçe', locale: 'tr-TR' },
    { code: 'de', name: 'German', nativeName: 'Deutsch', locale: 'de-DE' },
    { code: 'fr', name: 'French', nativeName: 'Français', locale: 'fr-FR' },
    { code: 'es', name: 'Spanish', nativeName: 'Español', locale: 'es-ES' },
    { code: 'it', name: 'Italian', nativeName: 'Italiano', locale: 'it-IT' },
    { code: 'pt', name: 'Portuguese', nativeName: 'Português', locale: 'pt-PT' },
    { code: 'pt-BR', name: 'Portuguese (Brazil)', nativeName: 'Português (Brasil)', locale: 'pt-BR' },
    { code: 'ro', name: 'Romanian', nativeName: 'Română', locale: 'ro-RO' },
    { code: 'nl', name: 'Dutch', nativeName: 'Nederlands', locale: 'nl-NL' },
    { code: 'pl', name: 'Polish', nativeName: 'Polski', locale: 'pl-PL' },
    { code: 'ru', name: 'Russian', nativeName: 'Русский', locale: 'ru-RU' },
    { code: 'el', name: 'Greek', nativeName: 'Ελληνικά', locale: 'el-GR' },
    { code: 'vi', name: 'Vietnamese', nativeName: 'Tiếng Việt', locale: 'vi-VN' },
    { code: 'zh', name: 'Chinese', nativeName: '中文 (简体)', locale: 'zh-CN' },
    { code: 'ja', name: 'Japanese', nativeName: '日本語', locale: 'ja-JP' },
    { code: 'ko', name: 'Korean', nativeName: '한국어', locale: 'ko-KR' },
    { code: 'id', name: 'Indonesian', nativeName: 'Bahasa Indonesia', locale: 'id-ID' },
    { code: 'th', name: 'Thai', nativeName: 'ไทย', locale: 'th-TH' },
    { code: 'uk', name: 'Ukrainian', nativeName: 'Українська', locale: 'uk-UA' },
    { code: 'hi', name: 'Hindi', nativeName: 'हिन्दी', locale: 'hi-IN' },
    { code: 'cs', name: 'Czech', nativeName: 'Čeština', locale: 'cs-CZ' },
    { code: 'ar', name: 'Arabic', nativeName: 'العربية', locale: 'ar', dir: 'rtl' },
    { code: 'zh-Hant', name: 'Traditional Chinese', nativeName: '中文（繁體）', locale: 'zh-TW' },
  ]);

  const BY_CODE = new Map(LANGUAGES.map((l) => [l.code, l]));
  const BY_CODE_LOWER = new Map(LANGUAGES.map((l) => [l.code.toLowerCase(), l.code]));

  function create({ STRINGS, CATALOG, PANEL }) {
    let pref = 'auto';
    let active = 'en';

    try {
      const saved = localStorage.getItem('pb-lang');
      if (saved) pref = saved;
    } catch (_) {}

    function resolveLang(p) {
      const explicit = typeof p === 'string' && BY_CODE_LOWER.get(p.toLowerCase());
      if (explicit) return explicit;
      const navs = Array.isArray(navigator.languages) && navigator.languages.length
        ? navigator.languages
        : [navigator.language || 'en'];
      // The APK can have its own system language on Android 13+, independent of WebView's defaults.
      const native = Array.isArray(window.__phoneboxLanguages) ? window.__phoneboxLanguages : [];
      for (const raw of [...native, ...navs]) {
        if (!raw) continue;
        const lower = String(raw).toLowerCase().replace(/_/g, '-');
        // Check the full tag first: a hyphenated code like pt-BR has its own entry distinct from the
        // base-stripped pt (Portugal), so stripping to the base first would always match the wrong one.
        const exact = BY_CODE_LOWER.get(lower);
        if (exact) return exact;
        if (/^zh-(?:hant|tw|hk|mo)(?:-|$)/.test(lower)) return 'zh-Hant';
        const base = lower.split('-')[0];
        if (base === 'in') return 'id'; // Android's legacy Indonesian language code
        const match = BY_CODE_LOWER.get(base);
        if (match) return match;
      }
      return 'en';
    }

    function applyLanguageAttributes() {
      if (typeof document === 'undefined') return;
      document.documentElement.lang = active === 'zh' ? 'zh-Hans' : active;
      document.documentElement.dir = BY_CODE.get(active).dir || 'ltr';
    }

    function setLang(nextPref) {
      pref = (typeof nextPref === 'string' && BY_CODE_LOWER.get(nextPref.toLowerCase())) || 'auto';
      const prev = active;
      active = resolveLang(pref);
      if (!STRINGS[active]) active = 'en';
      try { localStorage.setItem('pb-lang', pref); } catch (_) {}
      applyLanguageAttributes();
      return active !== prev;
    }

    function getLang() { return active; }
    function getPref() { return pref; }
    function getLocale() { return BY_CODE.get(active).locale; }

    function t(key, vars) {
      const dict = STRINGS[active] || STRINGS.en || {};
      let s = dict[key];
      if (s === undefined) s = STRINGS.en && STRINGS.en[key];
      if (s === undefined) return key;
      if (vars) {
        for (const [k, v] of Object.entries(vars)) {
          const text = v == null ? '' : String(v);
          s = s.split(`{${k}}`).join(text && BY_CODE.get(active).dir === 'rtl' ? '\u2068' + text + '\u2069' : text);
        }
      }
      return s;
    }

    /** Translate a catalog string (a widget or template name, description, option label or choice) by its
     *  English text. The catalog itself has no keys; anything missing stays English. */
    function tc(text) {
      if (!text) return text;
      const dict = CATALOG[active];
      // own entries only: text such as "constructor" must not pick up Object's inherited members
      if (!dict || !Object.prototype.hasOwnProperty.call(dict, text)) return text;
      return dict[text];
    }

    /** Translate a panel literal by its English text (see PANEL); anything missing stays English. */
    function tp(text) {
      if (!text) return text;
      const dict = PANEL[active];
      // own entries only: text such as "constructor" must not pick up Object's inherited members
      if (!dict || !Object.prototype.hasOwnProperty.call(dict, text)) return text;
      return dict[text];
    }

    function applyDom(root = document) {
      if (!root) return;
      for (const el of root.querySelectorAll('[data-i18n]')) {
        el.textContent = t(el.dataset.i18n);
      }
      // A paragraph that carries inline <b>, <i>, <code> or a <span id> cannot use data-i18n: textContent would drop the
      // markup. Those elements are marked data-i18n-html and their translation is the original markup (with the English
      // replaced), so the installed copy is written as HTML. The source is a static file in this bundle, not input.
      for (const el of root.querySelectorAll('[data-i18n-html]')) {
        const html = t(el.dataset.i18nHtml);
        if (html !== el.dataset.i18nHtml) el.innerHTML = html;
      }
      for (const el of root.querySelectorAll('[data-i18n-placeholder]')) {
        el.placeholder = t(el.dataset.i18nPlaceholder);
      }
      for (const el of root.querySelectorAll('[data-i18n-title]')) {
        el.title = t(el.dataset.i18nTitle);
      }
      for (const el of root.querySelectorAll('[data-i18n-aria]')) {
        el.setAttribute('aria-label', t(el.dataset.i18nAria));
      }
    }

    function populateSelect(sel, includeAuto = true) {
      if (!sel) return;
      const prev = sel.value;
      sel.replaceChildren();
      if (includeAuto) {
        const opt = document.createElement('option');
        opt.value = 'auto';
        opt.textContent = t('lang.auto');
        sel.appendChild(opt);
      }
      for (const lang of LANGUAGES) {
        const opt = document.createElement('option');
        opt.value = lang.code;
        opt.textContent = lang.nativeName;
        opt.lang = lang.code === 'zh' ? 'zh-Hans' : lang.code;
        opt.dir = lang.dir || 'ltr';
        sel.appendChild(opt);
      }
      if (prev && [...sel.options].some((o) => o.value === prev)) sel.value = prev;
    }

    active = resolveLang(pref);
    applyLanguageAttributes();

    return Object.freeze({
      LANGUAGES,
      STRINGS,
      CATALOG,
      PANEL,
      resolveLang,
      setLang,
      getLang,
      getPref,
      getLocale,
      t,
      tc,
      tp,
      applyDom,
      populateSelect,
    });
  }

  window.PhoneBoxI18nCore = Object.freeze({ LANGUAGES, create });
})();
