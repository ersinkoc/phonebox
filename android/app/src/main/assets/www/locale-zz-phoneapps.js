// PhoneBox interface translations for the Apps (this device) widget (#1201). See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries.
function pbPhoneAppsMerge(prev, extra) {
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
window.PhoneBoxLocaleData = Object.assign(pbPhoneAppsMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "phoneapps.needsApp": "Open this page in the PhoneBox app to see the device's apps",
      "phoneapps.updateApp": "Update the PhoneBox app on this device to see its apps"
    }
  },
  "es": {
    "strings": {
      "phoneapps.needsApp": "Abre esta página en la app PhoneBox para ver las aplicaciones del dispositivo",
      "phoneapps.updateApp": "Actualiza la app PhoneBox en este dispositivo para ver sus aplicaciones"
    },
    "catalog": {
      "Apps (this device)": "Aplicaciones (este dispositivo)",
      "Launchable apps on this device, with search; tap one to open it. The list and icons come from the device and stay on it.": "Las aplicaciones que se pueden abrir en este dispositivo, con búsqueda; toca una para abrirla. La lista y los iconos vienen del dispositivo y se quedan en él.",
      "Apps": "Aplicaciones",
      "Launchable apps on this device, tap to open. A good first page when the panel is the home screen.": "Las aplicaciones de este dispositivo, toca para abrir. Una buena primera página cuando el panel es la pantalla de inicio."
    }
  }
}));
