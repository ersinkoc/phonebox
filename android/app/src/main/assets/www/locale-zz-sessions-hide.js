'use strict';
// PhoneBox interface translations for the AI sessions widget's hidden-tools option: the option's label,
// and the names of the tools the tick list offers that no other catalog entry carries yet (product
// names, kept as they are in every language).
// Loads after locale-zz-night.js and uses its deep merge.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {"catalog": {"Hidden tools": "Hidden tools", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "tr": {"catalog": {"Hidden tools": "Gizli araçlar", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "de": {"catalog": {"Hidden tools": "Ausgeblendete Tools", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "fr": {"catalog": {"Hidden tools": "Outils masqués", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "es": {"catalog": {"Hidden tools": "Herramientas ocultas", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "it": {"catalog": {"Hidden tools": "Strumenti nascosti", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "pt": {"catalog": {"Hidden tools": "Ferramentas ocultas", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "pt-BR": {"catalog": {"Hidden tools": "Ferramentas ocultas", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "ro": {"catalog": {"Hidden tools": "Unelte ascunse", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "nl": {"catalog": {"Hidden tools": "Verborgen tools", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "pl": {"catalog": {"Hidden tools": "Ukryte narzędzia", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "ru": {"catalog": {"Hidden tools": "Скрытые инструменты", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "el": {"catalog": {"Hidden tools": "Κρυμμένα εργαλεία", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "vi": {"catalog": {"Hidden tools": "Công cụ ẩn", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "zh": {"catalog": {"Hidden tools": "隐藏的工具", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "ja": {"catalog": {"Hidden tools": "非表示のツール", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "ko": {"catalog": {"Hidden tools": "숨길 도구", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "id": {"catalog": {"Hidden tools": "Alat tersembunyi", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "th": {"catalog": {"Hidden tools": "เครื่องมือซ่อน", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "uk": {"catalog": {"Hidden tools": "Приховані інструменти", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "hi": {"catalog": {"Hidden tools": "छिपे टूल", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "cs": {"catalog": {"Hidden tools": "Skryté nástroje", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "ar": {"catalog": {"Hidden tools": "أدوات مخفية", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "fa": {"catalog": {"Hidden tools": "ابزارهای پنهان", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}},
  "zh-Hant": {"catalog": {"Hidden tools": "隱藏的工具", "WorkBuddy": "WorkBuddy", "Pi": "Pi", "Zcode": "Zcode", "MiniMax Code": "MiniMax Code", "Gentle Shell": "Gentle Shell", "DSH": "DSH"}}
}));
