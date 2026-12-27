// PhoneBox interface translations for battery care without a switch, and for Android's own charge limit (the settings menu and the battery card). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge, like the other late packs (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.idx.setup": "Needs setup",
      "s.battery.needsSetup": "Battery care cannot work yet: nothing can switch the power. Connect Home Assistant and enter the switch entity, or choose both shortcuts.",
      "s.idx.android": "By Android",
      "s.battery.androidOnly": "Android already limits charging on this phone. You don't need to turn anything on here.",
      "s.battery.androidToo": "Android also limits charging on this phone."
    }
  },
  "tr": {
    "strings": {
      "s.idx.setup": "Kurulum gerekli",
      "s.battery.needsSetup": "Pil bakımı henüz çalışamaz: gücü açıp kapatacak bir şey yok. Home Assistant’ı bağlayıp anahtar varlığını girin ya da iki kısayolu da seçin.",
      "s.idx.android": "Android’de",
      "s.battery.androidOnly": "Android bu telefonda şarjı zaten sınırlıyor. Burada bir şey açmanız gerekmez.",
      "s.battery.androidToo": "Android da bu telefonda şarjı sınırlıyor."
    }
  },
  "de": {
    "strings": {
      "s.idx.setup": "Einrichtung nötig",
      "s.battery.needsSetup": "Der Akkuschutz kann noch nicht arbeiten: Nichts kann den Strom schalten. Verbinden Sie Home Assistant und geben Sie die Switch-Entität ein, oder wählen Sie beide Verknüpfungen.",
      "s.idx.android": "Durch Android",
      "s.battery.androidOnly": "Android begrenzt das Laden dieses Telefons bereits. Sie müssen hier nichts einschalten.",
      "s.battery.androidToo": "Auch Android begrenzt das Laden dieses Telefons."
    }
  },
  "fr": {
    "strings": {
      "s.idx.setup": "À configurer",
      "s.battery.needsSetup": "Le soin de la batterie ne peut pas encore fonctionner : rien ne peut couper l'alimentation. Connectez Home Assistant et indiquez l'entité de l'interrupteur, ou choisissez les deux raccourcis.",
      "s.idx.android": "Géré par Android",
      "s.battery.androidOnly": "Android limite déjà la charge de ce téléphone. Vous n'avez rien à activer ici.",
      "s.battery.androidToo": "Android limite aussi la charge de ce téléphone."
    }
  },
  "es": {
    "strings": {
      "s.idx.setup": "Por configurar",
      "s.battery.needsSetup": "El cuidado de la batería aún no puede funcionar: nada puede cortar la corriente. Conecta Home Assistant e indica la entidad del interruptor, o elige los dos atajos.",
      "s.idx.android": "Por Android",
      "s.battery.androidOnly": "Android ya limita la carga de este teléfono. No necesitas activar nada aquí.",
      "s.battery.androidToo": "Android también limita la carga de este teléfono."
    }
  },
  "it": {
    "strings": {
      "s.idx.setup": "Da configurare",
      "s.battery.needsSetup": "La cura della batteria non può ancora funzionare: niente può staccare la corrente. Collega Home Assistant e indica l'entità dell'interruttore, oppure scegli entrambe le scorciatoie.",
      "s.idx.android": "Da Android",
      "s.battery.androidOnly": "Android limita già la ricarica di questo telefono. Qui non devi attivare nulla.",
      "s.battery.androidToo": "Anche Android limita la ricarica di questo telefono."
    }
  },
  "pt": {
    "strings": {
      "s.idx.setup": "Por configurar",
      "s.battery.needsSetup": "O cuidado da bateria ainda não pode funcionar: nada consegue cortar a energia. Ligue o Home Assistant e indique a entidade do interruptor, ou escolha os dois atalhos.",
      "s.idx.android": "Pelo Android",
      "s.battery.androidOnly": "O Android já limita o carregamento deste telemóvel. Não precisa de ativar nada aqui.",
      "s.battery.androidToo": "O Android também limita o carregamento deste telemóvel."
    }
  },
  "pt-BR": {
    "strings": {
      "s.idx.setup": "Falta configurar",
      "s.battery.needsSetup": "O cuidado da bateria ainda não pode funcionar: nada consegue cortar a energia. Conecte o Home Assistant e informe a entidade do interruptor, ou escolha os dois atalhos.",
      "s.idx.android": "Pelo Android",
      "s.battery.androidOnly": "O Android já limita o carregamento deste celular. Você não precisa ativar nada aqui.",
      "s.battery.androidToo": "O Android também limita o carregamento deste celular."
    }
  },
  "ro": {
    "strings": {
      "s.idx.setup": "De configurat",
      "s.battery.needsSetup": "Îngrijirea bateriei nu poate funcționa încă: nimic nu poate întrerupe alimentarea. Conectează Home Assistant și introdu entitatea comutatorului sau alege ambele scurtături.",
      "s.idx.android": "De Android",
      "s.battery.androidOnly": "Android limitează deja încărcarea acestui telefon. Nu trebuie să activezi nimic aici.",
      "s.battery.androidToo": "Și Android limitează încărcarea acestui telefon."
    }
  },
  "nl": {
    "strings": {
      "s.idx.setup": "Nog instellen",
      "s.battery.needsSetup": "Batterijbescherming kan nog niet werken: niets kan de stroom schakelen. Verbind Home Assistant en vul de entiteit van de schakelaar in, of kies beide snelkoppelingen.",
      "s.idx.android": "Door Android",
      "s.battery.androidOnly": "Android beperkt het opladen van deze telefoon al. Je hoeft hier niets aan te zetten.",
      "s.battery.androidToo": "Ook Android beperkt het opladen van deze telefoon."
    }
  },
  "pl": {
    "strings": {
      "s.idx.setup": "Do skonfigurowania",
      "s.battery.needsSetup": "Ochrona baterii jeszcze nie może działać: nic nie może przełączać zasilania. Połącz Home Assistant i podaj encję przełącznika albo wybierz oba skróty.",
      "s.idx.android": "Przez Androida",
      "s.battery.androidOnly": "Android już ogranicza ładowanie tego telefonu. Nie musisz tu niczego włączać.",
      "s.battery.androidToo": "Android też ogranicza ładowanie tego telefonu."
    }
  },
  "ru": {
    "strings": {
      "s.idx.setup": "Нужна настройка",
      "s.battery.needsSetup": "Бережная зарядка пока не может работать: питание нечем переключать. Подключите Home Assistant и укажите сущность-выключатель или выберите оба ярлыка.",
      "s.idx.android": "Через Android",
      "s.battery.androidOnly": "Android уже ограничивает зарядку этого телефона. Здесь ничего включать не нужно.",
      "s.battery.androidToo": "Android тоже ограничивает зарядку этого телефона."
    }
  },
  "el": {
    "strings": {
      "s.idx.setup": "Θέλει ρύθμιση",
      "s.battery.needsSetup": "Η φροντίδα μπαταρίας δεν μπορεί να λειτουργήσει ακόμη: τίποτα δεν μπορεί να κόψει το ρεύμα. Σύνδεσε το Home Assistant και γράψε την οντότητα του διακόπτη ή διάλεξε και τις δύο συντομεύσεις.",
      "s.idx.android": "Από το Android",
      "s.battery.androidOnly": "Το Android περιορίζει ήδη τη φόρτιση αυτού του τηλεφώνου. Δεν χρειάζεται να ενεργοποιήσεις κάτι εδώ.",
      "s.battery.androidToo": "Και το Android περιορίζει τη φόρτιση αυτού του τηλεφώνου."
    }
  },
  "vi": {
    "strings": {
      "s.idx.setup": "Cần thiết lập",
      "s.battery.needsSetup": "Chăm sóc pin chưa thể hoạt động: chưa có gì để bật tắt nguồn. Hãy kết nối Home Assistant và nhập thực thể của công tắc, hoặc chọn cả hai phím tắt.",
      "s.idx.android": "Do Android",
      "s.battery.androidOnly": "Android đã giới hạn việc sạc điện thoại này. Bạn không cần bật gì ở đây.",
      "s.battery.androidToo": "Android cũng giới hạn việc sạc điện thoại này."
    }
  },
  "zh": {
    "strings": {
      "s.idx.setup": "需要设置",
      "s.battery.needsSetup": "电池养护还无法工作：没有可以切换电源的方式。请连接 Home Assistant 并填写开关实体，或选择两个快捷键。",
      "s.idx.android": "由 Android 管理",
      "s.battery.androidOnly": "Android 已限制这部手机的充电，无需在此开启任何选项。",
      "s.battery.androidToo": "Android 也在限制这部手机的充电。"
    }
  },
  "ja": {
    "strings": {
      "s.idx.setup": "設定が必要",
      "s.battery.needsSetup": "バッテリーケアはまだ動作できません。電源を切り替える手段がありません。Home Assistant に接続してスイッチのエンティティを入力するか、ショートカットを両方選んでください。",
      "s.idx.android": "Android が管理",
      "s.battery.androidOnly": "Android がすでにこのスマートフォンの充電を制限しています。ここで有効にするものはありません。",
      "s.battery.androidToo": "Android もこのスマートフォンの充電を制限しています。"
    }
  },
  "ko": {
    "strings": {
      "s.idx.setup": "설정 필요",
      "s.battery.needsSetup": "배터리 관리가 아직 작동할 수 없습니다. 전원을 켜고 끌 방법이 없습니다. Home Assistant를 연결하고 스위치 엔티티를 입력하거나 단축키 두 개를 모두 선택하세요.",
      "s.idx.android": "Android에서 관리",
      "s.battery.androidOnly": "Android가 이미 이 핸드폰의 충전을 제한하고 있습니다. 여기서 켤 항목은 없습니다.",
      "s.battery.androidToo": "Android도 이 핸드폰의 충전을 제한하고 있습니다."
    }
  },
  "id": {
    "strings": {
      "s.idx.setup": "Perlu disiapkan",
      "s.battery.needsSetup": "Perawatan baterai belum bisa bekerja: belum ada yang bisa memutus daya. Hubungkan Home Assistant dan isi entitas sakelar, atau pilih kedua pintasan.",
      "s.idx.android": "Oleh Android",
      "s.battery.androidOnly": "Android sudah membatasi pengisian daya ponsel ini. Anda tidak perlu mengaktifkan apa pun di sini.",
      "s.battery.androidToo": "Android juga membatasi pengisian daya ponsel ini."
    }
  },
  "th": {
    "strings": {
      "s.idx.setup": "ต้องตั้งค่า",
      "s.battery.needsSetup": "การรักษาแบตเตอรี่ยังทำงานไม่ได้ เพราะยังไม่มีสิ่งที่ใช้เปิดปิดไฟ เชื่อมต่อ Home Assistant แล้วใส่เอนทิตีของสวิตช์ หรือเลือกทางลัดทั้งสองรายการ",
      "s.idx.android": "โดย Android",
      "s.battery.androidOnly": "Android จำกัดการชาร์จของโทรศัพท์เครื่องนี้อยู่แล้ว คุณไม่ต้องเปิดอะไรที่นี่",
      "s.battery.androidToo": "Android ก็จำกัดการชาร์จของโทรศัพท์เครื่องนี้ด้วย"
    }
  },
  "uk": {
    "strings": {
      "s.idx.setup": "Потрібне налаштування",
      "s.battery.needsSetup": "Догляд за батареєю ще не може працювати: живлення нічим перемикати. Підключіть Home Assistant і вкажіть сутність вимикача або виберіть обидва скорочення.",
      "s.idx.android": "Через Android",
      "s.battery.androidOnly": "Android уже обмежує заряджання цього телефона. Тут нічого вмикати не потрібно.",
      "s.battery.androidToo": "Android теж обмежує заряджання цього телефона."
    }
  },
  "hi": {
    "strings": {
      "s.idx.setup": "सेटअप बाकी",
      "s.battery.needsSetup": "बैटरी देखभाल अभी काम नहीं कर सकती: बिजली को चालू-बंद करने वाला कुछ नहीं है। Home Assistant कनेक्ट करें और स्विच की एंटिटी डालें, या दोनों शॉर्टकट चुनें।",
      "s.idx.android": "Android द्वारा",
      "s.battery.androidOnly": "Android पहले से इस फ़ोन की चार्जिंग सीमित करता है। यहाँ कुछ चालू करने की ज़रूरत नहीं है।",
      "s.battery.androidToo": "Android भी इस फ़ोन की चार्जिंग सीमित करता है।"
    }
  },
  "cs": {
    "strings": {
      "s.idx.setup": "Nutné nastavit",
      "s.battery.needsSetup": "Péče o baterii zatím nemůže fungovat: nic nemůže přepínat napájení. Připojte Home Assistant a zadejte entitu přepínače, nebo vyberte obě zkratky.",
      "s.idx.android": "Řídí Android",
      "s.battery.androidOnly": "Android už nabíjení tohoto telefonu omezuje. Nemusíte tu nic zapínat.",
      "s.battery.androidToo": "Nabíjení tohoto telefonu omezuje i Android."
    }
  },
  "ar": {
    "strings": {
      "s.idx.setup": "يحتاج إلى إعداد",
      "s.battery.needsSetup": "لا يمكن للعناية بالبطارية أن تعمل بعد: لا يوجد ما يمكنه تشغيل الطاقة وقطعها. اربط Home Assistant وأدخل كيان المفتاح، أو اختر الاختصارين معًا.",
      "s.idx.android": "بواسطة Android",
      "s.battery.androidOnly": "يحدّ Android بالفعل من شحن هذا الهاتف. لا تحتاج إلى تشغيل أي شيء هنا.",
      "s.battery.androidToo": "يحدّ Android أيضًا من شحن هذا الهاتف."
    }
  },
  "fa": {
    "strings": {
      "s.idx.setup": "نیاز به راه‌اندازی",
      "s.battery.needsSetup": "مراقبت از باتری هنوز نمی‌تواند کار کند: چیزی برای قطع و وصل برق وجود ندارد. Home Assistant را متصل کنید و موجودیت کلید را وارد کنید، یا هر دو میانبر را انتخاب کنید.",
      "s.idx.android": "توسط Android",
      "s.battery.androidOnly": "Android از قبل شارژ این گوشی را محدود می‌کند. لازم نیست اینجا چیزی را روشن کنید.",
      "s.battery.androidToo": "Android هم شارژ این گوشی را محدود می‌کند."
    }
  },
  "zh-Hant": {
    "strings": {
      "s.idx.setup": "需要設定",
      "s.battery.needsSetup": "電池養護還無法運作：沒有可以切換電源的方式。請連接 Home Assistant 並填寫開關實體，或選擇兩個快捷鍵。",
      "s.idx.android": "由 Android 管理",
      "s.battery.androidOnly": "Android 已限制這支手機的充電，無需在此開啟任何選項。",
      "s.battery.androidToo": "Android 也在限制這支手機的充電。"
    }
  }
}));
