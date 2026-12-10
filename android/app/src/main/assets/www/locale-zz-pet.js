'use strict';
// PhoneBox interface translations for the Pet widget: its catalog text, option labels, panel captions and the
// Settings › AI row for its Claude Code hook.
// Loads after locale-zz-night.js and uses its deep merge. See docs/DEVELOPMENT.md for the locale checks.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.pet.hook": "Pet widget",
      "s.pet.hookHint": "Lets the Pet widget react to what Claude Code does (reading, editing, running tests…). Claude Code then runs one short extra command for each tool it uses; the agent reads it on this computer only to pick that state and keeps nothing of it. Off until you install it."
    }
  },
  "tr": {
    "strings": {
      "s.pet.hook": "Evcil hayvan bileşeni",
      "s.pet.hookHint": "Evcil hayvan bileşeninin Claude Code'un ne yaptığına (okuma, düzenleme, test çalıştırma…) tepki vermesini sağlar. Claude Code kullandığı her araç için kısa bir ek komut çalıştırır; ajan bunu yalnızca bu bilgisayarda o durumu seçmek için okur ve hiçbir şeyini saklamaz. Kurana kadar kapalıdır."
    },
    "catalog": {
      "Pet": "Evcil hayvan",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Titreyen, göz kırpan ve yüz ifadeleri yapan balçıktan bir evcil hayvan. Dokunuşuna, yapay zekâ oturumlarına, bilgisayarın yüküne, GitHub CI'a ve müziğe tepki verir.",
      "Eye colour": "Göz rengi",
      "Mouth colour": "Ağız rengi",
      "React to AI sessions": "Yapay zekâ oturumlarına tepki ver",
      "React to the computer's load (CPU, GPU, RAM)": "Bilgisayarın yüküne tepki ver (CPU, GPU, RAM)",
      "High CPU load (%)": "Yüksek CPU yükü (%)",
      "React to GitHub CI": "GitHub CI'a tepki ver",
      "React to AI quotas": "Yapay zekâ kotalarına tepki ver",
      "React to sound playing (music, podcasts, videos)": "Çalan sese tepki ver (müzik, podcast, video)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Şu süreden sonra uyu (sessiz dakika: dokunuş yok, tepki verecek bir şey yok)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Ses çıkar (bir şey olduğunda mırıldanır, dokunulduğunda \"blup\" der)",
      "Sound volume (%)": "Ses düzeyi (%)"
    }
  },
  "de": {
    "strings": {
      "s.pet.hook": "Haustier-Widget",
      "s.pet.hookHint": "Lässt das Haustier-Widget darauf reagieren, was Claude Code tut (lesen, bearbeiten, Tests ausführen…). Claude Code führt dann für jedes verwendete Werkzeug einen kurzen zusätzlichen Befehl aus; der Agent liest ihn nur auf diesem Computer, um diesen Zustand zu wählen, und speichert nichts davon. Aus, bis du ihn installierst."
    },
    "catalog": {
      "Pet": "Haustier",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Ein Schleim-Haustier, das wabbelt, blinzelt und Grimassen zieht. Es reagiert auf deine Berührung sowie auf KI-Sitzungen, die Auslastung des Computers, GitHub CI und Musik.",
      "Eye colour": "Augenfarbe",
      "Mouth colour": "Mundfarbe",
      "React to AI sessions": "Auf KI-Sitzungen reagieren",
      "React to the computer's load (CPU, GPU, RAM)": "Auf die Auslastung des Computers reagieren (CPU, GPU, RAM)",
      "High CPU load (%)": "Hohe CPU-Auslastung (%)",
      "React to GitHub CI": "Auf GitHub CI reagieren",
      "React to AI quotas": "Auf KI-Kontingente reagieren",
      "React to sound playing (music, podcasts, videos)": "Auf laufenden Ton reagieren (Musik, Podcasts, Videos)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Einschlafen nach (ruhigen Minuten: keine Berührung und nichts, worauf es reagiert)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Geräusche machen (ein Brabbeln, wenn etwas passiert, ein Blubb bei Berührung)",
      "Sound volume (%)": "Lautstärke (%)"
    }
  },
  "fr": {
    "strings": {
      "s.pet.hook": "Widget Animal",
      "s.pet.hookHint": "Permet au widget Animal de réagir à ce que fait Claude Code (lecture, modification, exécution des tests…). Claude Code exécute alors une courte commande supplémentaire pour chaque outil utilisé ; l'agent la lit uniquement sur cet ordinateur pour choisir cet état et n'en garde rien. Désactivé tant que vous ne l'installez pas."
    },
    "catalog": {
      "Pet": "Mascotte",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Une mascotte gluante qui tremblote, cligne des yeux et fait des grimaces. Elle réagit à votre toucher, aux sessions d'IA, à la charge de l'ordinateur, à GitHub CI et à la musique.",
      "Eye colour": "Couleur des yeux",
      "Mouth colour": "Couleur de la bouche",
      "React to AI sessions": "Réagir aux sessions d'IA",
      "React to the computer's load (CPU, GPU, RAM)": "Réagir à la charge de l'ordinateur (CPU, GPU, RAM)",
      "High CPU load (%)": "Charge CPU élevée (%)",
      "React to GitHub CI": "Réagir à GitHub CI",
      "React to AI quotas": "Réagir aux quotas d'IA",
      "React to sound playing (music, podcasts, videos)": "Réagir au son en cours (musique, podcasts, vidéos)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "S'endormir après (minutes calmes : aucun toucher et rien à quoi réagir)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Faire des sons (un babil quand il se passe quelque chose, un « bloup » au toucher)",
      "Sound volume (%)": "Volume du son (%)"
    }
  },
  "es": {
    "strings": {
      "s.pet.hook": "Widget Mascota",
      "s.pet.hookHint": "Permite que el widget Mascota reaccione a lo que hace Claude Code (leer, editar, ejecutar pruebas…). Claude Code ejecuta entonces un breve comando adicional por cada herramienta que usa; el agente lo lee solo en este ordenador para elegir ese estado y no guarda nada. Desactivado hasta que lo instales."
    },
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
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Dormirse tras (minutos de calma: sin tocarla y sin nada a lo que reaccionar)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Hacer sonidos (un balbuceo cuando pasa algo, un «blup» al tocarla)",
      "Sound volume (%)": "Volumen del sonido (%)"
    }
  },
  "it": {
    "strings": {
      "s.pet.hook": "Widget Animaletto",
      "s.pet.hookHint": "Permette al widget Animaletto di reagire a ciò che fa Claude Code (lettura, modifica, esecuzione dei test…). Claude Code esegue allora un breve comando in più per ogni strumento che usa; l'agente lo legge solo su questo computer per scegliere quello stato e non ne conserva nulla. Disattivato finché non lo installi."
    },
    "catalog": {
      "Pet": "Mascotte",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Una mascotte gelatinosa che tremola, sbatte le palpebre e fa smorfie. Reagisce al tuo tocco, alle sessioni di IA, al carico del computer, a GitHub CI e alla musica.",
      "Eye colour": "Colore degli occhi",
      "Mouth colour": "Colore della bocca",
      "React to AI sessions": "Reagisci alle sessioni di IA",
      "React to the computer's load (CPU, GPU, RAM)": "Reagisci al carico del computer (CPU, GPU, RAM)",
      "High CPU load (%)": "Carico CPU elevato (%)",
      "React to GitHub CI": "Reagisci a GitHub CI",
      "React to AI quotas": "Reagisci alle quote di IA",
      "React to sound playing (music, podcasts, videos)": "Reagisci all'audio in riproduzione (musica, podcast, video)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Addormentati dopo (minuti tranquilli: nessun tocco e niente a cui reagire)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Emetti suoni (un balbettio quando succede qualcosa, un «blup» al tocco)",
      "Sound volume (%)": "Volume dei suoni (%)"
    }
  },
  "pt": {
    "strings": {
      "s.pet.hook": "Widget Mascote",
      "s.pet.hookHint": "Deixa o widget Mascote reagir ao que o Claude Code faz (ler, editar, correr testes…). O Claude Code passa a correr um pequeno comando extra por cada ferramenta que usa; o agente lê-o só neste computador para escolher esse estado e não guarda nada dele. Desligado até o instalar."
    },
    "catalog": {
      "Pet": "Mascote",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Uma mascote viscosa que treme, pisca os olhos e faz caretas. Reage ao seu toque, às sessões de IA, à carga do computador, ao GitHub CI e à música.",
      "Eye colour": "Cor dos olhos",
      "Mouth colour": "Cor da boca",
      "React to AI sessions": "Reagir às sessões de IA",
      "React to the computer's load (CPU, GPU, RAM)": "Reagir à carga do computador (CPU, GPU, RAM)",
      "High CPU load (%)": "Carga de CPU elevada (%)",
      "React to GitHub CI": "Reagir ao GitHub CI",
      "React to AI quotas": "Reagir às quotas de IA",
      "React to sound playing (music, podcasts, videos)": "Reagir ao som a tocar (música, podcasts, vídeos)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Adormecer após (minutos calmos: sem toque e sem nada a que reagir)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Fazer sons (um balbucio quando algo acontece, um «blup» ao toque)",
      "Sound volume (%)": "Volume do som (%)"
    }
  },
  "pt-BR": {
    "strings": {
      "s.pet.hook": "Widget Mascote",
      "s.pet.hookHint": "Deixa o widget Mascote reagir ao que o Claude Code faz (ler, editar, rodar testes…). O Claude Code passa a rodar um pequeno comando extra para cada ferramenta que usa; o agente o lê só neste computador para escolher esse estado e não guarda nada dele. Desligado até você instalar."
    },
    "catalog": {
      "Pet": "Mascote",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Um mascote gosmento que treme, pisca e faz caretas. Ele reage ao seu toque, às sessões de IA, à carga do computador, ao GitHub CI e à música.",
      "Eye colour": "Cor dos olhos",
      "Mouth colour": "Cor da boca",
      "React to AI sessions": "Reagir às sessões de IA",
      "React to the computer's load (CPU, GPU, RAM)": "Reagir à carga do computador (CPU, GPU, RAM)",
      "High CPU load (%)": "Carga de CPU alta (%)",
      "React to GitHub CI": "Reagir ao GitHub CI",
      "React to AI quotas": "Reagir às cotas de IA",
      "React to sound playing (music, podcasts, videos)": "Reagir ao som tocando (música, podcasts, vídeos)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Dormir depois de (minutos tranquilos: sem toque e sem nada a que reagir)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Fazer sons (um balbucio quando algo acontece, um \"blup\" ao toque)",
      "Sound volume (%)": "Volume do som (%)"
    }
  },
  "ro": {
    "strings": {
      "s.pet.hook": "Widget Animal de companie",
      "s.pet.hookHint": "Permite widgetului Animal de companie să reacționeze la ce face Claude Code (citire, editare, rulare de teste…). Claude Code rulează atunci o scurtă comandă în plus pentru fiecare unealtă folosită; agentul o citește doar pe acest computer ca să aleagă acea stare și nu păstrează nimic din ea. Oprit până îl instalezi."
    },
    "catalog": {
      "Pet": "Animăluț",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Un animăluț din slime care tremură, clipește și face fețe. Reacționează la atingerea ta, la sesiunile AI, la încărcarea computerului, la GitHub CI și la muzică.",
      "Eye colour": "Culoarea ochilor",
      "Mouth colour": "Culoarea gurii",
      "React to AI sessions": "Reacționează la sesiunile AI",
      "React to the computer's load (CPU, GPU, RAM)": "Reacționează la încărcarea computerului (CPU, GPU, RAM)",
      "High CPU load (%)": "Încărcare CPU mare (%)",
      "React to GitHub CI": "Reacționează la GitHub CI",
      "React to AI quotas": "Reacționează la cotele AI",
      "React to sound playing (music, podcasts, videos)": "Reacționează la sunetul redat (muzică, podcasturi, videoclipuri)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Adoarme după (minute liniștite: fără atingere și nimic la care să reacționeze)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Scoate sunete (un gângurit când se întâmplă ceva, un „blup” la atingere)",
      "Sound volume (%)": "Volumul sunetului (%)"
    }
  },
  "nl": {
    "strings": {
      "s.pet.hook": "Huisdier-widget",
      "s.pet.hookHint": "Laat de Huisdier-widget reageren op wat Claude Code doet (lezen, bewerken, tests draaien…). Claude Code voert dan voor elk gebruikt hulpmiddel een kort extra commando uit; de agent leest het alleen op deze computer om die toestand te kiezen en bewaart er niets van. Uit tot je het installeert."
    },
    "catalog": {
      "Pet": "Huisdier",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Een slijmerig huisdier dat wiebelt, knippert en gezichten trekt. Het reageert op je aanraking, op AI-sessies, de belasting van de computer, GitHub CI en muziek.",
      "Eye colour": "Oogkleur",
      "Mouth colour": "Mondkleur",
      "React to AI sessions": "Reageren op AI-sessies",
      "React to the computer's load (CPU, GPU, RAM)": "Reageren op de belasting van de computer (CPU, GPU, RAM)",
      "High CPU load (%)": "Hoge CPU-belasting (%)",
      "React to GitHub CI": "Reageren op GitHub CI",
      "React to AI quotas": "Reageren op AI-quota",
      "React to sound playing (music, podcasts, videos)": "Reageren op geluid dat speelt (muziek, podcasts, video's)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "In slaap vallen na (rustige minuten: geen aanraking en niets om op te reageren)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Geluid maken (gebrabbel als er iets gebeurt, een bloep bij aanraking)",
      "Sound volume (%)": "Geluidsvolume (%)"
    }
  },
  "pl": {
    "strings": {
      "s.pet.hook": "Widżet Zwierzak",
      "s.pet.hookHint": "Pozwala widżetowi Zwierzak reagować na to, co robi Claude Code (czytanie, edycja, uruchamianie testów…). Claude Code uruchamia wtedy krótkie dodatkowe polecenie dla każdego używanego narzędzia; agent odczytuje je tylko na tym komputerze, by wybrać ten stan, i nic z niego nie zachowuje. Wyłączone, dopóki go nie zainstalujesz."
    },
    "catalog": {
      "Pet": "Zwierzak",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Glutowaty zwierzak, który się trzęsie, mruga i robi miny. Reaguje na dotyk, sesje AI, obciążenie komputera, GitHub CI i muzykę.",
      "Eye colour": "Kolor oczu",
      "Mouth colour": "Kolor ust",
      "React to AI sessions": "Reaguj na sesje AI",
      "React to the computer's load (CPU, GPU, RAM)": "Reaguj na obciążenie komputera (CPU, GPU, RAM)",
      "High CPU load (%)": "Wysokie obciążenie CPU (%)",
      "React to GitHub CI": "Reaguj na GitHub CI",
      "React to AI quotas": "Reaguj na limity AI",
      "React to sound playing (music, podcasts, videos)": "Reaguj na odtwarzany dźwięk (muzyka, podcasty, filmy)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Zaśnij po (spokojnych minutach: bez dotyku i bez niczego, na co reaguje)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Wydawaj dźwięki (gaworzenie, gdy coś się dzieje, „blup” po dotknięciu)",
      "Sound volume (%)": "Głośność dźwięku (%)"
    }
  },
  "ru": {
    "strings": {
      "s.pet.hook": "Виджет «Питомец»",
      "s.pet.hookHint": "Позволяет виджету «Питомец» реагировать на то, что делает Claude Code (читает, редактирует, запускает тесты…). Claude Code тогда выполняет короткую дополнительную команду для каждого используемого инструмента; агент читает её только на этом компьютере, чтобы выбрать это состояние, и ничего из неё не хранит. Выключено, пока вы его не установите."
    },
    "catalog": {
      "Pet": "Питомец",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Питомец-слайм, который колышется, моргает и строит рожицы. Он реагирует на ваше касание, на сеансы ИИ, нагрузку компьютера, GitHub CI и музыку.",
      "Eye colour": "Цвет глаз",
      "Mouth colour": "Цвет рта",
      "React to AI sessions": "Реагировать на сеансы ИИ",
      "React to the computer's load (CPU, GPU, RAM)": "Реагировать на нагрузку компьютера (CPU, GPU, RAM)",
      "High CPU load (%)": "Высокая нагрузка CPU (%)",
      "React to GitHub CI": "Реагировать на GitHub CI",
      "React to AI quotas": "Реагировать на квоты ИИ",
      "React to sound playing (music, podcasts, videos)": "Реагировать на звук (музыка, подкасты, видео)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Засыпать через (минут покоя: без касаний и без поводов для реакции)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Издавать звуки (лепет, когда что-то происходит, «бульк» при касании)",
      "Sound volume (%)": "Громкость звука (%)"
    }
  },
  "el": {
    "strings": {
      "s.pet.hook": "Γραφικό στοιχείο Κατοικίδιο",
      "s.pet.hookHint": "Επιτρέπει στο Κατοικίδιο να αντιδρά σε ό,τι κάνει το Claude Code (ανάγνωση, επεξεργασία, εκτέλεση δοκιμών…). Το Claude Code εκτελεί τότε μια σύντομη επιπλέον εντολή για κάθε εργαλείο που χρησιμοποιεί· ο πράκτορας τη διαβάζει μόνο σε αυτόν τον υπολογιστή για να επιλέξει αυτή την κατάσταση και δεν κρατά τίποτα. Ανενεργό μέχρι να το εγκαταστήσετε."
    },
    "catalog": {
      "Pet": "Κατοικίδιο",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Ένα κατοικίδιο από γλίτσα που κουνιέται, ανοιγοκλείνει τα μάτια και κάνει γκριμάτσες. Αντιδρά στο άγγιγμά σας, στις συνεδρίες ΤΝ, στο φορτίο του υπολογιστή, στο GitHub CI και στη μουσική.",
      "Eye colour": "Χρώμα ματιών",
      "Mouth colour": "Χρώμα στόματος",
      "React to AI sessions": "Αντίδραση στις συνεδρίες ΤΝ",
      "React to the computer's load (CPU, GPU, RAM)": "Αντίδραση στο φορτίο του υπολογιστή (CPU, GPU, RAM)",
      "High CPU load (%)": "Υψηλό φορτίο CPU (%)",
      "React to GitHub CI": "Αντίδραση στο GitHub CI",
      "React to AI quotas": "Αντίδραση στα όρια ΤΝ",
      "React to sound playing (music, podcasts, videos)": "Αντίδραση στον ήχο που παίζει (μουσική, podcast, βίντεο)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Ύπνος μετά από (ήσυχα λεπτά: χωρίς άγγιγμα και χωρίς κάτι για να αντιδράσει)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Να βγάζει ήχους (ένα μουρμουρητό όταν συμβαίνει κάτι, ένα «μπλουπ» στο άγγιγμα)",
      "Sound volume (%)": "Ένταση ήχου (%)"
    }
  },
  "vi": {
    "strings": {
      "s.pet.hook": "Tiện ích Thú cưng",
      "s.pet.hookHint": "Cho tiện ích Thú cưng phản ứng với việc Claude Code đang làm (đọc, sửa, chạy kiểm thử…). Khi đó Claude Code chạy thêm một lệnh ngắn cho mỗi công cụ nó dùng; tác tử chỉ đọc lệnh đó trên máy tính này để chọn trạng thái và không lưu gì. Tắt cho đến khi bạn cài đặt."
    },
    "catalog": {
      "Pet": "Thú cưng",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Một thú cưng chất nhờn biết rung rinh, chớp mắt và làm mặt. Nó phản ứng khi bạn chạm, với các phiên AI, mức tải của máy tính, GitHub CI và âm nhạc.",
      "Eye colour": "Màu mắt",
      "Mouth colour": "Màu miệng",
      "React to AI sessions": "Phản ứng với các phiên AI",
      "React to the computer's load (CPU, GPU, RAM)": "Phản ứng với mức tải của máy tính (CPU, GPU, RAM)",
      "High CPU load (%)": "Tải CPU cao (%)",
      "React to GitHub CI": "Phản ứng với GitHub CI",
      "React to AI quotas": "Phản ứng với hạn mức AI",
      "React to sound playing (music, podcasts, videos)": "Phản ứng với âm thanh đang phát (nhạc, podcast, video)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Ngủ sau (số phút yên tĩnh: không chạm và không có gì để phản ứng)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Phát âm thanh (bập bẹ khi có chuyện xảy ra, kêu \"bụp\" khi chạm)",
      "Sound volume (%)": "Âm lượng (%)"
    }
  },
  "zh": {
    "strings": {
      "s.pet.hook": "宠物小组件",
      "s.pet.hookHint": "让宠物小组件对 Claude Code 正在做的事作出反应（读取、编辑、运行测试……）。此后 Claude Code 每使用一个工具都会多运行一条简短命令；代理只在这台电脑上读取它以选择对应状态，不保存任何内容。安装前保持关闭。"
    },
    "catalog": {
      "Pet": "宠物",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "一只会晃动、眨眼、做表情的史莱姆宠物。它会对你的触摸、AI 会话、电脑负载、GitHub CI 和音乐做出反应。",
      "Eye colour": "眼睛颜色",
      "Mouth colour": "嘴巴颜色",
      "React to AI sessions": "对 AI 会话做出反应",
      "React to the computer's load (CPU, GPU, RAM)": "对电脑负载做出反应（CPU、GPU、RAM）",
      "High CPU load (%)": "CPU 高负载 (%)",
      "React to GitHub CI": "对 GitHub CI 做出反应",
      "React to AI quotas": "对 AI 配额做出反应",
      "React to sound playing (music, podcasts, videos)": "对正在播放的声音做出反应（音乐、播客、视频）",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "多久后入睡（安静的分钟数：没有触摸，也没有需要反应的事）",
      "Make sounds (a babble when something happens, a bloop on a tap)": "发出声音（有事发生时咿咿呀呀，被触摸时“啵”一声）",
      "Sound volume (%)": "音量 (%)"
    }
  },
  "ja": {
    "strings": {
      "s.pet.hook": "ペットウィジェット",
      "s.pet.hookHint": "ペットウィジェットが Claude Code の動作（読み込み、編集、テスト実行など）に反応するようにします。Claude Code はツールを使うたびに短い追加コマンドを実行します。エージェントはこのパソコン上で状態を選ぶためだけにそれを読み、何も保存しません。インストールするまでオフです。"
    },
    "catalog": {
      "Pet": "ペット",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "ぷるぷる揺れて、まばたきし、表情を変えるスライムのペット。タッチ、AI セッション、コンピューターの負荷、GitHub CI、音楽に反応します。",
      "Eye colour": "目の色",
      "Mouth colour": "口の色",
      "React to AI sessions": "AI セッションに反応する",
      "React to the computer's load (CPU, GPU, RAM)": "コンピューターの負荷に反応する（CPU、GPU、RAM）",
      "High CPU load (%)": "CPU 高負荷 (%)",
      "React to GitHub CI": "GitHub CI に反応する",
      "React to AI quotas": "AI のクォータに反応する",
      "React to sound playing (music, podcasts, videos)": "再生中の音に反応する（音楽、ポッドキャスト、動画）",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "眠るまでの時間（静かな分数：タッチも反応することもない）",
      "Make sounds (a babble when something happens, a bloop on a tap)": "音を出す（何か起きたときにおしゃべりし、タッチすると「ぷるん」と鳴る）",
      "Sound volume (%)": "音量 (%)"
    }
  },
  "ko": {
    "strings": {
      "s.pet.hook": "펫 위젯",
      "s.pet.hookHint": "펫 위젯이 Claude Code가 하는 일(읽기, 편집, 테스트 실행 등)에 반응하게 합니다. 그러면 Claude Code는 도구를 사용할 때마다 짧은 추가 명령을 실행하며, 에이전트는 이 컴퓨터에서 상태를 고르는 데만 그것을 읽고 아무것도 저장하지 않습니다. 설치하기 전까지는 꺼져 있습니다."
    },
    "catalog": {
      "Pet": "펫",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "흔들리고, 눈을 깜빡이고, 표정을 짓는 슬라임 펫. 터치, AI 세션, 컴퓨터 부하, GitHub CI, 음악에 반응합니다.",
      "Eye colour": "눈 색상",
      "Mouth colour": "입 색상",
      "React to AI sessions": "AI 세션에 반응",
      "React to the computer's load (CPU, GPU, RAM)": "컴퓨터 부하에 반응 (CPU, GPU, RAM)",
      "High CPU load (%)": "높은 CPU 부하 (%)",
      "React to GitHub CI": "GitHub CI에 반응",
      "React to AI quotas": "AI 할당량에 반응",
      "React to sound playing (music, podcasts, videos)": "재생 중인 소리에 반응 (음악, 팟캐스트, 동영상)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "잠들기까지 (조용한 분: 터치도 반응할 일도 없음)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "소리 내기 (무슨 일이 생기면 옹알이, 터치하면 '뽀용')",
      "Sound volume (%)": "소리 크기 (%)"
    }
  },
  "id": {
    "strings": {
      "s.pet.hook": "Widget Peliharaan",
      "s.pet.hookHint": "Membuat widget Peliharaan bereaksi terhadap apa yang dilakukan Claude Code (membaca, mengedit, menjalankan tes…). Claude Code lalu menjalankan satu perintah tambahan singkat untuk setiap alat yang dipakainya; agen membacanya hanya di komputer ini untuk memilih keadaan itu dan tidak menyimpan apa pun. Mati sampai Anda memasangnya."
    },
    "catalog": {
      "Pet": "Peliharaan",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Peliharaan slime yang bergoyang, berkedip, dan berekspresi. Ia bereaksi terhadap sentuhanmu, sesi AI, beban komputer, GitHub CI, dan musik.",
      "Eye colour": "Warna mata",
      "Mouth colour": "Warna mulut",
      "React to AI sessions": "Bereaksi terhadap sesi AI",
      "React to the computer's load (CPU, GPU, RAM)": "Bereaksi terhadap beban komputer (CPU, GPU, RAM)",
      "High CPU load (%)": "Beban CPU tinggi (%)",
      "React to GitHub CI": "Bereaksi terhadap GitHub CI",
      "React to AI quotas": "Bereaksi terhadap kuota AI",
      "React to sound playing (music, podcasts, videos)": "Bereaksi terhadap suara yang diputar (musik, podcast, video)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Tertidur setelah (menit tenang: tanpa sentuhan dan tanpa hal untuk ditanggapi)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Bersuara (celoteh saat ada kejadian, bunyi \"blup\" saat disentuh)",
      "Sound volume (%)": "Volume suara (%)"
    }
  },
  "th": {
    "strings": {
      "s.pet.hook": "วิดเจ็ตสัตว์เลี้ยง",
      "s.pet.hookHint": "ให้วิดเจ็ตสัตว์เลี้ยงตอบสนองต่อสิ่งที่ Claude Code กำลังทำ (อ่าน แก้ไข รันการทดสอบ…) จากนั้น Claude Code จะรันคำสั่งสั้น ๆ เพิ่มหนึ่งคำสั่งทุกครั้งที่ใช้เครื่องมือ เอเจนต์อ่านคำสั่งนั้นบนคอมพิวเตอร์เครื่องนี้เพื่อเลือกสถานะเท่านั้นและไม่เก็บอะไรไว้ ปิดอยู่จนกว่าคุณจะติดตั้ง"
    },
    "catalog": {
      "Pet": "สัตว์เลี้ยง",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "สัตว์เลี้ยงสไลม์ที่ดุ๊กดิ๊ก กะพริบตา และทำหน้าตาได้ มันตอบสนองต่อการแตะของคุณ เซสชัน AI ภาระของคอมพิวเตอร์ GitHub CI และเพลง",
      "Eye colour": "สีตา",
      "Mouth colour": "สีปาก",
      "React to AI sessions": "ตอบสนองต่อเซสชัน AI",
      "React to the computer's load (CPU, GPU, RAM)": "ตอบสนองต่อภาระของคอมพิวเตอร์ (CPU, GPU, RAM)",
      "High CPU load (%)": "ภาระ CPU สูง (%)",
      "React to GitHub CI": "ตอบสนองต่อ GitHub CI",
      "React to AI quotas": "ตอบสนองต่อโควตา AI",
      "React to sound playing (music, podcasts, videos)": "ตอบสนองต่อเสียงที่กำลังเล่น (เพลง พอดแคสต์ วิดีโอ)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "หลับหลังจาก (นาทีที่เงียบ: ไม่มีการแตะและไม่มีอะไรให้ตอบสนอง)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "ส่งเสียง (พึมพำเมื่อมีเรื่องเกิดขึ้น และดัง \"บลุ๊บ\" เมื่อแตะ)",
      "Sound volume (%)": "ระดับเสียง (%)"
    }
  },
  "uk": {
    "strings": {
      "s.pet.hook": "Віджет «Улюбленець»",
      "s.pet.hookHint": "Дає змогу віджету «Улюбленець» реагувати на те, що робить Claude Code (читає, редагує, запускає тести…). Claude Code тоді виконує коротку додаткову команду для кожного інструмента, яким користується; агент читає її лише на цьому комп'ютері, щоб вибрати цей стан, і нічого з неї не зберігає. Вимкнено, доки ви його не встановите."
    },
    "catalog": {
      "Pet": "Улюбленець",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Улюбленець-слайм, який хитається, кліпає та корчить пики. Він реагує на ваш дотик, на сеанси ШІ, навантаження комп'ютера, GitHub CI і музику.",
      "Eye colour": "Колір очей",
      "Mouth colour": "Колір рота",
      "React to AI sessions": "Реагувати на сеанси ШІ",
      "React to the computer's load (CPU, GPU, RAM)": "Реагувати на навантаження комп'ютера (CPU, GPU, RAM)",
      "High CPU load (%)": "Високе навантаження CPU (%)",
      "React to GitHub CI": "Реагувати на GitHub CI",
      "React to AI quotas": "Реагувати на квоти ШІ",
      "React to sound playing (music, podcasts, videos)": "Реагувати на звук (музика, подкасти, відео)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Засинати через (хвилин спокою: без дотиків і без приводів для реакції)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Видавати звуки (белькіт, коли щось стається, «бульк» від дотику)",
      "Sound volume (%)": "Гучність звуку (%)"
    }
  },
  "hi": {
    "strings": {
      "s.pet.hook": "पालतू विजेट",
      "s.pet.hookHint": "पालतू विजेट को Claude Code के काम (पढ़ना, संपादित करना, टेस्ट चलाना…) पर प्रतिक्रिया देने देता है। तब Claude Code हर इस्तेमाल किए गए टूल के लिए एक छोटा अतिरिक्त कमांड चलाता है; एजेंट उसे केवल इसी कंप्यूटर पर वह स्थिति चुनने के लिए पढ़ता है और कुछ भी सहेजता नहीं। इंस्टॉल करने तक बंद रहता है।"
    },
    "catalog": {
      "Pet": "पालतू",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "एक स्लाइम पालतू जो हिलता-डुलता है, पलकें झपकाता है और चेहरे बनाता है। यह आपके स्पर्श, AI सत्रों, कंप्यूटर के लोड, GitHub CI और संगीत पर प्रतिक्रिया देता है।",
      "Eye colour": "आँखों का रंग",
      "Mouth colour": "मुँह का रंग",
      "React to AI sessions": "AI सत्रों पर प्रतिक्रिया दें",
      "React to the computer's load (CPU, GPU, RAM)": "कंप्यूटर के लोड पर प्रतिक्रिया दें (CPU, GPU, RAM)",
      "High CPU load (%)": "ऊँचा CPU लोड (%)",
      "React to GitHub CI": "GitHub CI पर प्रतिक्रिया दें",
      "React to AI quotas": "AI कोटा पर प्रतिक्रिया दें",
      "React to sound playing (music, podcasts, videos)": "चल रही आवाज़ पर प्रतिक्रिया दें (संगीत, पॉडकास्ट, वीडियो)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "इसके बाद सो जाए (शांत मिनट: न स्पर्श, न प्रतिक्रिया देने को कुछ)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "आवाज़ें निकाले (कुछ होने पर बड़बड़ाहट, छूने पर \"ब्लप\")",
      "Sound volume (%)": "आवाज़ का स्तर (%)"
    }
  },
  "cs": {
    "strings": {
      "s.pet.hook": "Widget Mazlíček",
      "s.pet.hookHint": "Umožní widgetu Mazlíček reagovat na to, co dělá Claude Code (čtení, úpravy, spouštění testů…). Claude Code pak pro každý použitý nástroj spustí krátký příkaz navíc; agent ho čte jen na tomto počítači, aby vybral daný stav, a nic z něj neukládá. Vypnuto, dokud ho nenainstalujete."
    },
    "catalog": {
      "Pet": "Mazlíček",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "Slizový mazlíček, který se vlní, mrká a dělá obličeje. Reaguje na dotek, na relace AI, zatížení počítače, GitHub CI a hudbu.",
      "Eye colour": "Barva očí",
      "Mouth colour": "Barva úst",
      "React to AI sessions": "Reagovat na relace AI",
      "React to the computer's load (CPU, GPU, RAM)": "Reagovat na zatížení počítače (CPU, GPU, RAM)",
      "High CPU load (%)": "Vysoké zatížení CPU (%)",
      "React to GitHub CI": "Reagovat na GitHub CI",
      "React to AI quotas": "Reagovat na kvóty AI",
      "React to sound playing (music, podcasts, videos)": "Reagovat na přehrávaný zvuk (hudba, podcasty, videa)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "Usnout po (klidných minutách: bez doteku a bez ničeho, na co reagovat)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "Vydávat zvuky (žvatlání, když se něco stane, „blup“ při doteku)",
      "Sound volume (%)": "Hlasitost zvuku (%)"
    }
  },
  "ar": {
    "strings": {
      "s.pet.hook": "أداة الحيوان الأليف",
      "s.pet.hookHint": "تتيح لأداة الحيوان الأليف أن تتفاعل مع ما يفعله Claude Code (القراءة، التعديل، تشغيل الاختبارات…). عندها يشغّل Claude Code أمرًا إضافيًا قصيرًا لكل أداة يستخدمها؛ ويقرؤه الوكيل على هذا الكمبيوتر فقط لاختيار تلك الحالة ولا يحتفظ بشيء منه. متوقفة حتى تثبّتها."
    },
    "catalog": {
      "Pet": "حيوان أليف",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "حيوان أليف لزج يتمايل ويرمش ويغيّر تعابير وجهه. يتفاعل مع لمستك ومع جلسات الذكاء الاصطناعي وحمل الحاسوب وGitHub CI والموسيقى.",
      "Eye colour": "لون العينين",
      "Mouth colour": "لون الفم",
      "React to AI sessions": "التفاعل مع جلسات الذكاء الاصطناعي",
      "React to the computer's load (CPU, GPU, RAM)": "التفاعل مع حمل الحاسوب (CPU وGPU وRAM)",
      "High CPU load (%)": "حمل CPU مرتفع (%)",
      "React to GitHub CI": "التفاعل مع GitHub CI",
      "React to AI quotas": "التفاعل مع حصص الذكاء الاصطناعي",
      "React to sound playing (music, podcasts, videos)": "التفاعل مع الصوت المشغَّل (موسيقى، بودكاست، فيديو)",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "النوم بعد (دقائق هادئة: دون لمس ودون ما يتفاعل معه)",
      "Make sounds (a babble when something happens, a bloop on a tap)": "إصدار أصوات (ثرثرة عند حدوث شيء، و«بلوب» عند اللمس)",
      "Sound volume (%)": "مستوى الصوت (%)"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.pet.hook": "寵物小工具",
      "s.pet.hookHint": "讓寵物小工具對 Claude Code 正在做的事作出反應（讀取、編輯、執行測試……）。之後 Claude Code 每使用一個工具都會多執行一條簡短指令；代理只在這台電腦上讀取它以選擇對應狀態，不保存任何內容。安裝前保持關閉。"
    },
    "catalog": {
      "Pet": "寵物",
      "A slime pet that wobbles, blinks and pulls faces. It reacts to your touch, and to AI sessions, the computer's load, GitHub CI and music.": "一隻會晃動、眨眼、做表情的史萊姆寵物。牠會對你的觸碰、AI 工作階段、電腦負載、GitHub CI 和音樂做出反應。",
      "Eye colour": "眼睛顏色",
      "Mouth colour": "嘴巴顏色",
      "React to AI sessions": "對 AI 工作階段做出反應",
      "React to the computer's load (CPU, GPU, RAM)": "對電腦負載做出反應（CPU、GPU、RAM）",
      "High CPU load (%)": "CPU 高負載 (%)",
      "React to GitHub CI": "對 GitHub CI 做出反應",
      "React to AI quotas": "對 AI 配額做出反應",
      "React to sound playing (music, podcasts, videos)": "對正在播放的聲音做出反應（音樂、Podcast、影片）",
      "Fall asleep after (quiet minutes: no tap and nothing to react to)": "多久後入睡（安靜的分鐘數：沒有觸碰，也沒有需要反應的事）",
      "Make sounds (a babble when something happens, a bloop on a tap)": "發出聲音（有事發生時咿咿呀呀，被觸碰時「啵」一聲）",
      "Sound volume (%)": "音量 (%)"
    }
  }
}));
