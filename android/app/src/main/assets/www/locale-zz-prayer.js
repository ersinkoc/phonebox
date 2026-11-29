// PhoneBox interface translations for the offline Prayer times widget. See docs/DEVELOPMENT.md for locale checks.
// Merged deeply into the other packs (check-release.py parses the JSON literal below).
function pbPrayerMerge(prev, extra) {
  const next = { ...prev };
  for (const [lang, pack] of Object.entries(extra)) {
    const old = next[lang] || {};
    next[lang] = {
      ...old,
      ...(pack.strings && { strings: { ...old.strings, ...pack.strings } }),
      ...(pack.catalog && { catalog: { ...old.catalog, ...pack.catalog } }),
      ...(pack.panel && { panel: { ...old.panel, ...pack.panel } }),
    };
  }
  return next;
}
window.PhoneBoxLocaleData = Object.assign(pbPrayerMerge(window.PhoneBoxLocaleData || {}, {
  "tr": {
    "panel": {
      "Prayer times": "Namaz vakitleri",
      "Fajr": "İmsak",
      "Sunrise": "Güneş",
      "Dhuhr": "Öğle",
      "Asr": "İkindi",
      "Maghrib": "Akşam",
      "Isha": "Yatsı",
      "Set a location in Weather or widget options": "Hava durumu veya araç ayarlarında bir konum belirleyin"
    },
    "catalog": {
      "Prayer times": "Namaz vakitleri",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Sonraki vakte canlı geri sayımla çevrimdışı hesaplanan günlük namaz vakitleri.",
      "Calculation method": "Hesaplama yöntemi",
      "Muslim World League": "Dünya İslam Birliği (MWL)",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Mısır Genel Kurumu",
      "Umm al-Qura": "Ümmü'l-Kura",
      "Diyanet (approximate)": "Diyanet (yaklaşık)",
      "Karachi": "Karaçi",
      "Asr method": "İkindi yöntemi",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standart (Şafii / Maliki / Hanbeli)",
      "Hanafi": "Hanefi",
      "High-latitude rule": "Yüksek enlem kuralı",
      "Angle-based": "Açı tabanlı",
      "Middle of the night": "Gece yarısı",
      "Show Sunrise": "Güneş vaktini göster",
      "Latitude override (blank = Weather location)": "Enlem geçersiz kılma (boş = Hava durumu konumu)",
      "Longitude override (blank = Weather location)": "Boylam geçersiz kılma (boş = Hava durumu konumu)"
    }
  },
  "de": {
    "panel": {
      "Prayer times": "Gebetszeiten",
      "Fajr": "Fadschr",
      "Sunrise": "Sonnenaufgang",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Ischa",
      "Set a location in Weather or widget options": "Ort in den Wetter- oder Widget-Optionen festlegen"
    },
    "catalog": {
      "Prayer times": "Gebetszeiten",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Tägliche islamische Gebetszeiten, offline berechnet mit Live-Countdown zum nächsten Gebet.",
      "Calculation method": "Berechnungsmethode",
      "Muslim World League": "Islamische Weltliga (MWL)",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Ägyptische Generalbehörde",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (näherungsweise)",
      "Karachi": "Karatschi",
      "Asr method": "Asr-Methode",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standard (Schafiitisch / Malikitisch / Hanbalitisch)",
      "Hanafi": "Hanafitisch",
      "High-latitude rule": "Regel für hohe Breitengrade",
      "Angle-based": "Winkelbasiert",
      "Middle of the night": "Mitte der Nacht",
      "Show Sunrise": "Sonnenaufgang anzeigen",
      "Latitude override (blank = Weather location)": "Breitengrad überschreiben (leer = Wetter-Ort)",
      "Longitude override (blank = Weather location)": "Längengrad überschreiben (leer = Wetter-Ort)"
    }
  },
  "fr": {
    "panel": {
      "Prayer times": "Horaires de prière",
      "Fajr": "Fajr",
      "Sunrise": "Lever du soleil",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Définissez un lieu dans Météo ou les options du widget"
    },
    "catalog": {
      "Prayer times": "Horaires de prière",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Horaires quotidiens de prière calculés hors ligne avec compte à rebours en direct.",
      "Calculation method": "Méthode de calcul",
      "Muslim World League": "Ligue islamique mondiale",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autorité générale égyptienne",
      "Umm al-Qura": "Oumm al-Qoura",
      "Diyanet (approximate)": "Diyanet (approximatif)",
      "Karachi": "Karachi",
      "Asr method": "Méthode pour l'Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standard (Chaféite / Malikite / Hanbalite)",
      "Hanafi": "Hanafite",
      "High-latitude rule": "Règle pour hautes latitudes",
      "Angle-based": "Basée sur l'angle",
      "Middle of the night": "Milieu de la nuit",
      "Show Sunrise": "Afficher le lever du soleil",
      "Latitude override (blank = Weather location)": "Latitude personnalisée (vide = lieu Météo)",
      "Longitude override (blank = Weather location)": "Longitude personnalisée (vide = lieu Météo)"
    }
  },
  "es": {
    "panel": {
      "Prayer times": "Horarios de oración",
      "Fajr": "Fajr",
      "Sunrise": "Amanecer",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Establece una ubicación en Clima o en las opciones del widget"
    },
    "catalog": {
      "Prayer times": "Horarios de oración",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Horarios diarios de oración islámica calculados sin conexión con cuenta regresiva en vivo.",
      "Calculation method": "Método de cálculo",
      "Muslim World League": "Liga Mundial Musulmana",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autoridad General Egipcia",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (aproximado)",
      "Karachi": "Karachi",
      "Asr method": "Método de Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Estándar (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regla de altas latitudes",
      "Angle-based": "Basada en ángulo",
      "Middle of the night": "Mitad de la noche",
      "Show Sunrise": "Mostrar amanecer",
      "Latitude override (blank = Weather location)": "Latitud personalizada (vacío = ubicación de Clima)",
      "Longitude override (blank = Weather location)": "Longitud personalizada (vacío = ubicación de Clima)"
    }
  },
  "it": {
    "panel": {
      "Prayer times": "Orari di preghiera",
      "Fajr": "Fajr",
      "Sunrise": "Alba",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Imposta una località in Meteo o nelle opzioni del widget"
    },
    "catalog": {
      "Prayer times": "Orari di preghiera",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Orari quotidiani di preghiera islamica calcolati offline con conto alla rovescia dal vivo.",
      "Calculation method": "Metodo di calcolo",
      "Muslim World League": "Lega Musulmana Mondiale",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autorità Generale Egiziana",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (approssimativo)",
      "Karachi": "Karachi",
      "Asr method": "Metodo Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standard (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regola alte latitudini",
      "Angle-based": "Basata sull'angolo",
      "Middle of the night": "Metà della notte",
      "Show Sunrise": "Mostra alba",
      "Latitude override (blank = Weather location)": "Latitudine personalizzata (vuoto = località Meteo)",
      "Longitude override (blank = Weather location)": "Longitudine personalizzata (vuoto = località Meteo)"
    }
  },
  "pt": {
    "panel": {
      "Prayer times": "Horários de oração",
      "Fajr": "Fajr",
      "Sunrise": "Nascer do sol",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Defina um local em Meteorologia ou nas opções do widget"
    },
    "catalog": {
      "Prayer times": "Horários de oração",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Horários diários de oração islâmica calculados offline com contagem decrescente em direto.",
      "Calculation method": "Método de cálculo",
      "Muslim World League": "Liga Muçulmana Mundial",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autoridade Geral Egípcia",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (aproximado)",
      "Karachi": "Carachi",
      "Asr method": "Método de Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Padrão (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regra de altas latitudes",
      "Angle-based": "Baseada em ângulo",
      "Middle of the night": "Meio da noite",
      "Show Sunrise": "Mostrar nascer do sol",
      "Latitude override (blank = Weather location)": "Latitude personalizada (vazio = local de Meteorologia)",
      "Longitude override (blank = Weather location)": "Longitude personalizada (vazio = local de Meteorologia)"
    }
  },
  "pt-BR": {
    "panel": {
      "Prayer times": "Horários de oração",
      "Fajr": "Fajr",
      "Sunrise": "Nascer do sol",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Defina um local em Clima ou nas opções do widget"
    },
    "catalog": {
      "Prayer times": "Horários de oração",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Horários diários de oração islâmica calculados offline com contagem regressiva ao vivo.",
      "Calculation method": "Método de cálculo",
      "Muslim World League": "Liga Muçulmana Mundial",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autoridade Geral Egípcia",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (aproximado)",
      "Karachi": "Carachi",
      "Asr method": "Método de Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Padrão (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regra de altas latitudes",
      "Angle-based": "Baseada em ângulo",
      "Middle of the night": "Meio da noite",
      "Show Sunrise": "Mostrar nascer do sol",
      "Latitude override (blank = Weather location)": "Latitude personalizada (vazio = local do Clima)",
      "Longitude override (blank = Weather location)": "Longitude personalizada (vazio = local do Clima)"
    }
  },
  "ro": {
    "panel": {
      "Prayer times": "Ore de rugăciune",
      "Fajr": "Fajr",
      "Sunrise": "Răsărit",
      "Dhuhr": "Dhuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isha",
      "Set a location in Weather or widget options": "Setați o locație în Vreme sau în opțiunile widgetului"
    },
    "catalog": {
      "Prayer times": "Ore de rugăciune",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Orele zilnice de rugăciune islamică calculate offline, cu numărătoare inversă în direct.",
      "Calculation method": "Metodă de calcul",
      "Muslim World League": "Liga Mondială Musulmană",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Autoritatea Generală Egipteană",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (aproximativ)",
      "Karachi": "Karachi",
      "Asr method": "Metoda Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standard (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regulă pentru latitudini mari",
      "Angle-based": "Bazată pe unghi",
      "Middle of the night": "Mijlocul nopții",
      "Show Sunrise": "Afișează răsăritul",
      "Latitude override (blank = Weather location)": "Latitudine personalizată (gol = locația Vreme)",
      "Longitude override (blank = Weather location)": "Longitudine personalizată (gol = locația Vreme)"
    }
  },
  "nl": {
    "panel": {
      "Prayer times": "Gebedstijden",
      "Fajr": "Fadjr",
      "Sunrise": "Zonsopgang",
      "Dhuhr": "Dhoehr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isja",
      "Set a location in Weather or widget options": "Stel een locatie in bij Weer of in de widgetopties"
    },
    "catalog": {
      "Prayer times": "Gebedstijden",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Dagelijkse islamitische gebedstijden offline berekend met een live afteltimer.",
      "Calculation method": "Berekeningsmethode",
      "Muslim World League": "Islamitische Wereldliga",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Egyptische Algemene Autoriteit",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (bij benadering)",
      "Karachi": "Karachi",
      "Asr method": "Asr-methode",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standaard (Sjafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Regel voor hoge breedtegraden",
      "Angle-based": "Op basis van hoek",
      "Middle of the night": "Midden van de nacht",
      "Show Sunrise": "Zonsopgang tonen",
      "Latitude override (blank = Weather location)": "Breedtegraad overschrijven (leeg = Weerlocatie)",
      "Longitude override (blank = Weather location)": "Lengtegraad overschrijven (leeg = Weerlocatie)"
    }
  },
  "pl": {
    "panel": {
      "Prayer times": "Godziny modlitw",
      "Fajr": "Fadżr",
      "Sunrise": "Wschód słońca",
      "Dhuhr": "Zuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Isza",
      "Set a location in Weather or widget options": "Ustaw lokalizację w Pogodzie lub opcjach widżetu"
    },
    "catalog": {
      "Prayer times": "Godziny modlitw",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Dzienne islamskie godziny modlitw obliczane offline z odliczaniem na żywo.",
      "Calculation method": "Metoda obliczania",
      "Muslim World League": "Światowa Liga Muzułmańska",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Egipski Urząd Generalny",
      "Umm al-Qura": "Umm al-Kura",
      "Diyanet (approximate)": "Diyanet (przybliżone)",
      "Karachi": "Karaczi",
      "Asr method": "Metoda Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standardowa (szafiicka / malikicka / hanbalicka)",
      "Hanafi": "Hanaficka",
      "High-latitude rule": "Reguła wysokich szerokości",
      "Angle-based": "Oparta na kącie",
      "Middle of the night": "Środek nocy",
      "Show Sunrise": "Pokaż wschód słońca",
      "Latitude override (blank = Weather location)": "Własna szerokość geogr. (puste = lokalizacja Pogody)",
      "Longitude override (blank = Weather location)": "Własna długość geogr. (puste = lokalizacja Pogody)"
    }
  },
  "ru": {
    "panel": {
      "Prayer times": "Время намаза",
      "Fajr": "Фаджр",
      "Sunrise": "Восход",
      "Dhuhr": "Зухр",
      "Asr": "Аср",
      "Maghrib": "Магриб",
      "Isha": "Иша",
      "Set a location in Weather or widget options": "Укажите местоположение в Погоде или параметрах виджета"
    },
    "catalog": {
      "Prayer times": "Время намаза",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Ежедневное расписание намаза, рассчитываемое офлайн, с обратным отсчётом.",
      "Calculation method": "Метод расчёта",
      "Muslim World League": "Всемирная исламская лига",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Египетское генеральное управление",
      "Umm al-Qura": "Умм аль-Кура",
      "Diyanet (approximate)": "Диянет (приблизительно)",
      "Karachi": "Карачи",
      "Asr method": "Метод Асра",
      "Standard (Shafi'i / Maliki / Hanbali)": "Стандартный (шафиитский / маликитский / ханбалитский)",
      "Hanafi": "Ханафитский",
      "High-latitude rule": "Правило высоких широт",
      "Angle-based": "По углу солнца",
      "Middle of the night": "Середина ночи",
      "Show Sunrise": "Показывать восход",
      "Latitude override (blank = Weather location)": "Своя широта (пусто = локация Погоды)",
      "Longitude override (blank = Weather location)": "Своя долгота (пусто = локация Погоды)"
    }
  },
  "el": {
    "panel": {
      "Prayer times": "Ώρες προσευχής",
      "Fajr": "Φατζρ",
      "Sunrise": "Ανατολή",
      "Dhuhr": "Ντουχρ",
      "Asr": "Ασρ",
      "Maghrib": "Μάγκριμπ",
      "Isha": "Ίσα",
      "Set a location in Weather or widget options": "Ορίστε τοποθεσία στον Καιρό ή στις επιλογές του widget"
    },
    "catalog": {
      "Prayer times": "Ώρες προσευχής",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Καθημερινές ισλαμικές ώρες προσευχής υπολογισμένες εκτός σύνδεσης με ζωντανή αντίστροφη μέτρηση.",
      "Calculation method": "Μέθοδος υπολογισμού",
      "Muslim World League": "Παγκόσμια Ισλαμική Ένωση",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Αιγυπτιακή Γενική Αρχή",
      "Umm al-Qura": "Ουμ αλ-Κούρα",
      "Diyanet (approximate)": "Diyanet (κατά προσέγγιση)",
      "Karachi": "Καράτσι",
      "Asr method": "Μέθοδος Ασρ",
      "Standard (Shafi'i / Maliki / Hanbali)": "Τυπική (Σαφί / Μαλικί / Χανμπαλί)",
      "Hanafi": "Χαναφί",
      "High-latitude rule": "Κανόνας υψηλών γεωγραφικών πλατών",
      "Angle-based": "Με βάση τη γωνία",
      "Middle of the night": "Μέσο της νύχτας",
      "Show Sunrise": "Εμφάνιση ανατολής",
      "Latitude override (blank = Weather location)": "Παράκαμψη γεωγρ. πλάτους (κενό = τοποθεσία Καιρού)",
      "Longitude override (blank = Weather location)": "Παράκαμψη γεωγρ. μήκους (κενό = τοποθεσία Καιρού)"
    }
  },
  "vi": {
    "panel": {
      "Prayer times": "Giờ cầu nguyện",
      "Fajr": "Fajr (Bình minh)",
      "Sunrise": "Mặt trời mọc",
      "Dhuhr": "Dhuhr (Trưa)",
      "Asr": "Asr (Chiều)",
      "Maghrib": "Maghrib (Hoàng hôn)",
      "Isha": "Isha (Tối)",
      "Set a location in Weather or widget options": "Đặt vị trí trong Thời tiết hoặc tùy chọn tiện ích"
    },
    "catalog": {
      "Prayer times": "Giờ cầu nguyện",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Giờ cầu nguyện Hồi giáo hằng ngày tính ngoại tuyến với bộ đếm ngược trực tiếp.",
      "Calculation method": "Phương pháp tính",
      "Muslim World League": "Liên đoàn Thế giới Hồi giáo",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Cơ quan Khảo sát Ai Cập",
      "Umm al-Qura": "Umm al-Qura (Ả Rập Xê Út)",
      "Diyanet (approximate)": "Diyanet (gần đúng)",
      "Karachi": "Karachi (Pakistan)",
      "Asr method": "Phương pháp tính Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Chuẩn (Shafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi (Học phái)",
      "High-latitude rule": "Quy tắc vĩ độ cao",
      "Angle-based": "Theo góc mặt trời",
      "Middle of the night": "Nửa đêm",
      "Show Sunrise": "Hiện giờ mặt trời mọc",
      "Latitude override (blank = Weather location)": "Ghi đè vĩ độ (trống = vị trí Thời tiết)",
      "Longitude override (blank = Weather location)": "Ghi đè kinh độ (trống = vị trí Thời tiết)"
    }
  },
  "zh": {
    "panel": {
      "Prayer times": "礼拜时间",
      "Fajr": "晨礼",
      "Sunrise": "日出",
      "Dhuhr": "晌礼",
      "Asr": "晡礼",
      "Maghrib": "昏礼",
      "Isha": "宵礼",
      "Set a location in Weather or widget options": "请在天气或小组件选项中设置位置"
    },
    "catalog": {
      "Prayer times": "礼拜时间",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "离线计算每日伊斯兰礼拜时间，并实时倒计时至下一次礼拜。",
      "Calculation method": "计算方法",
      "Muslim World League": "世界穆斯林联盟",
      "ISNA": "ISNA",
      "Egyptian General Authority": "埃及测量总局",
      "Umm al-Qura": "乌姆古拉",
      "Diyanet (approximate)": "土耳其宗教事务局（近似）",
      "Karachi": "卡拉奇",
      "Asr method": "晡礼计算法",
      "Standard (Shafi'i / Maliki / Hanbali)": "标准（沙斐仪 / 马立克 / 罕百里）",
      "Hanafi": "哈乃斐",
      "High-latitude rule": "高纬度规则",
      "Angle-based": "基于太阳角度",
      "Middle of the night": "午夜法",
      "Show Sunrise": "显示日出时间",
      "Latitude override (blank = Weather location)": "自定义纬度（留空 = 天气位置）",
      "Longitude override (blank = Weather location)": "自定义经度（留空 = 天气位置）"
    }
  },
  "ja": {
    "panel": {
      "Prayer times": "礼拝時刻",
      "Fajr": "ファジュル",
      "Sunrise": "日の出",
      "Dhuhr": "ズフル",
      "Asr": "アスル",
      "Maghrib": "マグリブ",
      "Isha": "イシャー",
      "Set a location in Weather or widget options": "天気またはウィジェット設定で場所を指定してください"
    },
    "catalog": {
      "Prayer times": "礼拝時刻",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "オフラインで毎日の礼拝時刻を計算し、次の礼拝までリアルタイムでカウントダウンします。",
      "Calculation method": "計算方式",
      "Muslim World League": "世界ムスリム連盟",
      "ISNA": "ISNA",
      "Egyptian General Authority": "エジプト測量総局",
      "Umm al-Qura": "ウンム・アル・クラー",
      "Diyanet (approximate)": "ディヤネット（近似）",
      "Karachi": "カラチ",
      "Asr method": "アスル計算方式",
      "Standard (Shafi'i / Maliki / Hanbali)": "標準（シャーフィイー / マーリキー / ハンバリー）",
      "Hanafi": "ハナフィー",
      "High-latitude rule": "高緯度ルール",
      "Angle-based": "角度ベース",
      "Middle of the night": "夜半方式",
      "Show Sunrise": "日の出を表示",
      "Latitude override (blank = Weather location)": "緯度の上書き（空欄 = 天気の場所）",
      "Longitude override (blank = Weather location)": "経度の上書き（空欄 = 天気の場所）"
    }
  },
  "ko": {
    "panel": {
      "Prayer times": "예배 시간",
      "Fajr": "파즈르",
      "Sunrise": "일출",
      "Dhuhr": "두흐르",
      "Asr": "아스르",
      "Maghrib": "마그리브",
      "Isha": "이샤",
      "Set a location in Weather or widget options": "날씨 또는 위젯 옵션에서 위치를 설정하세요"
    },
    "catalog": {
      "Prayer times": "예배 시간",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "오프라인으로 매일 이슬람 예배 시간을 계산하고 다음 예배까지 실시간 카운트다운을 표시합니다.",
      "Calculation method": "계산 방식",
      "Muslim World League": "세계무슬림연맹",
      "ISNA": "ISNA",
      "Egyptian General Authority": "이집트 측량청",
      "Umm al-Qura": "움 알쿠라",
      "Diyanet (approximate)": "디야네트 (근사치)",
      "Karachi": "카라치",
      "Asr method": "아스르 계산 방식",
      "Standard (Shafi'i / Maliki / Hanbali)": "표준 (샤피이 / 말리키 / 한발리)",
      "Hanafi": "하나피",
      "High-latitude rule": "고위도 규칙",
      "Angle-based": "각도 기준",
      "Middle of the night": "한밤중 기준",
      "Show Sunrise": "일출 표시",
      "Latitude override (blank = Weather location)": "위도 재정의 (비움 = 날씨 위치)",
      "Longitude override (blank = Weather location)": "경도 재정의 (비움 = 날씨 위치)"
    }
  },
  "id": {
    "panel": {
      "Prayer times": "Jadwal sholat",
      "Fajr": "Subuh",
      "Sunrise": "Terbit",
      "Dhuhr": "Dzuhur",
      "Asr": "Ashar",
      "Maghrib": "Maghrib",
      "Isha": "Isya",
      "Set a location in Weather or widget options": "Atur lokasi di Cuaca atau opsi widget"
    },
    "catalog": {
      "Prayer times": "Jadwal sholat",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Jadwal sholat harian dihitung offline dengan hitung mundur langsung ke waktu berikutnya.",
      "Calculation method": "Metode perhitungan",
      "Muslim World League": "Liga Muslim Dunia",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Otoritas Umum Mesir",
      "Umm al-Qura": "Umm al-Qura",
      "Diyanet (approximate)": "Diyanet (perkiraan)",
      "Karachi": "Karachi",
      "Asr method": "Metode Ashar",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standar (Syafi'i / Maliki / Hanbali)",
      "Hanafi": "Hanafi",
      "High-latitude rule": "Aturan lintang tinggi",
      "Angle-based": "Berbasis sudut",
      "Middle of the night": "Tengah malam",
      "Show Sunrise": "Tampilkan waktu terbit",
      "Latitude override (blank = Weather location)": "Lintang kustom (kosong = lokasi Cuaca)",
      "Longitude override (blank = Weather location)": "Bujur kustom (kosong = lokasi Cuaca)"
    }
  },
  "th": {
    "panel": {
      "Prayer times": "เวลาละหมาด",
      "Fajr": "ฟัจร์",
      "Sunrise": "ดวงอาทิตย์ขึ้น",
      "Dhuhr": "ดุฮ์ริ",
      "Asr": "อัสริ",
      "Maghrib": "มัฆริบ",
      "Isha": "อิชาอ์",
      "Set a location in Weather or widget options": "ตั้งค่าตำแหน่งในสภาพอากาศหรือตัวเลือกวิดเจ็ต"
    },
    "catalog": {
      "Prayer times": "เวลาละหมาด",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "คำนวณเวลาละหมาดประจำวันแบบออฟไลน์พร้อมนับถอยหลังสดไปยังเวลาถัดไป",
      "Calculation method": "วิธีการคำนวณ",
      "Muslim World League": "สันนิบาตมุสลิมโลก",
      "ISNA": "ISNA",
      "Egyptian General Authority": "กรมสำรวจอียิปต์",
      "Umm al-Qura": "อุมมุลกุรอ",
      "Diyanet (approximate)": "ดิยาเนต (โดยประมาณ)",
      "Karachi": "การาจี",
      "Asr method": "วิธีคำนวณอัสริ",
      "Standard (Shafi'i / Maliki / Hanbali)": "มาตรฐาน (ชาฟิอี / มาลิกี / ฮัมบาลี)",
      "Hanafi": "ฮะนะฟี",
      "High-latitude rule": "กฎละติจูดสูง",
      "Angle-based": "อิงตามมุม",
      "Middle of the night": "กลางคืน",
      "Show Sunrise": "แสดงเวลาดวงอาทิตย์ขึ้น",
      "Latitude override (blank = Weather location)": "กำหนดละติจูดเอง (ว่าง = ตำแหน่งสภาพอากาศ)",
      "Longitude override (blank = Weather location)": "กำหนดลองจิจูดเอง (ว่าง = ตำแหน่งสภาพอากาศ)"
    }
  },
  "uk": {
    "panel": {
      "Prayer times": "Час намазу",
      "Fajr": "Фаджр",
      "Sunrise": "Схід сонця",
      "Dhuhr": "Зухр",
      "Asr": "Аср",
      "Maghrib": "Магріб",
      "Isha": "Іша",
      "Set a location in Weather or widget options": "Вкажіть місце у Погоді або налаштуваннях віджета"
    },
    "catalog": {
      "Prayer times": "Час намазу",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Щоденний розклад намазу, обчислений офлайн, із живим відліком до наступної молитви.",
      "Calculation method": "Метод обчислення",
      "Muslim World League": "Всесвітня ісламська ліга",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Єгипетське генеральне управління",
      "Umm al-Qura": "Умм аль-Кура",
      "Diyanet (approximate)": "Діянет (приблизно)",
      "Karachi": "Карачі",
      "Asr method": "Метод Асру",
      "Standard (Shafi'i / Maliki / Hanbali)": "Стандартний (шафіїтський / малікітський / ханбалітський)",
      "Hanafi": "Ханафітський",
      "High-latitude rule": "Правило високих широт",
      "Angle-based": "За кутом сонця",
      "Middle of the night": "Середина ночі",
      "Show Sunrise": "Показувати схід сонця",
      "Latitude override (blank = Weather location)": "Власна широта (порожньо = локація Погоди)",
      "Longitude override (blank = Weather location)": "Власна довгота (порожньо = локація Погоди)"
    }
  },
  "hi": {
    "panel": {
      "Prayer times": "नमाज़ का समय",
      "Fajr": "फज्र",
      "Sunrise": "सूर्योदय",
      "Dhuhr": "ज़ुहर",
      "Asr": "अस्र",
      "Maghrib": "मग़रिब",
      "Isha": "इशा",
      "Set a location in Weather or widget options": "मौसम या विजेट विकल्पों में स्थान सेट करें"
    },
    "catalog": {
      "Prayer times": "नमाज़ का समय",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "अगली नमाज़ की लाइव उल्टी गिनती के साथ ऑफ़लाइन गणना किया गया दैनिक नमाज़ समय।",
      "Calculation method": "गणना विधि",
      "Muslim World League": "मुस्लिम वर्ल्ड लीग",
      "ISNA": "ISNA",
      "Egyptian General Authority": "मिस्र जनरल अथॉरिटी",
      "Umm al-Qura": "उम्म अल-क़ुरा",
      "Diyanet (approximate)": "दियानेत (अनुमानित)",
      "Karachi": "कराची",
      "Asr method": "अस्र विधि",
      "Standard (Shafi'i / Maliki / Hanbali)": "मानक (शाफ़ई / मालिकी / हंबली)",
      "Hanafi": "हनफ़ी",
      "High-latitude rule": "उच्च अक्षांश नियम",
      "Angle-based": "कोण आधारित",
      "Middle of the night": "आधी रात",
      "Show Sunrise": "सूर्योदय दिखाएँ",
      "Latitude override (blank = Weather location)": "अक्षांश ओवरराइड (खाली = मौसम स्थान)",
      "Longitude override (blank = Weather location)": "देशांतर ओवरराइड (खाली = मौसम स्थान)"
    }
  },
  "cs": {
    "panel": {
      "Prayer times": "Časy modliteb",
      "Fajr": "Fadžr",
      "Sunrise": "Východ slunce",
      "Dhuhr": "Zuhr",
      "Asr": "Asr",
      "Maghrib": "Maghrib",
      "Isha": "Iša",
      "Set a location in Weather or widget options": "Nastavte polohu v Počasí nebo v možnostech widgetu"
    },
    "catalog": {
      "Prayer times": "Časy modliteb",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "Denní časy islámských modliteb vypočítané offline s živým odpočtem do další modlitby.",
      "Calculation method": "Metoda výpočtu",
      "Muslim World League": "Světová islámská liga",
      "ISNA": "ISNA",
      "Egyptian General Authority": "Egyptský generální úřad",
      "Umm al-Qura": "Umm al-Kurá",
      "Diyanet (approximate)": "Diyanet (přibližně)",
      "Karachi": "Karáčí",
      "Asr method": "Metoda Asr",
      "Standard (Shafi'i / Maliki / Hanbali)": "Standardní (šáfiovská / málikovská / hanbalovská)",
      "Hanafi": "Hanafíovská",
      "High-latitude rule": "Pravidlo vysokých šířek",
      "Angle-based": "Podle úhlu slunce",
      "Middle of the night": "Polovina noci",
      "Show Sunrise": "Zobrazit východ slunce",
      "Latitude override (blank = Weather location)": "Vlastní zeměpisná šířka (prázdné = poloha Počasí)",
      "Longitude override (blank = Weather location)": "Vlastní zeměpisná délka (prázdné = poloha Počasí)"
    }
  },
  "ar": {
    "panel": {
      "Prayer times": "مواقيت الصلاة",
      "Fajr": "الفجر",
      "Sunrise": "الشروق",
      "Dhuhr": "الظهر",
      "Asr": "العصر",
      "Maghrib": "المغرب",
      "Isha": "العشاء",
      "Set a location in Weather or widget options": "حدد موقعاً في الطقس أو إعدادات الأداة"
    },
    "catalog": {
      "Prayer times": "مواقيت الصلاة",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "مواقيت الصلاة اليومية محسوبة بدون إنترنت مع عدّاد تنازلي مباشر للصلاة القادمة.",
      "Calculation method": "طريقة الحساب",
      "Muslim World League": "رابطة العالم الإسلامي",
      "ISNA": "الجمعية الإسلامية لأمريكا الشمالية (ISNA)",
      "Egyptian General Authority": "الهيئة المصرية العامة للمساحة",
      "Umm al-Qura": "أم القرى",
      "Diyanet (approximate)": "رئاسة الشؤون الدينية التركية (تقريبي)",
      "Karachi": "جامعة العلوم الإسلامية بكراتشي",
      "Asr method": "مذهب العصر",
      "Standard (Shafi'i / Maliki / Hanbali)": "الجمهور (الشافعي / المالكي / الحنبلي)",
      "Hanafi": "الحنفي",
      "High-latitude rule": "قاعدة خطوط العرض العالية",
      "Angle-based": "حسب الزاوية",
      "Middle of the night": "منتصف الليل",
      "Show Sunrise": "إظهار الشروق",
      "Latitude override (blank = Weather location)": "خط العرض المخصص (فارغ = موقع الطقس)",
      "Longitude override (blank = Weather location)": "خط الطول المخصص (فارغ = موقع الطقس)"
    }
  },
  "zh-Hant": {
    "panel": {
      "Prayer times": "禮拜時間",
      "Fajr": "晨禮",
      "Sunrise": "日出",
      "Dhuhr": "晌禮",
      "Asr": "晡禮",
      "Maghrib": "昏禮",
      "Isha": "宵禮",
      "Set a location in Weather or widget options": "請在天氣或小工具選項中設定位置"
    },
    "catalog": {
      "Prayer times": "禮拜時間",
      "Daily Islamic prayer times calculated offline with a live countdown to the next prayer.": "離線計算每日伊斯蘭禮拜時間，並即時倒數至下一次禮拜。",
      "Calculation method": "計算方式",
      "Muslim World League": "世界穆斯林聯盟",
      "ISNA": "ISNA",
      "Egyptian General Authority": "埃及測量總局",
      "Umm al-Qura": "烏姆古拉",
      "Diyanet (approximate)": "土耳其宗教事務局（近似）",
      "Karachi": "喀拉蚩",
      "Asr method": "晡禮計算法",
      "Standard (Shafi'i / Maliki / Hanbali)": "標準（沙斐儀 / 馬立克 / 罕百里）",
      "Hanafi": "哈乃斐",
      "High-latitude rule": "高緯度規則",
      "Angle-based": "依太陽角度",
      "Middle of the night": "午夜法",
      "Show Sunrise": "顯示日出時間",
      "Latitude override (blank = Weather location)": "自訂緯度（留空 = 天氣位置）",
      "Longitude override (blank = Weather location)": "自訂經度（留空 = 天氣位置）"
    }
  }
}));
