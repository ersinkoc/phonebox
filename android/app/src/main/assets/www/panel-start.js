// Load the packaged dictionaries before the first layout, including when the agent is offline.
(() => {
  const tables = { STRINGS: {}, CATALOG: {}, PANEL: {} };
  const i18n = window.PhoneBoxI18nCore.create(tables);
  const loading = new Map();
  window.PhoneBoxPanelLocale = (code, strings, catalog, panel) => {
    tables.STRINGS[code] = strings;
    tables.CATALOG[code] = catalog;
    tables.PANEL[code] = panel;
  };

  function load(code) {
    if (tables.STRINGS[code]) return;
    if (loading.has(code)) return loading.get(code);
    const pending = new Promise((resolve) => {
      const script = document.createElement('script');
      script.src = 'panel-locales/' + code + '.js';
      script.onload = script.onerror = () => {
        loading.delete(code);
        script.remove();
        resolve();
      };
      document.head.appendChild(script);
    });
    loading.set(code, pending);
    return pending;
  }

  const hasLanguage = (pref) => !!tables.STRINGS.en && !!tables.STRINGS[i18n.resolveLang(pref)];
  const loadLanguage = (pref) => Promise.all([load('en'), load(i18n.resolveLang(pref))]);
  window.PhoneBoxI18n = Object.freeze({ ...i18n, hasLanguage, loadLanguage });

  let pref;
  try {
    const preview = new URLSearchParams(location.search).has('preview') && window.parent !== window;
    pref = preview ? localStorage.getItem('pb-lang') : JSON.parse(localStorage.getItem('cfg'))?.display?.language;
  } catch (_) {}
  loadLanguage(pref).then(() => {
    i18n.setLang(pref);
    const script = document.createElement('script');
    script.type = 'module';
    script.src = 'main.js';
    document.body.appendChild(script);
  });
})();
