'use strict';
// PhoneBox interface translations for the Pet widget: its catalog text and option labels.
// Loads after locale-zz-night.js and uses its deep merge. See docs/DEVELOPMENT.md for the locale checks.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "es": {
    "catalog": {
      "Pet": "Mascota",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Una mascota viscosa que tiembla, parpadea y pone caras. Reacciona a tu toque, a las sesiones de IA, a la carga del ordenador, a GitHub CI y a la música.",
      "Eye colour": "Color de los ojos",
      "Mouth colour": "Color de la boca",
      "React to AI sessions": "Reaccionar a las sesiones de IA",
      "React to the computer's load (CPU, GPU, RAM)": "Reaccionar a la carga del ordenador (CPU, GPU, RAM)",
      "High CPU load (%)": "Carga de CPU alta (%)",
      "React to GitHub CI": "Reaccionar a GitHub CI",
      "React to AI quotas": "Reaccionar a las cuotas de IA",
      "React to sound playing (music, podcasts, videos)": "Reaccionar al audio que suena (música, pódcasts, vídeos)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Dormirse tras (minutos de calma: sin tocarla y sin nada a lo que reaccionar)"
    }
  }
}));
