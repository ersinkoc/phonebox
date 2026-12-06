// PhoneBox interface translations for the night screen's flashlight (#369). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge, for the same reason (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.night.torch": "Flashlight on the night screen",
      "s.night.torch.off": "Off",
      "s.night.torch.flash": "Phone flash (white screen if it has none)",
      "s.night.torch.screen": "White screen",
      "s.night.torchMin": "Turn it off after (minutes)",
      "panel.torch": "Flashlight",
      "panel.torchOff": "Tap to turn off the flashlight"
    }
  },
  "es": {
    "strings": {
      "s.night.torch": "Linterna en la pantalla nocturna",
      "s.night.torch.off": "Desactivada",
      "s.night.torch.flash": "Flash del teléfono (pantalla blanca si no tiene)",
      "s.night.torch.screen": "Pantalla blanca",
      "s.night.torchMin": "Apagarla tras (minutos)",
      "panel.torch": "Linterna",
      "panel.torchOff": "Toca para apagar la linterna"
    }
  }
}));
