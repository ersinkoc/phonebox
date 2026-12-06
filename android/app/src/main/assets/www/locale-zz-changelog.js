// PhoneBox interface translations for the release notes dialog in Settings › Updates (#1090). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.updates.changelog": "See changelog",
      "s.upd.changelogTitle": "What's new",
      "s.upd.changelogLoading": "Loading the release notes…",
      "s.upd.changelogFailed": "Couldn't load the release notes.",
      "s.upd.changelogNone": "No newer releases.",
      "s.upd.changelogOlder": "Older releases are on GitHub"
    }
  },
  "es": {
    "strings": {
      "s.updates.changelog": "Ver novedades",
      "s.upd.changelogTitle": "Novedades",
      "s.upd.changelogLoading": "Cargando las notas de la versión…",
      "s.upd.changelogFailed": "No se pudieron cargar las notas de la versión.",
      "s.upd.changelogNone": "No hay versiones más recientes.",
      "s.upd.changelogOlder": "Las versiones anteriores están en GitHub"
    }
  }
}));
