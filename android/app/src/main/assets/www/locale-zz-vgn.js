'use strict';
// PhoneBox interface translations for the VGN device batteries switch (Settings › General › Device batteries).
// See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.devBatteries.vgn": "Read VGN device batteries",
      "s.devBatteries.vgnHint": "Show VGN wireless mice on the Device batteries widget (off by default). PhoneBox then asks their 2.4 GHz dongle for the battery level. Nothing is changed on the mouse, and it answers only while it is switched on."
    }
  },
  "tr": {
    "strings": {
      "s.devBatteries.vgn": "VGN cihaz pillerini oku",
      "s.devBatteries.vgnHint": "VGN kablosuz fareleri Cihaz pilleri widget'ında gösterir (varsayılan olarak kapalı). PhoneBox o zaman pil düzeyini 2,4 GHz alıcısından sorar. Farede hiçbir şey değiştirilmez ve yalnızca açıkken yanıt verir."
    }
  },
  "de": {
    "strings": {
      "s.devBatteries.vgn": "Batterien von VGN-Geräten auslesen",
      "s.devBatteries.vgnHint": "Zeigt kabellose VGN-Mäuse im Widget „Gerätebatterien“ an (standardmäßig aus). PhoneBox fragt dann beim 2,4-GHz-Empfänger den Akkustand ab. An der Maus wird nichts geändert, und sie antwortet nur, solange sie eingeschaltet ist."
    }
  },
  "fr": {
    "strings": {
      "s.devBatteries.vgn": "Lire les batteries des appareils VGN",
      "s.devBatteries.vgnHint": "Affiche les souris sans fil VGN dans le widget « Batteries des appareils » (désactivé par défaut). PhoneBox demande alors le niveau de batterie à leur récepteur 2,4 GHz. Rien n’est modifié sur la souris, et elle ne répond que lorsqu’elle est allumée."
    }
  },
  "es": {
    "strings": {
      "s.devBatteries.vgn": "Leer las baterías de los dispositivos VGN",
      "s.devBatteries.vgnHint": "Muestra los ratones inalámbricos VGN en el widget Baterías de dispositivos (desactivado de forma predeterminada). PhoneBox pregunta entonces a su receptor de 2,4 GHz el nivel de batería. No se cambia nada en el ratón, y solo responde mientras está encendido."
    }
  },
  "it": {
    "strings": {
      "s.devBatteries.vgn": "Leggi le batterie dei dispositivi VGN",
      "s.devBatteries.vgnHint": "Mostra i mouse wireless VGN nel widget Batterie per dispositivi (disattivato per impostazione predefinita). PhoneBox chiede allora al ricevitore 2,4 GHz il livello della batteria. Nulla viene modificato sul mouse, e risponde solo quando è acceso."
    }
  },
  "pt": {
    "strings": {
      "s.devBatteries.vgn": "Ler as baterias dos dispositivos VGN",
      "s.devBatteries.vgnHint": "Mostra os ratos sem fios da VGN no widget Baterias do dispositivo (desativado por predefinição). O PhoneBox pede então ao recetor de 2,4 GHz o nível da bateria. Nada é alterado no rato, e só responde quando está ligado."
    }
  },
  "pt-BR": {
    "strings": {
      "s.devBatteries.vgn": "Ler as baterias de dispositivos VGN",
      "s.devBatteries.vgnHint": "Mostra os mouses sem fio da VGN no widget Baterias de dispositivos (desativado por padrão). O PhoneBox então consulta o receptor de 2,4 GHz sobre o nível da bateria. Nada é alterado no mouse, e ele só responde quando está ligado."
    }
  },
  "nl": {
    "strings": {
      "s.devBatteries.vgn": "Batterijen van VGN-apparaten uitlezen",
      "s.devBatteries.vgnHint": "Toont draadloze VGN-muizen in de widget Batterijen voor apparaten (standaard uit). PhoneBox vraagt dan het batterijniveau op bij de 2,4GHz-ontvanger. Er wordt niets aan de muis gewijzigd, en hij antwoordt alleen terwijl hij aan staat."
    }
  },
  "pl": {
    "strings": {
      "s.devBatteries.vgn": "Odczytuj baterie urządzeń VGN",
      "s.devBatteries.vgnHint": "Pokazuje bezprzewodowe myszy VGN w widżecie Baterie urządzeń (domyślnie wyłączone). PhoneBox pyta wtedy odbiornik 2,4 GHz o poziom baterii. Nic nie jest zmieniane w myszy, a odpowiada ona tylko, gdy jest włączona."
    }
  },
  "ru": {
    "strings": {
      "s.devBatteries.vgn": "Считывать заряд устройств VGN",
      "s.devBatteries.vgnHint": "Показывает беспроводные мыши VGN в виджете «Заряд устройств» (по умолчанию выключено). Тогда PhoneBox запрашивает уровень заряда у 2,4 ГГц-приёмника. В мыши ничего не меняется, и она отвечает только во включённом состоянии."
    }
  },
  "el": {
    "strings": {
      "s.devBatteries.vgn": "Ανάγνωση μπαταριών συσκευών VGN",
      "s.devBatteries.vgnHint": "Εμφανίζει ασύρματα ποντίκια VGN στο widget «Μπαταρίες συσκευών» (ανενεργό από προεπιλογή). Το PhoneBox ρωτά τότε τον δέκτη 2,4 GHz για τη στάθμη της μπαταρίας. Δεν αλλάζει τίποτα στο ποντίκι, και απαντά μόνο όσο είναι αναμμένο."
    }
  },
  "vi": {
    "strings": {
      "s.devBatteries.vgn": "Đọc pin của thiết bị VGN",
      "s.devBatteries.vgnHint": "Hiển thị chuột không dây VGN trên widget Pin thiết bị (tắt theo mặc định). Khi đó PhoneBox hỏi bộ thu 2,4 GHz về mức pin. Không có gì bị thay đổi trên chuột, và chuột chỉ trả lời khi đang bật."
    }
  },
  "zh": {
    "strings": {
      "s.devBatteries.vgn": "读取 VGN 设备电量",
      "s.devBatteries.vgnHint": "在“设备电池”小组件上显示 VGN 无线鼠标（默认关闭）。开启后，PhoneBox 会向它们的 2.4 GHz 接收器查询电量。鼠标上不会更改任何内容，并且只有在开机时才会应答。"
    }
  },
  "ja": {
    "strings": {
      "s.devBatteries.vgn": "VGN デバイスのバッテリーを読み取る",
      "s.devBatteries.vgnHint": "VGN のワイヤレスマウスを「デバイスバッテリー」ウィジェットに表示します（初期設定はオフ）。オンにすると、PhoneBox は 2.4 GHz ドングルにバッテリー残量を問い合わせます。マウス側は何も変更されず、電源が入っているときだけ応答します。"
    }
  },
  "ko": {
    "strings": {
      "s.devBatteries.vgn": "VGN 장치 배터리 읽기",
      "s.devBatteries.vgnHint": "VGN 무선 마우스를 장치 배터리 위젯에 표시합니다(기본값: 꺼짐). 켜면 PhoneBox가 2.4 GHz 수신기에 배터리 잔량을 묻습니다. 마우스에서는 아무것도 변경되지 않으며 전원이 켜져 있을 때만 응답합니다."
    }
  },
  "id": {
    "strings": {
      "s.devBatteries.vgn": "Baca baterai perangkat VGN",
      "s.devBatteries.vgnHint": "Menampilkan mouse nirkabel VGN di widget Baterai perangkat (nonaktif secara default). PhoneBox lalu menanyakan level baterai ke penerima 2,4 GHz. Tidak ada yang diubah pada mouse, dan mouse hanya menjawab saat dinyalakan."
    }
  },
  "th": {
    "strings": {
      "s.devBatteries.vgn": "อ่านแบตเตอรี่ของอุปกรณ์ VGN",
      "s.devBatteries.vgnHint": "แสดงเมาส์ไร้สาย VGN บนวิดเจ็ตแบตเตอรี่อุปกรณ์ (ปิดไว้เป็นค่าเริ่มต้น) เมื่อเปิด PhoneBox จะถามระดับแบตเตอรี่จากตัวรับสัญญาณ 2.4 GHz ไม่มีการเปลี่ยนแปลงใด ๆ บนเมาส์ และจะตอบกลับเฉพาะเมื่อเปิดอยู่"
    }
  },
  "uk": {
    "strings": {
      "s.devBatteries.vgn": "Зчитувати заряд пристроїв VGN",
      "s.devBatteries.vgnHint": "Показує бездротові миші VGN у віджеті «Батареї пристроїв» (типово вимкнено). Тоді PhoneBox запитує рівень заряду в 2,4 ГГц-приймача. У миші нічого не змінюється, і вона відповідає лише в увімкненому стані."
    }
  },
  "hi": {
    "strings": {
      "s.devBatteries.vgn": "VGN उपकरणों की बैटरी पढ़ें",
      "s.devBatteries.vgnHint": "VGN के वायरलेस माउस को उपकरण बैटरी विजेट पर दिखाता है (डिफ़ॉल्ट रूप से बंद)। चालू होने पर PhoneBox उनके 2.4 GHz रिसीवर से बैटरी स्तर पूछता है। माउस पर कुछ नहीं बदला जाता, और यह केवल चालू रहने पर ही जवाब देता है।"
    }
  },
  "cs": {
    "strings": {
      "s.devBatteries.vgn": "Číst baterie zařízení VGN",
      "s.devBatteries.vgnHint": "Zobrazuje bezdrátové myši VGN ve widgetu Baterie pro zařízení (ve výchozím stavu vypnuto). PhoneBox se pak ptá jejich 2,4GHz přijímače na stav baterie. Na myši se nic nemění a odpovídá jen, když je zapnutá."
    }
  },
  "ro": {
    "strings": {
      "s.devBatteries.vgn": "Citește bateriile dispozitivelor VGN",
      "s.devBatteries.vgnHint": "Afișează mouse-urile wireless VGN în widgetul Bateriile dispozitivelor (dezactivat implicit). PhoneBox întreabă atunci receptorul de 2,4 GHz despre nivelul bateriei. Nimic nu se modifică pe mouse, iar acesta răspunde doar cât timp este pornit."
    }
  },
  "ar": {
    "strings": {
      "s.devBatteries.vgn": "قراءة بطاريات أجهزة VGN",
      "s.devBatteries.vgnHint": "يعرض فئران VGN اللاسلكية في عنصر واجهة بطاريات الأجهزة (متوقف افتراضيًا). عندئذٍ يسأل PhoneBox مستقبِل 2.4 غيغاهرتز عن مستوى البطارية. لا يتغير شيء في الفأرة، وهي لا تجيب إلا ما دامت مشغّلة."
    }
  },
  "fa": {
    "strings": {
      "s.devBatteries.vgn": "خواندن باتری دستگاه‌های VGN",
      "s.devBatteries.vgnHint": "نمایش موش‌های بی‌سیم VGN در ویجت باتری دستگاه‌ها (به‌صورت پیش‌فرض خاموش). PhoneBox سطح باتری را از گیرنده ۲٫۴ گیگاهرتز می‌پرسد. چیزی روی موش تغییر نمی‌کند و تنها در حالت روشن پاسخ می‌دهد."
    }
  },
  "zh-Hant": {
    "strings": {
      "s.devBatteries.vgn": "讀取 VGN 裝置電量",
      "s.devBatteries.vgnHint": "在「電池」小工具上顯示 VGN 無線滑鼠（預設關閉）。開啟後，PhoneBox 會向它們的 2.4 GHz 接收器查詢電量。滑鼠上不會有任何變更，而且只有在開啟時才會回應。"
    }
  }
}));
