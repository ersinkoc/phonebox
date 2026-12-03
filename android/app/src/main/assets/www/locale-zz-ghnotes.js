// PhoneBox interface translations for the GitHub widget's notification list. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files.
function pbGhNotesMerge(prev, extra) {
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
window.PhoneBoxLocaleData = Object.assign(pbGhNotesMerge(window.PhoneBoxLocaleData || {}, {
  "tr": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Okunmamış bildirimleri listele (başlıkları, özel depolardan olanlar dahil)"
    }
  },
  "de": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Ungelesene Benachrichtigungen auflisten (ihre Titel, auch aus privaten Repositorys)"
    }
  },
  "fr": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Lister les notifications non lues (leurs titres, y compris depuis des dépôts privés)"
    }
  },
  "es": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Mostrar las notificaciones sin leer (sus títulos, también de repositorios privados)"
    }
  },
  "it": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Elenca le notifiche non lette (i titoli, anche da repository privati)"
    }
  },
  "pt": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Listar as notificações por ler (os títulos, também de repositórios privados)"
    }
  },
  "pt-BR": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Listar as notificações não lidas (os títulos, também de repositórios privados)"
    }
  },
  "ro": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Afișează notificările necitite (titlurile, inclusiv din depozite private)"
    }
  },
  "nl": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Ongelezen meldingen tonen (hun titels, ook uit privérepository's)"
    }
  },
  "pl": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Pokazuj nieprzeczytane powiadomienia (ich tytuły, także z prywatnych repozytoriów)"
    }
  },
  "ru": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Показывать непрочитанные уведомления (их заголовки, в том числе из приватных репозиториев)"
    }
  },
  "el": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Λίστα με τις μη αναγνωσμένες ειδοποιήσεις (οι τίτλοι τους, και από ιδιωτικά αποθετήρια)"
    }
  },
  "vi": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Liệt kê thông báo chưa đọc (tiêu đề của chúng, kể cả từ kho riêng tư)"
    }
  },
  "zh": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "列出未读通知（显示标题，包括私有仓库的通知）"
    }
  },
  "ja": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "未読の通知を一覧表示（タイトルを含む。プライベートリポジトリのものも）"
    }
  },
  "ko": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "읽지 않은 알림 목록 표시(제목 포함, 비공개 저장소의 알림도)"
    }
  },
  "id": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Tampilkan notifikasi yang belum dibaca (judulnya, termasuk dari repositori privat)"
    }
  },
  "th": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "แสดงรายการการแจ้งเตือนที่ยังไม่ได้อ่าน (ชื่อเรื่อง รวมถึงจากรีโพสิทอรีส่วนตัว)"
    }
  },
  "uk": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Показувати непрочитані сповіщення (їхні заголовки, зокрема з приватних репозиторіїв)"
    }
  },
  "hi": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "अपठित सूचनाओं की सूची दिखाएँ (उनके शीर्षक, निजी रिपॉज़िटरी से भी)"
    }
  },
  "cs": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "Vypsat nepřečtená oznámení (jejich názvy, i ze soukromých repozitářů)"
    }
  },
  "ar": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "عرض الإشعارات غير المقروءة (عناوينها، بما فيها من المستودعات الخاصة)"
    }
  },
  "zh-Hant": {
    "catalog": {
      "List the unread notifications (their titles, also from private repositories)": "列出未讀通知（顯示標題，包括私有儲存庫的通知）"
    }
  }
}));
