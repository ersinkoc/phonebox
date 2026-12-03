// PhoneBox interface translations for the FPS counter widget. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files.
function pbFpsMerge(prev, extra) {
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
window.PhoneBoxLocaleData = Object.assign(pbFpsMerge(window.PhoneBoxLocaleData || {}, {
  "tr": {
    "catalog": {
      "FPS counter": "FPS sayacı",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Öndeki oyunun kare hızı, kare süresi ve %1 düşük değeri (yalnızca Oyun kitaplığındaki oyunlar), bir dakikalık grafik, oyun süresi ve oyun kapanınca bir özet (Windows). %LOCALAPPDATA%\\PhoneBox\\tools içinde Intel PresentMon ve Performance Log Users grubunda bir hesap (ya da yönetici olarak çalışan ajan) gerekir.",
      "Break reminder every (minutes of play, 0 = off)": "Mola hatırlatıcısı (oyun dakikası, 0 = kapalı)"
    },
    "panel": {
      "The computer refused it": "Bilgisayar reddetti",
      "The computer did not answer": "Bilgisayar yanıt vermedi",
      "Playing for": "Oynama süresi",
      "Time for a short break": "Kısa bir mola zamanı",
      "Last game": "Son oyun",
      "No reading": "Ölçüm yok",
      "Not in a game": "Oyunda değil",
      "Start a game from your library to see its FPS": "FPS'ini görmek için kitaplığından bir oyun başlat"
    }
  },
  "de": {
    "catalog": {
      "FPS counter": "FPS-Zähler",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Bildrate, Bildzeit und 1 %-Tief des Spiels im Vordergrund (nur Spiele der Spielebibliothek), ein Ein-Minuten-Verlauf, Spielzeit und eine Zusammenfassung, wenn das Spiel endet (Windows). Benötigt Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools und ein Konto in der Gruppe „Leistungsprotokollbenutzer“ (oder den Agenten als Administrator).",
      "Break reminder every (minutes of play, 0 = off)": "Pausen-Erinnerung alle (Spielminuten, 0 = aus)"
    },
    "panel": {
      "The computer refused it": "Der Computer hat abgelehnt",
      "The computer did not answer": "Der Computer hat nicht geantwortet",
      "Playing for": "Spielt seit",
      "Time for a short break": "Zeit für eine kurze Pause",
      "Last game": "Letztes Spiel",
      "No reading": "Kein Messwert",
      "Not in a game": "Nicht in einem Spiel",
      "Start a game from your library to see its FPS": "Starte ein Spiel aus deiner Bibliothek, um seine FPS zu sehen"
    }
  },
  "fr": {
    "catalog": {
      "FPS counter": "Compteur d’IPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Images par seconde, temps d’image et 1 % bas du jeu au premier plan (seulement les jeux de la ludothèque), un graphique d’une minute, le temps de jeu et un résumé à la fermeture du jeu (Windows). Nécessite Intel PresentMon dans %LOCALAPPDATA%\\PhoneBox\\tools et un compte du groupe « Utilisateurs du journal de performances » (ou l’agent lancé en administrateur).",
      "Break reminder every (minutes of play, 0 = off)": "Rappel de pause toutes les (minutes de jeu, 0 = désactivé)"
    },
    "panel": {
      "The computer refused it": "L’ordinateur a refusé",
      "The computer did not answer": "L’ordinateur n’a pas répondu",
      "Playing for": "En jeu depuis",
      "Time for a short break": "C’est l’heure d’une petite pause",
      "Last game": "Dernier jeu",
      "No reading": "Pas de mesure",
      "Not in a game": "Pas dans un jeu",
      "Start a game from your library to see its FPS": "Lancez un jeu de votre ludothèque pour voir ses IPS"
    }
  },
  "es": {
    "catalog": {
      "FPS counter": "Contador de FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Fotogramas por segundo, tiempo de fotograma y 1 % bajo del juego en primer plano (solo juegos de la biblioteca), un gráfico de un minuto, el tiempo de juego y un resumen al cerrarlo (Windows). Necesita Intel PresentMon en %LOCALAPPDATA%\\PhoneBox\\tools y una cuenta en el grupo Usuarios del registro de rendimiento (o el agente como administrador).",
      "Break reminder every (minutes of play, 0 = off)": "Recordatorio de descanso cada (minutos de juego, 0 = desactivado)"
    },
    "panel": {
      "The computer refused it": "El ordenador lo rechazó",
      "The computer did not answer": "El ordenador no respondió",
      "Playing for": "Jugando desde hace",
      "Time for a short break": "Hora de un breve descanso",
      "Last game": "Último juego",
      "No reading": "Sin medición",
      "Not in a game": "No estás en un juego",
      "Start a game from your library to see its FPS": "Inicia un juego de tu biblioteca para ver sus FPS"
    }
  },
  "it": {
    "catalog": {
      "FPS counter": "Contatore FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Fotogrammi al secondo, tempo per fotogramma e 1% più basso del gioco in primo piano (solo giochi della libreria), un grafico di un minuto, il tempo di gioco e un riepilogo alla chiusura (Windows). Richiede Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools e un account nel gruppo Performance Log Users (o l’agente come amministratore).",
      "Break reminder every (minutes of play, 0 = off)": "Promemoria pausa ogni (minuti di gioco, 0 = disattivato)"
    },
    "panel": {
      "The computer refused it": "Il computer ha rifiutato",
      "The computer did not answer": "Il computer non ha risposto",
      "Playing for": "In gioco da",
      "Time for a short break": "È ora di una breve pausa",
      "Last game": "Ultimo gioco",
      "No reading": "Nessuna misura",
      "Not in a game": "Non in un gioco",
      "Start a game from your library to see its FPS": "Avvia un gioco della libreria per vederne gli FPS"
    }
  },
  "pt": {
    "catalog": {
      "FPS counter": "Contador de FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Taxa de fotogramas, tempo por fotograma e 1% mínimo do jogo em primeiro plano (só jogos da biblioteca), um gráfico de um minuto, o tempo de jogo e um resumo quando o jogo fecha (Windows). Requer o Intel PresentMon em %LOCALAPPDATA%\\PhoneBox\\tools e uma conta no grupo Performance Log Users (ou o agente como administrador).",
      "Break reminder every (minutes of play, 0 = off)": "Lembrete de pausa a cada (minutos de jogo, 0 = desligado)"
    },
    "panel": {
      "The computer refused it": "O computador recusou",
      "The computer did not answer": "O computador não respondeu",
      "Playing for": "A jogar há",
      "Time for a short break": "Hora de uma pequena pausa",
      "Last game": "Último jogo",
      "No reading": "Sem medição",
      "Not in a game": "Fora de um jogo",
      "Start a game from your library to see its FPS": "Inicie um jogo da biblioteca para ver os FPS"
    }
  },
  "pt-BR": {
    "catalog": {
      "FPS counter": "Contador de FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Taxa de quadros, tempo de quadro e 1% mínimo do jogo em primeiro plano (só jogos da biblioteca), um gráfico de um minuto, o tempo de jogo e um resumo quando o jogo fecha (Windows). Precisa do Intel PresentMon em %LOCALAPPDATA%\\PhoneBox\\tools e de uma conta no grupo Performance Log Users (ou do agente como administrador).",
      "Break reminder every (minutes of play, 0 = off)": "Lembrete de pausa a cada (minutos de jogo, 0 = desligado)"
    },
    "panel": {
      "The computer refused it": "O computador recusou",
      "The computer did not answer": "O computador não respondeu",
      "Playing for": "Jogando há",
      "Time for a short break": "Hora de uma pausa curta",
      "Last game": "Último jogo",
      "No reading": "Sem medição",
      "Not in a game": "Fora de um jogo",
      "Start a game from your library to see its FPS": "Abra um jogo da biblioteca para ver os FPS"
    }
  },
  "ro": {
    "catalog": {
      "FPS counter": "Contor FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Cadre pe secundă, timpul cadrului și 1% minim pentru jocul din prim-plan (doar jocurile din bibliotecă), un grafic de un minut, timpul de joc și un rezumat când jocul se închide (Windows). Necesită Intel PresentMon în %LOCALAPPDATA%\\PhoneBox\\tools și un cont în grupul Performance Log Users (sau agentul rulat ca administrator).",
      "Break reminder every (minutes of play, 0 = off)": "Memento de pauză la fiecare (minute de joc, 0 = oprit)"
    },
    "panel": {
      "The computer refused it": "Calculatorul a refuzat",
      "The computer did not answer": "Calculatorul nu a răspuns",
      "Playing for": "Joci de",
      "Time for a short break": "E timpul pentru o scurtă pauză",
      "Last game": "Ultimul joc",
      "No reading": "Nicio măsurare",
      "Not in a game": "Nu ești într-un joc",
      "Start a game from your library to see its FPS": "Pornește un joc din bibliotecă pentru a-i vedea FPS-ul"
    }
  },
  "nl": {
    "catalog": {
      "FPS counter": "FPS-teller",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Framerate, frametijd en 1%-laag van het spel op de voorgrond (alleen spellen uit de spellenbibliotheek), een grafiek van een minuut, speeltijd en een samenvatting als het spel sluit (Windows). Vereist Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools en een account in de groep Gebruikers van prestatielogboek (of de agent als beheerder).",
      "Break reminder every (minutes of play, 0 = off)": "Pauzeherinnering elke (speelminuten, 0 = uit)"
    },
    "panel": {
      "The computer refused it": "De computer weigerde het",
      "The computer did not answer": "De computer antwoordde niet",
      "Playing for": "Speelt al",
      "Time for a short break": "Tijd voor een korte pauze",
      "Last game": "Laatste spel",
      "No reading": "Geen meting",
      "Not in a game": "Niet in een spel",
      "Start a game from your library to see its FPS": "Start een spel uit je bibliotheek om de FPS te zien"
    }
  },
  "pl": {
    "catalog": {
      "FPS counter": "Licznik FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Liczba klatek, czas klatki i 1% najniższych dla gry na pierwszym planie (tylko gry z biblioteki), wykres z jednej minuty, czas gry i podsumowanie po jej zamknięciu (Windows). Wymaga Intel PresentMon w %LOCALAPPDATA%\\PhoneBox\\tools i konta w grupie Użytkownicy dzienników wydajności (lub agenta jako administrator).",
      "Break reminder every (minutes of play, 0 = off)": "Przypomnienie o przerwie co (minuty gry, 0 = wyłączone)"
    },
    "panel": {
      "The computer refused it": "Komputer odmówił",
      "The computer did not answer": "Komputer nie odpowiedział",
      "Playing for": "Grasz od",
      "Time for a short break": "Czas na krótką przerwę",
      "Last game": "Ostatnia gra",
      "No reading": "Brak pomiaru",
      "Not in a game": "Nie w grze",
      "Start a game from your library to see its FPS": "Uruchom grę z biblioteki, aby zobaczyć jej FPS"
    }
  },
  "ru": {
    "catalog": {
      "FPS counter": "Счётчик FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Частота кадров, время кадра и 1% low игры на переднем плане (только игры из библиотеки), график за минуту, время игры и итог после её закрытия (Windows). Нужен Intel PresentMon в %LOCALAPPDATA%\\PhoneBox\\tools и учётная запись в группе «Пользователи журналов производительности» (или агент от имени администратора).",
      "Break reminder every (minutes of play, 0 = off)": "Напоминание о перерыве каждые (минуты игры, 0 = выкл.)"
    },
    "panel": {
      "The computer refused it": "Компьютер отказал",
      "The computer did not answer": "Компьютер не ответил",
      "Playing for": "В игре уже",
      "Time for a short break": "Пора сделать короткий перерыв",
      "Last game": "Последняя игра",
      "No reading": "Нет данных",
      "Not in a game": "Не в игре",
      "Start a game from your library to see its FPS": "Запустите игру из библиотеки, чтобы увидеть её FPS"
    }
  },
  "el": {
    "catalog": {
      "FPS counter": "Μετρητής FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Ρυθμός καρέ, χρόνος καρέ και χαμηλότερο 1% του παιχνιδιού στο προσκήνιο (μόνο παιχνίδια της βιβλιοθήκης), γράφημα ενός λεπτού, χρόνος παιχνιδιού και σύνοψη όταν κλείσει (Windows). Χρειάζεται το Intel PresentMon στο %LOCALAPPDATA%\\PhoneBox\\tools και λογαριασμό στην ομάδα Performance Log Users (ή τον πράκτορα ως διαχειριστή).",
      "Break reminder every (minutes of play, 0 = off)": "Υπενθύμιση διαλείμματος κάθε (λεπτά παιχνιδιού, 0 = ανενεργό)"
    },
    "panel": {
      "The computer refused it": "Ο υπολογιστής αρνήθηκε",
      "The computer did not answer": "Ο υπολογιστής δεν απάντησε",
      "Playing for": "Παίζεις εδώ και",
      "Time for a short break": "Ώρα για ένα μικρό διάλειμμα",
      "Last game": "Τελευταίο παιχνίδι",
      "No reading": "Καμία μέτρηση",
      "Not in a game": "Όχι σε παιχνίδι",
      "Start a game from your library to see its FPS": "Ξεκίνα ένα παιχνίδι από τη βιβλιοθήκη για να δεις τα FPS του"
    }
  },
  "vi": {
    "catalog": {
      "FPS counter": "Bộ đếm FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Tốc độ khung hình, thời gian khung hình và 1% thấp nhất của trò chơi đang ở phía trước (chỉ trò chơi trong thư viện), biểu đồ một phút, thời gian chơi và bản tóm tắt khi trò chơi đóng (Windows). Cần Intel PresentMon trong %LOCALAPPDATA%\\PhoneBox\\tools và tài khoản thuộc nhóm Performance Log Users (hoặc chạy tác nhân với quyền quản trị).",
      "Break reminder every (minutes of play, 0 = off)": "Nhắc nghỉ mỗi (phút chơi, 0 = tắt)"
    },
    "panel": {
      "The computer refused it": "Máy tính đã từ chối",
      "The computer did not answer": "Máy tính không trả lời",
      "Playing for": "Đã chơi",
      "Time for a short break": "Đến lúc nghỉ ngắn",
      "Last game": "Trò chơi gần nhất",
      "No reading": "Không có số đo",
      "Not in a game": "Không ở trong trò chơi",
      "Start a game from your library to see its FPS": "Mở một trò chơi trong thư viện để xem FPS"
    }
  },
  "zh": {
    "catalog": {
      "FPS counter": "帧率计数器",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "前台游戏的帧率、帧时间和 1% 低帧（仅限游戏库中的游戏）、一分钟曲线、游戏时长，以及游戏关闭后的摘要（Windows）。需要将 Intel PresentMon 放在 %LOCALAPPDATA%\\PhoneBox\\tools，并且账户属于 Performance Log Users 组（或以管理员身份运行代理）。",
      "Break reminder every (minutes of play, 0 = off)": "休息提醒间隔（游戏分钟数，0 = 关闭）"
    },
    "panel": {
      "The computer refused it": "电脑拒绝了",
      "The computer did not answer": "电脑没有响应",
      "Playing for": "已玩",
      "Time for a short break": "该稍作休息了",
      "Last game": "上一个游戏",
      "No reading": "无读数",
      "Not in a game": "未在游戏中",
      "Start a game from your library to see its FPS": "从游戏库启动一个游戏即可查看帧率"
    }
  },
  "ja": {
    "catalog": {
      "FPS counter": "FPSカウンター",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "前面のゲームのフレームレート、フレーム時間、1% low（ゲームライブラリのゲームのみ）、1分間のグラフ、プレイ時間、終了時の概要（Windows）。%LOCALAPPDATA%\\PhoneBox\\tools に Intel PresentMon が必要で、アカウントが Performance Log Users グループに属している（またはエージェントを管理者として実行）必要があります。",
      "Break reminder every (minutes of play, 0 = off)": "休憩リマインダーの間隔（プレイ分数、0 = オフ）"
    },
    "panel": {
      "The computer refused it": "コンピューターが拒否しました",
      "The computer did not answer": "コンピューターが応答しませんでした",
      "Playing for": "プレイ時間",
      "Time for a short break": "少し休憩しましょう",
      "Last game": "前回のゲーム",
      "No reading": "測定値なし",
      "Not in a game": "ゲーム中ではありません",
      "Start a game from your library to see its FPS": "ライブラリからゲームを起動するとFPSが表示されます"
    }
  },
  "ko": {
    "catalog": {
      "FPS counter": "FPS 카운터",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "앞에 있는 게임의 프레임 속도, 프레임 시간, 1% 최저(게임 라이브러리의 게임만), 1분 그래프, 플레이 시간, 게임 종료 시 요약(Windows). %LOCALAPPDATA%\\PhoneBox\\tools에 Intel PresentMon이 있어야 하며 계정이 Performance Log Users 그룹에 속해야 합니다(또는 에이전트를 관리자로 실행).",
      "Break reminder every (minutes of play, 0 = off)": "휴식 알림 간격(플레이 분, 0 = 끔)"
    },
    "panel": {
      "The computer refused it": "컴퓨터가 거부했습니다",
      "The computer did not answer": "컴퓨터가 응답하지 않았습니다",
      "Playing for": "플레이 중",
      "Time for a short break": "잠깐 쉴 시간입니다",
      "Last game": "마지막 게임",
      "No reading": "측정값 없음",
      "Not in a game": "게임 중이 아님",
      "Start a game from your library to see its FPS": "라이브러리에서 게임을 시작하면 FPS가 표시됩니다"
    }
  },
  "id": {
    "catalog": {
      "FPS counter": "Penghitung FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Laju bingkai, waktu bingkai, dan 1% terendah dari game di depan (hanya game di Pustaka game), grafik satu menit, waktu bermain, dan ringkasan saat game ditutup (Windows). Memerlukan Intel PresentMon di %LOCALAPPDATA%\\PhoneBox\\tools dan akun dalam grup Performance Log Users (atau agen dijalankan sebagai administrator).",
      "Break reminder every (minutes of play, 0 = off)": "Pengingat istirahat setiap (menit bermain, 0 = mati)"
    },
    "panel": {
      "The computer refused it": "Komputer menolaknya",
      "The computer did not answer": "Komputer tidak menjawab",
      "Playing for": "Bermain selama",
      "Time for a short break": "Waktunya istirahat sebentar",
      "Last game": "Game terakhir",
      "No reading": "Tidak ada pengukuran",
      "Not in a game": "Tidak sedang bermain",
      "Start a game from your library to see its FPS": "Mulai game dari pustaka untuk melihat FPS-nya"
    }
  },
  "th": {
    "catalog": {
      "FPS counter": "ตัวนับ FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "อัตราเฟรม เวลาต่อเฟรม และ 1% ต่ำสุดของเกมที่อยู่ด้านหน้า (เฉพาะเกมในคลังเกม) กราฟหนึ่งนาที เวลาเล่น และสรุปเมื่อปิดเกม (Windows) ต้องมี Intel PresentMon ใน %LOCALAPPDATA%\\PhoneBox\\tools และบัญชีในกลุ่ม Performance Log Users (หรือรันเอเจนต์ในฐานะผู้ดูแลระบบ)",
      "Break reminder every (minutes of play, 0 = off)": "เตือนให้พักทุก (นาทีที่เล่น, 0 = ปิด)"
    },
    "panel": {
      "The computer refused it": "คอมพิวเตอร์ปฏิเสธ",
      "The computer did not answer": "คอมพิวเตอร์ไม่ตอบ",
      "Playing for": "เล่นมาแล้ว",
      "Time for a short break": "ถึงเวลาพักสั้น ๆ",
      "Last game": "เกมล่าสุด",
      "No reading": "ไม่มีค่าที่วัดได้",
      "Not in a game": "ไม่ได้อยู่ในเกม",
      "Start a game from your library to see its FPS": "เริ่มเกมจากคลังเพื่อดู FPS"
    }
  },
  "uk": {
    "catalog": {
      "FPS counter": "Лічильник FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Частота кадрів, час кадру та 1% low гри на передньому плані (лише ігри з бібліотеки), графік за хвилину, час гри та підсумок після її закриття (Windows). Потрібен Intel PresentMon у %LOCALAPPDATA%\\PhoneBox\\tools і обліковий запис у групі «Користувачі журналів продуктивності» (або агент від імені адміністратора).",
      "Break reminder every (minutes of play, 0 = off)": "Нагадування про перерву кожні (хвилини гри, 0 = вимк.)"
    },
    "panel": {
      "The computer refused it": "Комп’ютер відмовив",
      "The computer did not answer": "Комп’ютер не відповів",
      "Playing for": "У грі вже",
      "Time for a short break": "Час для короткої перерви",
      "Last game": "Остання гра",
      "No reading": "Немає даних",
      "Not in a game": "Не в грі",
      "Start a game from your library to see its FPS": "Запустіть гру з бібліотеки, щоб побачити її FPS"
    }
  },
  "hi": {
    "catalog": {
      "FPS counter": "FPS काउंटर",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "सामने वाले गेम की फ़्रेम दर, फ़्रेम समय और 1% लो (सिर्फ़ गेम लाइब्रेरी के गेम), एक मिनट का ग्राफ़, खेलने का समय और गेम बंद होने पर सारांश (Windows)। %LOCALAPPDATA%\\PhoneBox\\tools में Intel PresentMon और Performance Log Users समूह में खाता (या एजेंट को एडमिनिस्ट्रेटर के रूप में चलाना) ज़रूरी है।",
      "Break reminder every (minutes of play, 0 = off)": "ब्रेक रिमाइंडर हर (खेलने के मिनट, 0 = बंद)"
    },
    "panel": {
      "The computer refused it": "कंप्यूटर ने मना कर दिया",
      "The computer did not answer": "कंप्यूटर ने जवाब नहीं दिया",
      "Playing for": "खेल रहे हैं",
      "Time for a short break": "थोड़ा ब्रेक लेने का समय",
      "Last game": "पिछला गेम",
      "No reading": "कोई माप नहीं",
      "Not in a game": "किसी गेम में नहीं",
      "Start a game from your library to see its FPS": "FPS देखने के लिए अपनी लाइब्रेरी से कोई गेम शुरू करें"
    }
  },
  "cs": {
    "catalog": {
      "FPS counter": "Počítadlo FPS",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "Snímková frekvence, doba snímku a 1% low hry v popředí (jen hry z knihovny her), minutový graf, doba hraní a souhrn po ukončení hry (Windows). Vyžaduje Intel PresentMon v %LOCALAPPDATA%\\PhoneBox\\tools a účet ve skupině Performance Log Users (nebo agenta spuštěného jako správce).",
      "Break reminder every (minutes of play, 0 = off)": "Připomenutí přestávky každých (minut hraní, 0 = vypnuto)"
    },
    "panel": {
      "The computer refused it": "Počítač to odmítl",
      "The computer did not answer": "Počítač neodpověděl",
      "Playing for": "Hraješ už",
      "Time for a short break": "Čas na krátkou přestávku",
      "Last game": "Poslední hra",
      "No reading": "Žádné měření",
      "Not in a game": "Nejsi ve hře",
      "Start a game from your library to see its FPS": "Spusť hru z knihovny a uvidíš její FPS"
    }
  },
  "ar": {
    "catalog": {
      "FPS counter": "عدّاد الإطارات",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "معدل الإطارات وزمن الإطار وأدنى 1% للعبة في المقدمة (ألعاب مكتبة الألعاب فقط)، ورسم بياني لدقيقة، ومدة اللعب وملخص عند إغلاق اللعبة (Windows). يتطلب Intel PresentMon في %LOCALAPPDATA%\\PhoneBox\\tools وحسابًا في مجموعة Performance Log Users (أو تشغيل الوكيل كمسؤول).",
      "Break reminder every (minutes of play, 0 = off)": "تذكير بالاستراحة كل (دقائق اللعب، 0 = متوقف)"
    },
    "panel": {
      "The computer refused it": "رفض الكمبيوتر الطلب",
      "The computer did not answer": "لم يستجب الكمبيوتر",
      "Playing for": "تلعب منذ",
      "Time for a short break": "حان وقت استراحة قصيرة",
      "Last game": "آخر لعبة",
      "No reading": "لا توجد قراءة",
      "Not in a game": "لست في لعبة",
      "Start a game from your library to see its FPS": "شغّل لعبة من مكتبتك لترى معدل إطاراتها"
    }
  },
  "zh-Hant": {
    "catalog": {
      "FPS counter": "幀率計數器",
      "Frame rate, frame time and 1% low of the game in front (only games of the Game library), a one-minute graph, play time and a summary when the game closes (Windows). Needs Intel PresentMon in %LOCALAPPDATA%\\PhoneBox\\tools and an account in the Performance Log Users group (or the agent run as administrator).": "前景遊戲的幀率、幀時間與 1% 低幀（僅限遊戲庫中的遊戲）、一分鐘圖表、遊玩時間，以及遊戲關閉後的摘要（Windows）。需要將 Intel PresentMon 放在 %LOCALAPPDATA%\\PhoneBox\\tools，並且帳戶屬於 Performance Log Users 群組（或以系統管理員身分執行代理程式）。",
      "Break reminder every (minutes of play, 0 = off)": "休息提醒間隔（遊玩分鐘數，0 = 關閉）"
    },
    "panel": {
      "The computer refused it": "電腦拒絕了",
      "The computer did not answer": "電腦沒有回應",
      "Playing for": "已遊玩",
      "Time for a short break": "該稍微休息一下了",
      "Last game": "上一個遊戲",
      "No reading": "沒有讀數",
      "Not in a game": "未在遊戲中",
      "Start a game from your library to see its FPS": "從遊戲庫啟動遊戲即可查看幀率"
    }
  }
}));
