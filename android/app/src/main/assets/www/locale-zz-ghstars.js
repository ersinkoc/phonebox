'use strict';
// PhoneBox interface translations for the GitHub stars widget. See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "w.ghstars.title": "GitHub stars",
      "w.ghstars.today": "{n} today",
      "w.ghstars.days": "{n} in {d} days",
      "w.ghstars.none": "List repositories (owner/name) in the widget's options",
      "w.ghstars.invalid": "Not a repository: use owner/name",
      "w.ghstars.notFound": "Not found, or not public",
      "w.ghstars.rateLimited": "GitHub's hourly limit is reached; it tries again later",
      "w.ghstars.network": "GitHub could not be reached",
      "w.ghstars.tooMany": "Over 8 repositories in all: not read",
      "w.ghstars.other": "GitHub did not answer as expected"
    }
  },
  "es": {
    "strings": {
      "w.ghstars.title": "Estrellas de GitHub",
      "w.ghstars.today": "{n} hoy",
      "w.ghstars.days": "{n} en {d} días",
      "w.ghstars.none": "Indica los repositorios (propietario/nombre) en las opciones del widget",
      "w.ghstars.invalid": "No es un repositorio: usa propietario/nombre",
      "w.ghstars.notFound": "No encontrado o no público",
      "w.ghstars.rateLimited": "Se alcanzó el límite por hora de GitHub; se volverá a intentar más tarde",
      "w.ghstars.network": "No se puede conectar con GitHub",
      "w.ghstars.tooMany": "Más de 8 repositorios en total: no se lee",
      "w.ghstars.other": "GitHub no respondió como se esperaba"
    },
    "catalog": {
      "GitHub stars": "Estrellas de GitHub",
      "The star counts of the public GitHub repositories you list, with the change since yesterday and over the last week.": "Las estrellas de los repositorios públicos de GitHub que indiques, con el cambio desde ayer y en la última semana.",
      "Repositories (owner/name, one per line; up to 8)": "Repositorios (propietario/nombre, uno por línea; hasta 8)",
      "Show the changes": "Mostrar los cambios"
    }
  }
}));
