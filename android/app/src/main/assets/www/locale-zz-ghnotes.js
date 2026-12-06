// PhoneBox interface translations for the GitHub widget's notification list. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files.
function pbGhNotesMerge(prev, extra) {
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
window.PhoneBoxLocaleData = Object.assign(pbGhNotesMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "w.gh.notifications": "Notifications",
      "w.gh.reason.assign": "assigned",
      "w.gh.reason.author": "author",
      "w.gh.reason.comment": "comment",
      "w.gh.reason.ci": "CI",
      "w.gh.reason.invitation": "invitation",
      "w.gh.reason.manual": "subscribed",
      "w.gh.reason.mention": "mention",
      "w.gh.reason.teamMention": "team mention",
      "w.gh.reason.review": "review requested",
      "w.gh.reason.approval": "approval requested",
      "w.gh.reason.security": "security alert",
      "w.gh.reason.stateChange": "state change",
      "w.gh.reason.subscribed": "watching"
    }
  },
  "es": {
    "strings": {
      "w.gh.notifications": "Notificaciones",
      "w.gh.reason.assign": "asignado",
      "w.gh.reason.author": "autor",
      "w.gh.reason.comment": "comentario",
      "w.gh.reason.ci": "CI",
      "w.gh.reason.invitation": "invitación",
      "w.gh.reason.manual": "suscrito",
      "w.gh.reason.mention": "mención",
      "w.gh.reason.teamMention": "mención al equipo",
      "w.gh.reason.review": "revisión solicitada",
      "w.gh.reason.approval": "aprobación solicitada",
      "w.gh.reason.security": "alerta de seguridad",
      "w.gh.reason.stateChange": "cambio de estado",
      "w.gh.reason.subscribed": "siguiendo"
    },
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Mostrar las notificaciones sin leer (sus títulos, también de repositorios privados)"
    }
  }
}));
