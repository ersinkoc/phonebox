// PhoneBox interface translations for the "night" rule action. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files (check-release.py parses the literal below).
function pbNightMerge(prev, extra) {
  const next = { ...prev };
  for (const [lang, pack] of Object.entries(extra)) {
    const old = next[lang] || {};
    next[lang] = {
      ...old,
      ...(pack.strings && { strings: { ...old.strings, ...pack.strings } }),
      ...(pack.catalog && { catalog: { ...old.catalog, ...pack.catalog } }),
      ...(pack.panel && { panel: { ...old.panel, ...pack.panel } })
    };
  }
  return next;
}
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.r.onlyWhileNight": "Only while it lasts (then the night screen turns off)"
    }
  },
  "es": {
    "strings": {
      "s.r.onlyWhileNight": "Solo mientras dure (después se apaga la pantalla nocturna)"
    },
    "catalog": {
      "show the night screen": "Mostrar la pantalla nocturna",
      "🌑 Away → night screen": "🌑 Ausente → pantalla nocturna"
    }
  }
}));
