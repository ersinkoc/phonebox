// PhoneBox interface translations for the Clipboard history widget. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files.
function pbClipboardMerge(prev, extra) {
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
window.PhoneBoxLocaleData = Object.assign(pbClipboardMerge(window.PhoneBoxLocaleData || {}, {
  "es": {
    "catalog": {
      "Clipboard history": "Historial del portapapeles",
      "The last 10 texts copied on the computer (Windows), kept in memory only; copies Windows marks as private are skipped. Tap one to copy it again. Nothing is recorded until you switch it on.": "Los últimos 10 textos copiados en el ordenador (Windows), guardados solo en memoria; se omiten las copias que Windows marca como privadas. Toca uno para volver a copiarlo. No se registra nada hasta que lo actives.",
      "Remember what is copied on the computer and show it on the phone, including passwords from apps that don't mark them private (in memory only, until you turn this off)": "Recordar lo que se copia en el ordenador y mostrarlo en el teléfono, incluidas las contraseñas de apps que no las marcan como privadas (solo en memoria, hasta que lo desactives)",
      "Also paste it into the window in front after a tap": "Pegarlo también en la ventana en primer plano tras tocarlo"
    },
    "panel": {
      "Clear": "Borrar",
      "Clipboard": "Portapapeles",
      "The computer refused it": "El ordenador lo rechazó",
      "The computer did not answer": "El ordenador no respondió",
      "Clipboard history works on Windows": "El historial del portapapeles funciona en Windows",
      "Turn on \"Remember what is copied\" in the widget's settings": "Activa «Recordar lo que se copia» en los ajustes del widget",
      "Copy some text on the computer": "Copia algún texto en el ordenador",
      "Pasted": "Pegado",
      "Copied on the computer": "Copiado en el ordenador"
    }
  }
}));
