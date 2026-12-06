// PhoneBox interface translations for the app's own update over the paired link (#1274). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge, for the same reason (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "status.updateTap": "⬆ {version}: tap to update",
      "appUpdate.downloading": "⬆ Getting the update from the computer…",
      "appUpdate.permission": "Allow PhoneBox to install apps, then tap the update again",
      "appUpdate.none": "The computer has no newer app to send",
      "appUpdate.failed": "The app update failed. Try again, or plug in USB to update",
      "appUpdate.confirm": "⬆ Confirm the install on the screen",
      "appUpdate.pinned": "Unpin the panel to update: Android hides the install screens while it is pinned",
      "appUpdate.preparing": "The computer is still preparing the update. Tap again in a minute"
    }
  },
  "es": {
    "strings": {
      "status.updateTap": "⬆ {version}: toca para actualizar",
      "appUpdate.downloading": "⬆ Obteniendo la actualización del ordenador…",
      "appUpdate.permission": "Permite que PhoneBox instale aplicaciones y vuelve a tocar la actualización",
      "appUpdate.none": "El ordenador no tiene una app más reciente que enviar",
      "appUpdate.failed": "No se pudo actualizar la app. Inténtalo de nuevo o conecta el USB para actualizar",
      "appUpdate.confirm": "⬆ Confirma la instalación en la pantalla",
      "appUpdate.pinned": "Desfija el panel para actualizar: Android oculta las pantallas de instalación mientras está fijado",
      "appUpdate.preparing": "El ordenador aún está preparando la actualización. Vuelve a tocar en un minuto"
    }
  }
}));
