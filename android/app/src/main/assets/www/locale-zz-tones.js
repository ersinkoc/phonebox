// PhoneBox interface translations for the choice of tone of each sound (#1210). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge, for the same reason (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.display.tone": "Tone",
      "s.display.tone.beeps": "Two beeps",
      "s.display.tone.rising": "Rising",
      "s.display.tone.falling": "Falling",
      "s.display.tone.dingdong": "Ding-dong",
      "s.display.tone.bell": "Soft bell",
      "s.display.tone.play": "Play"
    }
  },
  "es": {
    "strings": {
      "s.display.tone": "Tono",
      "s.display.tone.beeps": "Dos pitidos",
      "s.display.tone.rising": "Ascendente",
      "s.display.tone.falling": "Descendente",
      "s.display.tone.dingdong": "Ding-dong",
      "s.display.tone.bell": "Campana suave",
      "s.display.tone.play": "Reproducir"
    }
  }
}));
