// PhoneBox interface translations for the "night" rule action. See docs/DEVELOPMENT.md for the locale checks.
// Merged deeply into the other packs: a plain top-level assign would replace whole language entries, and this file
// loads last among the locale-*.js files (check-release.py parses the literal below).
function pbNightMerge(prev, extra) {
  // into the dictionaries as they are: copying them for each of some 150 packs took most of the panel's start
  for (const [lang, pack] of Object.entries(extra)) {
    const into = prev[lang] || (prev[lang] = {});
    for (const part of ['strings', 'catalog', 'panel']) if (pack[part]) into[part] = Object.assign(into[part] || {}, pack[part]);
  }
  return prev;
}
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.r.onlyWhileNight": "Only while it lasts (then the night screen turns off)",
      "s.r.screenOff": "Also turn the phone's screen off (the phone chosen in Phone to use, over USB)",
      "s.r.sn.then.nightOff": "show the night screen and turn the phone's screen off"
    }
  },
  "tr": {
    "strings": {
      "s.r.onlyWhileNight": "Yalnızca sürdüğü sürece (sonra gece ekranı kapanır)",
      "s.r.screenOff": "Telefonun ekranını da kapat (Kullanılacak telefon'da seçilen telefon, USB üzerinden)",
      "s.r.sn.then.nightOff": "gece ekranını göster ve telefonun ekranını kapat"
    },
    "catalog": {
      "show the night screen": "gece ekranını göster",
      "🌑 Away → night screen": "🌑 Uzakta → gece ekranı"
    }
  },
  "de": {
    "strings": {
      "s.r.onlyWhileNight": "Nur solange es dauert (dann geht der Nachtbildschirm aus)",
      "s.r.screenOff": "Auch den Bildschirm des Telefons ausschalten (das gewählte Telefon, über USB)",
      "s.r.sn.then.nightOff": "den Nachtbildschirm anzeigen und den Bildschirm des Telefons ausschalten"
    },
    "catalog": {
      "show the night screen": "Den Nachtbildschirm anzeigen",
      "🌑 Away → night screen": "🌑 Abwesend → Nachtbildschirm"
    }
  },
  "fr": {
    "strings": {
      "s.r.onlyWhileNight": "Seulement tant que cela dure (puis l'écran de nuit se coupe)",
      "s.r.screenOff": "Éteindre aussi l'écran du téléphone (le téléphone choisi, par USB)",
      "s.r.sn.then.nightOff": "afficher l'écran de nuit et éteindre l'écran du téléphone"
    },
    "catalog": {
      "show the night screen": "afficher l'écran de nuit",
      "🌑 Away → night screen": "🌑 Absent → écran de nuit"
    }
  },
  "es": {
    "strings": {
      "s.r.onlyWhileNight": "Solo mientras dure (después se apaga la pantalla nocturna)",
      "s.r.screenOff": "Apagar también la pantalla del teléfono (el teléfono elegido, por USB)",
      "s.r.sn.then.nightOff": "mostrar la pantalla nocturna y apagar la pantalla del teléfono"
    },
    "catalog": {
      "show the night screen": "Mostrar la pantalla nocturna",
      "🌑 Away → night screen": "🌑 Ausente → pantalla nocturna"
    }
  },
  "it": {
    "strings": {
      "s.r.onlyWhileNight": "Solo finché dura (poi lo schermo notturno si spegne)",
      "s.r.screenOff": "Spegni anche lo schermo del telefono (il telefono scelto, via USB)",
      "s.r.sn.then.nightOff": "mostrare la schermata notturna e spegnere lo schermo del telefono"
    },
    "catalog": {
      "show the night screen": "Mostra la schermata notturna",
      "🌑 Away → night screen": "🌑 Assente → schermata notturna"
    }
  },
  "pt": {
    "strings": {
      "s.r.onlyWhileNight": "Apenas enquanto dura (depois a tela noturna desliga)",
      "s.r.screenOff": "Desligar também o ecrã do telemóvel (o telemóvel escolhido, por USB)",
      "s.r.sn.then.nightOff": "mostrar a tela noturna e desligar o ecrã do telemóvel"
    },
    "catalog": {
      "show the night screen": "Mostrar a tela noturna",
      "🌑 Away → night screen": "🌑 Ausente → tela noturna"
    }
  },
  "pt-BR": {
    "strings": {
      "s.r.onlyWhileNight": "Apenas enquanto durar (depois a tela noturna desliga)",
      "s.r.screenOff": "Desligar também a tela do celular (o celular escolhido, por USB)",
      "s.r.sn.then.nightOff": "mostrar a tela noturna e desligar a tela do celular"
    },
    "catalog": {
      "show the night screen": "Mostrar a tela noturna",
      "🌑 Away → night screen": "🌑 Ausente → tela noturna"
    }
  },
  "nl": {
    "strings": {
      "s.r.onlyWhileNight": "Alleen zolang het duurt (dan gaat het nachtscherm uit)",
      "s.r.screenOff": "Ook het scherm van de telefoon uitzetten (de gekozen telefoon, via USB)",
      "s.r.sn.then.nightOff": "toon het nachtscherm en zet het scherm van de telefoon uit"
    },
    "catalog": {
      "show the night screen": "Het nachtscherm tonen",
      "🌑 Away → night screen": "🌑 Afwezig → nachtscherm"
    }
  },
  "pl": {
    "strings": {
      "s.r.onlyWhileNight": "Tylko dopóki trwa (wtedy wyłącza się ekran nocny)",
      "s.r.screenOff": "Wyłącz też ekran telefonu (wybrany telefon, przez USB)",
      "s.r.sn.then.nightOff": "pokaż ekran nocny i wyłącz ekran telefonu"
    },
    "catalog": {
      "show the night screen": "Pokaż ekran nocny",
      "🌑 Away → night screen": "🌑 Nieobecny → ekran nocny"
    }
  },
  "ru": {
    "strings": {
      "s.r.onlyWhileNight": "Только пока оно длится (затем ночной экран отключается)",
      "s.r.screenOff": "Также выключать экран телефона (выбранный телефон, по USB)",
      "s.r.sn.then.nightOff": "показать ночной экран и выключить экран телефона"
    },
    "catalog": {
      "show the night screen": "показать ночной экран",
      "🌑 Away → night screen": "🌑 Отошел → ночной экран"
    }
  },
  "el": {
    "strings": {
      "s.r.onlyWhileNight": "Μόνο όσο διαρκεί (μετά σβήνει η νυχτερινή οθόνη)",
      "s.r.screenOff": "Σβήσιμο και της οθόνης του τηλεφώνου (το επιλεγμένο τηλέφωνο, μέσω USB)",
      "s.r.sn.then.nightOff": "εμφάνιση της νυχτερινής οθόνης και σβήσιμο της οθόνης του τηλεφώνου"
    },
    "catalog": {
      "show the night screen": "εμφάνιση της νυχτερινής οθόνης",
      "🌑 Away → night screen": "🌑 Μακριά → νυχτερινή οθόνη"
    }
  },
  "vi": {
    "strings": {
      "s.r.onlyWhileNight": "Chỉ trong lúc điều kiện đúng (rồi tắt màn hình đêm)",
      "s.r.screenOff": "Tắt cả màn hình điện thoại (điện thoại đã chọn, qua USB)",
      "s.r.sn.then.nightOff": "hiện màn hình ban đêm và tắt màn hình điện thoại"
    },
    "catalog": {
      "show the night screen": "hiện màn hình đêm",
      "🌑 Away → night screen": "🌑 Vắng mặt → màn hình đêm"
    }
  },
  "zh": {
    "strings": {
      "s.r.onlyWhileNight": "只在它持续的时间内(然后夜屏关闭)",
      "s.r.screenOff": "同时关闭手机屏幕（所选手机，通过 USB）",
      "s.r.sn.then.nightOff": "显示夜间屏幕并关闭手机屏幕"
    },
    "catalog": {
      "show the night screen": "显示夜间屏幕",
      "🌑 Away → night screen": "🌑 离开 → 夜间屏幕"
    }
  },
  "ja": {
    "strings": {
      "s.r.onlyWhileNight": "持続する間のみ (その後夜間画面はオフに)",
      "s.r.screenOff": "スマホの画面もオフにする（選択したスマホ、USB 経由）",
      "s.r.sn.then.nightOff": "ナイト画面を表示してスマホの画面をオフにする"
    },
    "catalog": {
      "show the night screen": "夜間画面を表示",
      "🌑 Away → night screen": "🌑 不在 → 夜間画面"
    }
  },
  "ko": {
    "strings": {
      "s.r.onlyWhileNight": "규칙이 활성화된 동안만 적용(종료 시 야간 화면 끄기)",
      "s.r.screenOff": "휴대폰 화면도 끄기(선택한 휴대폰, USB 연결)",
      "s.r.sn.then.nightOff": "야간 화면을 표시하고 휴대폰 화면을 끕니다"
    },
    "catalog": {
      "show the night screen": "야간 화면 표시",
      "🌑 Away → night screen": "🌑 자리 비움 → 야간 화면"
    }
  },
  "id": {
    "strings": {
      "s.r.onlyWhileNight": "Hanya selama itu bertahan (lalu layar malam mati)",
      "s.r.screenOff": "Matikan juga layar ponsel (ponsel yang dipilih, lewat USB)",
      "s.r.sn.then.nightOff": "tampilkan layar malam dan matikan layar ponsel"
    },
    "catalog": {
      "show the night screen": "Tampilkan layar malam",
      "🌑 Away → night screen": "🌑 Tidak ada → layar malam"
    }
  },
  "th": {
    "strings": {
      "s.r.onlyWhileNight": "ใช้ได้เฉพาะในระยะเวลาที่มันอยู่ (แล้วปิดหน้าจอนอน)",
      "s.r.screenOff": "ปิดหน้าจอโทรศัพท์ด้วย (โทรศัพท์ที่เลือก ผ่าน USB)",
      "s.r.sn.then.nightOff": "แสดงหน้าจอกลางคืนและปิดหน้าจอโทรศัพท์"
    },
    "catalog": {
      "show the night screen": "แสดงหน้าจอนอน",
      "🌑 Away → night screen": "🌑 ไม่อยู่ → หน้าจอนอน"
    }
  },
  "uk": {
    "strings": {
      "s.r.onlyWhileNight": "Тільки доки триває (потім вимикається нічний екран)",
      "s.r.screenOff": "Також вимикати екран телефона (вибраний телефон, через USB)",
      "s.r.sn.then.nightOff": "показати нічний екран і вимкнути екран телефона"
    },
    "catalog": {
      "show the night screen": "показати нічний екран",
      "🌑 Away → night screen": "🌑 Відійшов → нічний екран"
    }
  },
  "hi": {
    "strings": {
      "s.r.onlyWhileNight": "सिर्फ जब तक यह चलता है (तब रात्रि स्क्रीन बंद हो जाती है)",
      "s.r.screenOff": "फ़ोन की स्क्रीन भी बंद करें (चुना हुआ फ़ोन, USB से)",
      "s.r.sn.then.nightOff": "नाइट स्क्रीन दिखाई जाती है और फ़ोन की स्क्रीन बंद की जाती है"
    },
    "catalog": {
      "show the night screen": "रात्रि स्क्रीन दिखाएँ",
      "🌑 Away → night screen": "🌑 दूर → रात्रि स्क्रीन"
    }
  },
  "cs": {
    "strings": {
      "s.r.onlyWhileNight": "Jen dokud trvá (pak se vypne noční obrazovka)",
      "s.r.screenOff": "Vypnout i obrazovku telefonu (vybraný telefon, přes USB)",
      "s.r.sn.then.nightOff": "zobrazí se noční obrazovka a vypne se obrazovka telefonu"
    },
    "catalog": {
      "show the night screen": "Zobrazit noční obrazovku",
      "🌑 Away → night screen": "🌑 Nejsu doma → noční obrazovka"
    }
  },
  "ro": {
    "strings": {
      "s.r.onlyWhileNight": "Doar cât durează (apoi ecranul de noapte se oprește)",
      "s.r.screenOff": "Oprește și ecranul telefonului (telefonul ales, prin USB)",
      "s.r.sn.then.nightOff": "afișează ecranul de noapte și oprește ecranul telefonului"
    },
    "catalog": {
      "show the night screen": "arată ecranul de noapte",
      "🌑 Away → night screen": "🌑 Plecat → ecran de noapte"
    }
  },
  "ar": {
    "strings": {
      "s.r.onlyWhileNight": "طوال تحقق الشرط فقط، ثم يُطفأ الشاشة الليلية",
      "s.r.screenOff": "إيقاف شاشة الهاتف أيضًا (الهاتف المختار، عبر USB)",
      "s.r.sn.then.nightOff": "يتم عرض شاشة الليل وإيقاف شاشة الهاتف"
    },
    "catalog": {
      "show the night screen": "أظهر الشاشة الليلية",
      "🌑 Away → night screen": "🌑 بعيداً → الشاشة الليلية"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.r.onlyWhileNight": "只要它持續 (然後夜間螢幕關閉)",
      "s.r.screenOff": "同時關閉手機螢幕（所選手機，透過 USB）",
      "s.r.sn.then.nightOff": "顯示夜間畫面並關閉手機螢幕"
    },
    "catalog": {
      "show the night screen": "顯示夜間螢幕",
      "🌑 Away → night screen": "🌑 離開 → 夜間螢幕"
    }
  },
  "fa": {
    "strings": {
      "s.r.onlyWhileNight": "فقط در زمان برقراری (سپس صفحه شب خاموش می‌شود)",
      "s.r.screenOff": "صفحه گوشی هم خاموش شود (گوشی انتخاب‌شده، از طریق USB)",
      "s.r.sn.then.nightOff": "صفحه شب نمایش داده می‌شود و صفحه گوشی خاموش می‌شود"
    },
    "catalog": {
      "show the night screen": "نمایش صفحه شب",
      "🌑 Away → night screen": "🌑 نبودن پشت میز → صفحه شب"
    }
  }
}));
