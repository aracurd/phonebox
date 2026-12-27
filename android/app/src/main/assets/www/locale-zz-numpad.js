'use strict';
// PhoneBox interface translations for the Numpad widget (#909). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "w.numpad.controlOff": "Turn on \"Send keypad keys to the computer\" in this widget's settings"
    }
  },
  "tr": {
    "strings": {
      "w.numpad.controlOff": "Bu widget'ın ayarlarında \"Sayısal tuş takımı tuşlarını bilgisayara gönder\" seçeneğini açın"
    },
    "catalog": {
      "Numpad": "Sayısal tuş takımı",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Bir PC sayısal tuş takımının 17 tuşu, öndeki uygulamaya gönderilir: elektronik tablolar, hesap makineleri ve sayısal tuş atamalı oyunlar için.",
      "Send keypad keys to the computer": "Sayısal tuş takımı tuşlarını bilgisayara gönder"
    }
  },
  "de": {
    "strings": {
      "w.numpad.controlOff": "Schalte „Ziffernblock-Tasten an den Computer senden“ in den Einstellungen dieses Widgets ein"
    },
    "catalog": {
      "Numpad": "Ziffernblock",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Die 17 Tasten eines PC-Ziffernblocks, an die App im Vordergrund gesendet: für Tabellen, Taschenrechner und Spiele mit Ziffernblock-Belegung.",
      "Send keypad keys to the computer": "Ziffernblock-Tasten an den Computer senden"
    }
  },
  "fr": {
    "strings": {
      "w.numpad.controlOff": "Activez « Envoyer les touches du pavé numérique à l’ordinateur » dans les réglages de ce widget"
    },
    "catalog": {
      "Numpad": "Pavé numérique",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Les 17 touches d’un pavé numérique de PC, envoyées à l’application au premier plan : pour les tableurs, les calculatrices et les jeux qui utilisent le pavé.",
      "Send keypad keys to the computer": "Envoyer les touches du pavé numérique à l’ordinateur"
    }
  },
  "es": {
    "strings": {
      "w.numpad.controlOff": "Activa «Enviar las teclas del teclado numérico al ordenador» en los ajustes de este widget"
    },
    "catalog": {
      "Numpad": "Teclado numérico",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Las 17 teclas del teclado numérico de un PC, enviadas a la aplicación en primer plano: para hojas de cálculo, calculadoras y juegos con atajos en el teclado numérico.",
      "Send keypad keys to the computer": "Enviar las teclas del teclado numérico al ordenador"
    }
  },
  "it": {
    "strings": {
      "w.numpad.controlOff": "Attiva «Invia i tasti del tastierino numerico al computer» nelle impostazioni di questo widget"
    },
    "catalog": {
      "Numpad": "Tastierino numerico",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "I 17 tasti del tastierino numerico di un PC, inviati all’app in primo piano: per fogli di calcolo, calcolatrici e giochi con comandi sul tastierino.",
      "Send keypad keys to the computer": "Invia i tasti del tastierino numerico al computer"
    }
  },
  "pt": {
    "strings": {
      "w.numpad.controlOff": "Ative «Enviar as teclas do teclado numérico para o computador» nas definições deste widget"
    },
    "catalog": {
      "Numpad": "Teclado numérico",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "As 17 teclas do teclado numérico de um PC, enviadas para a aplicação em primeiro plano: para folhas de cálculo, calculadoras e jogos com atalhos no teclado numérico.",
      "Send keypad keys to the computer": "Enviar as teclas do teclado numérico para o computador"
    }
  },
  "pt-BR": {
    "strings": {
      "w.numpad.controlOff": "Ative \"Enviar as teclas do teclado numérico para o computador\" nas configurações deste widget"
    },
    "catalog": {
      "Numpad": "Teclado numérico",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "As 17 teclas do teclado numérico de um PC, enviadas para o app em primeiro plano: para planilhas, calculadoras e jogos com atalhos no teclado numérico.",
      "Send keypad keys to the computer": "Enviar as teclas do teclado numérico para o computador"
    }
  },
  "ro": {
    "strings": {
      "w.numpad.controlOff": "Activează „Trimite tastele tastaturii numerice la computer” în setările acestui widget"
    },
    "catalog": {
      "Numpad": "Tastatură numerică",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Cele 17 taste ale tastaturii numerice a unui PC, trimise aplicației din prim-plan: pentru foi de calcul, calculatoare și jocuri cu comenzi pe tastatura numerică.",
      "Send keypad keys to the computer": "Trimite tastele tastaturii numerice la computer"
    }
  },
  "nl": {
    "strings": {
      "w.numpad.controlOff": "Zet ‘Toetsen van het numerieke blok naar de computer sturen’ aan in de instellingen van deze widget"
    },
    "catalog": {
      "Numpad": "Numeriek toetsenblok",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "De 17 toetsen van een numeriek toetsenblok van een pc, verstuurd naar de app op de voorgrond: voor spreadsheets, rekenmachines en games met toetsen op het numerieke blok.",
      "Send keypad keys to the computer": "Toetsen van het numerieke blok naar de computer sturen"
    }
  },
  "pl": {
    "strings": {
      "w.numpad.controlOff": "Włącz „Wysyłaj klawisze klawiatury numerycznej do komputera” w ustawieniach tego widżetu"
    },
    "catalog": {
      "Numpad": "Klawiatura numeryczna",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 klawiszy klawiatury numerycznej komputera, wysyłanych do aplikacji na pierwszym planie: do arkuszy kalkulacyjnych, kalkulatorów i gier ze skrótami na klawiaturze numerycznej.",
      "Send keypad keys to the computer": "Wysyłaj klawisze klawiatury numerycznej do komputera"
    }
  },
  "ru": {
    "strings": {
      "w.numpad.controlOff": "Включите «Отправлять клавиши цифрового блока на компьютер» в настройках этого виджета"
    },
    "catalog": {
      "Numpad": "Цифровой блок",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 клавиш цифрового блока клавиатуры ПК, отправляемых в активное приложение: для таблиц, калькуляторов и игр с назначениями на цифровом блоке.",
      "Send keypad keys to the computer": "Отправлять клавиши цифрового блока на компьютер"
    }
  },
  "el": {
    "strings": {
      "w.numpad.controlOff": "Ενεργοποιήστε το «Αποστολή πλήκτρων αριθμητικού πληκτρολογίου στον υπολογιστή» στις ρυθμίσεις αυτού του widget"
    },
    "catalog": {
      "Numpad": "Αριθμητικό πληκτρολόγιο",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "Τα 17 πλήκτρα του αριθμητικού πληκτρολογίου ενός PC, που στέλνονται στην εφαρμογή στο προσκήνιο: για υπολογιστικά φύλλα, αριθμομηχανές και παιχνίδια με πλήκτρα στο αριθμητικό πληκτρολόγιο.",
      "Send keypad keys to the computer": "Αποστολή πλήκτρων αριθμητικού πληκτρολογίου στον υπολογιστή"
    }
  },
  "vi": {
    "strings": {
      "w.numpad.controlOff": "Bật \"Gửi phím bàn phím số tới máy tính\" trong cài đặt của widget này"
    },
    "catalog": {
      "Numpad": "Bàn phím số",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 phím của bàn phím số trên PC, gửi tới ứng dụng đang ở phía trước: cho bảng tính, máy tính bỏ túi và trò chơi gán phím trên bàn phím số.",
      "Send keypad keys to the computer": "Gửi phím bàn phím số tới máy tính"
    }
  },
  "zh": {
    "strings": {
      "w.numpad.controlOff": "请在此小组件的设置中打开“将小键盘按键发送到电脑”"
    },
    "catalog": {
      "Numpad": "数字小键盘",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "电脑数字小键盘的 17 个键，发送到前台应用：适用于电子表格、计算器以及使用小键盘按键的游戏。",
      "Send keypad keys to the computer": "将小键盘按键发送到电脑"
    }
  },
  "ja": {
    "strings": {
      "w.numpad.controlOff": "このウィジェットの設定で「テンキーのキーをコンピューターに送る」をオンにしてください"
    },
    "catalog": {
      "Numpad": "テンキー",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "PC のテンキーの 17 キーを前面のアプリに送ります。表計算、電卓、テンキーを使うゲームに。",
      "Send keypad keys to the computer": "テンキーのキーをコンピューターに送る"
    }
  },
  "ko": {
    "strings": {
      "w.numpad.controlOff": "이 위젯의 설정에서 '숫자 키패드 키를 컴퓨터로 보내기'을(를) 켜세요"
    },
    "catalog": {
      "Numpad": "숫자 키패드",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "PC 숫자 키패드의 17개 키를 앞에 있는 앱으로 보냅니다. 스프레드시트, 계산기, 키패드 키를 쓰는 게임에 유용합니다.",
      "Send keypad keys to the computer": "숫자 키패드 키를 컴퓨터로 보내기"
    }
  },
  "id": {
    "strings": {
      "w.numpad.controlOff": "Aktifkan \"Kirim tombol keypad numerik ke komputer\" di pengaturan widget ini"
    },
    "catalog": {
      "Numpad": "Numpad",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 tombol keypad numerik PC, dikirim ke aplikasi yang sedang aktif: untuk spreadsheet, kalkulator, dan game dengan tombol di keypad numerik.",
      "Send keypad keys to the computer": "Kirim tombol keypad numerik ke komputer"
    }
  },
  "th": {
    "strings": {
      "w.numpad.controlOff": "เปิด \"ส่งปุ่มแป้นตัวเลขไปยังคอมพิวเตอร์\" ในการตั้งค่าของวิดเจ็ตนี้"
    },
    "catalog": {
      "Numpad": "แป้นตัวเลข",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "ปุ่มทั้ง 17 ปุ่มของแป้นตัวเลขบนพีซี ส่งไปยังแอปที่อยู่ด้านหน้า: สำหรับสเปรดชีต เครื่องคิดเลข และเกมที่ใช้ปุ่มบนแป้นตัวเลข",
      "Send keypad keys to the computer": "ส่งปุ่มแป้นตัวเลขไปยังคอมพิวเตอร์"
    }
  },
  "uk": {
    "strings": {
      "w.numpad.controlOff": "Увімкніть «Надсилати клавіші цифрового блока на комп’ютер» у налаштуваннях цього віджета"
    },
    "catalog": {
      "Numpad": "Цифровий блок",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 клавіш цифрового блока клавіатури ПК, що надсилаються в активний застосунок: для таблиць, калькуляторів та ігор із призначеннями на цифровому блоці.",
      "Send keypad keys to the computer": "Надсилати клавіші цифрового блока на комп’ютер"
    }
  },
  "hi": {
    "strings": {
      "w.numpad.controlOff": "इस विजेट की सेटिंग में \"कीपैड कुंजियाँ कंप्यूटर को भेजें\" चालू करें"
    },
    "catalog": {
      "Numpad": "न्यूमपैड",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "PC न्यूमेरिक कीपैड की 17 कुंजियाँ, सामने वाले ऐप को भेजी जाती हैं: स्प्रेडशीट, कैलकुलेटर और कीपैड कुंजियों वाले गेम के लिए।",
      "Send keypad keys to the computer": "कीपैड कुंजियाँ कंप्यूटर को भेजें"
    }
  },
  "cs": {
    "strings": {
      "w.numpad.controlOff": "Zapněte „Posílat klávesy numerické klávesnice do počítače“ v nastavení tohoto widgetu"
    },
    "catalog": {
      "Numpad": "Numerická klávesnice",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "17 kláves numerické klávesnice PC, odesílaných do aplikace v popředí: pro tabulky, kalkulačky a hry s ovládáním na numerické klávesnici.",
      "Send keypad keys to the computer": "Posílat klávesy numerické klávesnice do počítače"
    }
  },
  "ar": {
    "strings": {
      "w.numpad.controlOff": "فعّل «إرسال مفاتيح لوحة الأرقام إلى الحاسوب» في إعدادات هذه الأداة"
    },
    "catalog": {
      "Numpad": "لوحة الأرقام",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "مفاتيح لوحة الأرقام الـ 17 في الحاسوب، تُرسل إلى التطبيق في المقدمة: لجداول البيانات والآلات الحاسبة والألعاب التي تستخدم مفاتيح لوحة الأرقام.",
      "Send keypad keys to the computer": "إرسال مفاتيح لوحة الأرقام إلى الحاسوب"
    }
  },
  "zh-Hant": {
    "strings": {
      "w.numpad.controlOff": "請在此小工具的設定中開啟「將數字鍵盤按鍵傳送到電腦」"
    },
    "catalog": {
      "Numpad": "數字鍵盤",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "電腦數字鍵盤的 17 個按鍵，傳送到前景應用程式：適用於試算表、計算機及使用數字鍵盤按鍵的遊戲。",
      "Send keypad keys to the computer": "將數字鍵盤按鍵傳送到電腦"
    }
  },
  "fa": {
    "strings": {
      "w.numpad.controlOff": "«فرستادن کلیدهای صفحه‌کلید عددی به رایانه» را در تنظیمات این ابزارک روشن کنید"
    },
    "catalog": {
      "Numpad": "صفحه‌کلید عددی",
      "The 17 keys of a PC keypad, sent to the app in front: for spreadsheets, calculators and games with keypad bindings.": "۱۷ کلید صفحه‌کلید عددی رایانه، فرستاده‌شده به برنامهٔ جلو: برای صفحه‌گسترده‌ها، ماشین‌حساب‌ها و بازی‌هایی که از کلیدهای صفحه‌کلید عددی استفاده می‌کنند.",
      "Send keypad keys to the computer": "فرستادن کلیدهای صفحه‌کلید عددی به رایانه"
    }
  }
}));
