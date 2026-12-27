// PhoneBox interface translations for the Control Deck's Streamer.bot actions (#2559). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.cd.streamerbotHint": "Runs an action of Streamer.bot on this computer. In Streamer.bot, start Servers/Clients › HTTP Server, then load the list and choose. Target: the action's id. Device / port / branch: the server's port, if it is not 7474. Macro pad and Script pad show it.",
      "s.cd.streamerbotLoad": "Load Streamer.bot actions",
      "s.cd.streamerbotChoose": "Choose an action…",
      "s.cd.streamerbotNone": "Streamer.bot has no actions yet.",
      "s.cd.streamerbot.unreachable": "Streamer.bot does not answer. Is its HTTP server on?",
      "s.cd.streamerbot.notStreamerBot": "That port does not answer like Streamer.bot",
      "s.cd.streamerbot.port": "The port must be a number from 1 to 65535"
    }
  },
  "tr": {
    "strings": {
      "s.cd.streamerbotHint": "Bu bilgisayardaki Streamer.bot'un bir eylemini çalıştırır. Streamer.bot'ta Servers/Clients › HTTP Server'ı başlatın, sonra listeyi yükleyip seçin. Hedef: eylemin kimliği. Cihaz / port / dal: 7474 değilse sunucunun bağlantı noktası. Makro pad ve Betik pad widget'larında görünür.",
      "s.cd.streamerbotLoad": "Streamer.bot eylemlerini yükle",
      "s.cd.streamerbotChoose": "Bir eylem seçin…",
      "s.cd.streamerbotNone": "Streamer.bot'ta henüz eylem yok.",
      "s.cd.streamerbot.unreachable": "Streamer.bot yanıt vermiyor. HTTP sunucusu açık mı?",
      "s.cd.streamerbot.notStreamerBot": "Bu bağlantı noktası Streamer.bot gibi yanıt vermiyor",
      "s.cd.streamerbot.port": "Bağlantı noktası 1 ile 65535 arasında bir sayı olmalı"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot yanıt vermiyor. HTTP sunucusu açık mı?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Bilgisayardaki Control Deck ayarlarında bir Streamer.bot eylemi seçin",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Ayarlar'da bu widget'ın seçeneklerinden “Telefondan Streamer.bot eylemlerine izin ver” seçeneğini açın"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Telefondan Streamer.bot eylemlerine izin ver"
    }
  },
  "de": {
    "strings": {
      "s.cd.streamerbotHint": "Führt eine Aktion von Streamer.bot auf diesem Computer aus. Starten Sie in Streamer.bot Servers/Clients › HTTP Server, laden Sie dann die Liste und wählen Sie. Target: die ID der Aktion. Gerät / Port / Zweigstelle: der Port des Servers, falls er nicht 7474 ist. Makropad und Skriptpad zeigen sie.",
      "s.cd.streamerbotLoad": "Streamer.bot-Aktionen laden",
      "s.cd.streamerbotChoose": "Aktion wählen…",
      "s.cd.streamerbotNone": "Streamer.bot hat noch keine Aktionen.",
      "s.cd.streamerbot.unreachable": "Streamer.bot antwortet nicht. Ist sein HTTP-Server eingeschaltet?",
      "s.cd.streamerbot.notStreamerBot": "Dieser Port antwortet nicht wie Streamer.bot",
      "s.cd.streamerbot.port": "Der Port muss eine Zahl von 1 bis 65535 sein"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot antwortet nicht. Ist sein HTTP-Server eingeschaltet?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Wählen Sie in den Control-Deck-Einstellungen des Computers eine Streamer.bot-Aktion",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Schalten Sie in den Einstellungen in den Optionen dieses Widgets „Streamer.bot-Aktionen vom Telefon erlauben“ ein"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Streamer.bot-Aktionen vom Telefon erlauben"
    }
  },
  "fr": {
    "strings": {
      "s.cd.streamerbotHint": "Exécute une action de Streamer.bot sur cet ordinateur. Dans Streamer.bot, démarrez Servers/Clients › HTTP Server, puis chargez la liste et choisissez. Cible : l'identifiant de l'action. Appareil / port / branche : le port du serveur, si ce n'est pas 7474. Les widgets Pad de macros et Pad de scripts l'affichent.",
      "s.cd.streamerbotLoad": "Charger les actions Streamer.bot",
      "s.cd.streamerbotChoose": "Choisir une action…",
      "s.cd.streamerbotNone": "Streamer.bot n'a pas encore d'action.",
      "s.cd.streamerbot.unreachable": "Streamer.bot ne répond pas. Son serveur HTTP est-il activé ?",
      "s.cd.streamerbot.notStreamerBot": "Ce port ne répond pas comme Streamer.bot",
      "s.cd.streamerbot.port": "Le port doit être un nombre de 1 à 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot ne répond pas. Son serveur HTTP est-il activé ?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Choisissez une action Streamer.bot dans les réglages Control Deck de l'ordinateur",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Activez « Autoriser les actions Streamer.bot depuis le téléphone » dans les options de ce widget, dans les Paramètres"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Autoriser les actions Streamer.bot depuis le téléphone"
    }
  },
  "es": {
    "strings": {
      "s.cd.streamerbotHint": "Ejecuta una acción de Streamer.bot en este ordenador. En Streamer.bot, inicia Servers/Clients › HTTP Server y luego carga la lista y elige. Meta: el id de la acción. Dispositivo / puerto / rama: el puerto del servidor, si no es 7474. La muestran Cojín de macro y Pad de script.",
      "s.cd.streamerbotLoad": "Cargar acciones de Streamer.bot",
      "s.cd.streamerbotChoose": "Elige una acción…",
      "s.cd.streamerbotNone": "Streamer.bot aún no tiene acciones.",
      "s.cd.streamerbot.unreachable": "Streamer.bot no responde. ¿Está activado su servidor HTTP?",
      "s.cd.streamerbot.notStreamerBot": "Ese puerto no responde como Streamer.bot",
      "s.cd.streamerbot.port": "El puerto debe ser un número del 1 al 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot no responde. ¿Está activado su servidor HTTP?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Elige una acción de Streamer.bot en los ajustes de Control Deck del ordenador",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Activa «Permitir acciones de Streamer.bot desde el teléfono» en las opciones de este widget, en Ajustes"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Permitir acciones de Streamer.bot desde el teléfono"
    }
  },
  "it": {
    "strings": {
      "s.cd.streamerbotHint": "Esegue un'azione di Streamer.bot su questo computer. In Streamer.bot avvia Servers/Clients › HTTP Server, poi carica l'elenco e scegli. Target: l'id dell'azione. Dispositivo / porta / ramo: la porta del server, se non è 7474. La mostrano Macro pad e Script pad.",
      "s.cd.streamerbotLoad": "Carica le azioni di Streamer.bot",
      "s.cd.streamerbotChoose": "Scegli un'azione…",
      "s.cd.streamerbotNone": "Streamer.bot non ha ancora azioni.",
      "s.cd.streamerbot.unreachable": "Streamer.bot non risponde. Il suo server HTTP è attivo?",
      "s.cd.streamerbot.notStreamerBot": "Quella porta non risponde come Streamer.bot",
      "s.cd.streamerbot.port": "La porta deve essere un numero da 1 a 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot non risponde. Il suo server HTTP è attivo?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Scegli un'azione di Streamer.bot nelle impostazioni Control Deck del computer",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Attiva «Consenti le azioni di Streamer.bot dal telefono» nelle opzioni di questo widget, nelle Impostazioni"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Consenti le azioni di Streamer.bot dal telefono"
    }
  },
  "pt": {
    "strings": {
      "s.cd.streamerbotHint": "Executa uma ação do Streamer.bot neste computador. No Streamer.bot, inicie Servers/Clients › HTTP Server e depois carregue a lista e escolha. Meta: o id da ação. Dispositivo / porta / ramo: a porta do servidor, se não for 7474. Aparece em Pad de macro e Padrão de script.",
      "s.cd.streamerbotLoad": "Carregar ações do Streamer.bot",
      "s.cd.streamerbotChoose": "Escolher uma ação…",
      "s.cd.streamerbotNone": "O Streamer.bot ainda não tem ações.",
      "s.cd.streamerbot.unreachable": "O Streamer.bot não responde. O servidor HTTP dele está ligado?",
      "s.cd.streamerbot.notStreamerBot": "Essa porta não responde como o Streamer.bot",
      "s.cd.streamerbot.port": "A porta tem de ser um número de 1 a 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "O Streamer.bot não responde. O servidor HTTP dele está ligado?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Escolha uma ação do Streamer.bot nas definições Control Deck do computador",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Ative «Permitir ações do Streamer.bot a partir do telemóvel» nas opções deste widget, nas Definições"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Permitir ações do Streamer.bot a partir do telemóvel"
    }
  },
  "pt-BR": {
    "strings": {
      "s.cd.streamerbotHint": "Executa uma ação do Streamer.bot neste computador. No Streamer.bot, inicie Servers/Clients › HTTP Server e depois carregue a lista e escolha. Destino: o id da ação. Dispositivo / porta / branch: a porta do servidor, se não for 7474. Aparece em Pad de macros e Pad de scripts.",
      "s.cd.streamerbotLoad": "Carregar ações do Streamer.bot",
      "s.cd.streamerbotChoose": "Escolha uma ação…",
      "s.cd.streamerbotNone": "O Streamer.bot ainda não tem ações.",
      "s.cd.streamerbot.unreachable": "O Streamer.bot não responde. O servidor HTTP dele está ativado?",
      "s.cd.streamerbot.notStreamerBot": "Essa porta não responde como o Streamer.bot",
      "s.cd.streamerbot.port": "A porta deve ser um número de 1 a 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "O Streamer.bot não responde. O servidor HTTP dele está ativado?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Escolha uma ação do Streamer.bot nas configurações do Control Deck no computador",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Ative “Permitir ações do Streamer.bot pelo celular” nas opções deste widget, nas Configurações"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Permitir ações do Streamer.bot pelo celular"
    }
  },
  "ro": {
    "strings": {
      "s.cd.streamerbotHint": "Rulează o acțiune din Streamer.bot pe acest computer. În Streamer.bot, porniți Servers/Clients › HTTP Server, apoi încărcați lista și alegeți. Țintă: id-ul acțiunii. Dispozitiv / port / ramură: portul serverului, dacă nu este 7474. Apare în Pad de macrocomenzi și Pad de scripturi.",
      "s.cd.streamerbotLoad": "Încarcă acțiunile Streamer.bot",
      "s.cd.streamerbotChoose": "Alegeți o acțiune…",
      "s.cd.streamerbotNone": "Streamer.bot nu are încă acțiuni.",
      "s.cd.streamerbot.unreachable": "Streamer.bot nu răspunde. Este pornit serverul său HTTP?",
      "s.cd.streamerbot.notStreamerBot": "Acest port nu răspunde ca Streamer.bot",
      "s.cd.streamerbot.port": "Portul trebuie să fie un număr de la 1 la 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot nu răspunde. Este pornit serverul său HTTP?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Alegeți o acțiune Streamer.bot în setările Control Deck de pe computer",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Activează „Permite acțiuni Streamer.bot de pe telefon” în opțiunile acestui widget, în Setări"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Permite acțiuni Streamer.bot de pe telefon"
    }
  },
  "nl": {
    "strings": {
      "s.cd.streamerbotHint": "Voert een actie van Streamer.bot op deze computer uit. Start in Streamer.bot Servers/Clients › HTTP Server, laad dan de lijst en kies. Doel: het id van de actie. Apparaat / poort / tak: de poort van de server, als die niet 7474 is. Macro pad en Scriptpad tonen hem.",
      "s.cd.streamerbotLoad": "Streamer.bot-acties laden",
      "s.cd.streamerbotChoose": "Kies een actie…",
      "s.cd.streamerbotNone": "Streamer.bot heeft nog geen acties.",
      "s.cd.streamerbot.unreachable": "Streamer.bot antwoordt niet. Staat de HTTP-server aan?",
      "s.cd.streamerbot.notStreamerBot": "Die poort antwoordt niet zoals Streamer.bot",
      "s.cd.streamerbot.port": "De poort moet een getal van 1 tot 65535 zijn"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot antwoordt niet. Staat de HTTP-server aan?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Kies een Streamer.bot-actie in de Control Deck-instellingen op de computer",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Zet ‘Streamer.bot-acties vanaf de telefoon toestaan’ aan in de opties van deze widget, in Instellingen"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Streamer.bot-acties vanaf de telefoon toestaan"
    }
  },
  "pl": {
    "strings": {
      "s.cd.streamerbotHint": "Uruchamia akcję Streamer.bot na tym komputerze. W Streamer.bot uruchom Servers/Clients › HTTP Server, potem wczytaj listę i wybierz. Target: identyfikator akcji. Urządzenie / port / oddział: port serwera, jeśli nie jest to 7474. Pokazują ją Macropad i Pad skryptów.",
      "s.cd.streamerbotLoad": "Wczytaj akcje Streamer.bot",
      "s.cd.streamerbotChoose": "Wybierz akcję…",
      "s.cd.streamerbotNone": "Streamer.bot nie ma jeszcze akcji.",
      "s.cd.streamerbot.unreachable": "Streamer.bot nie odpowiada. Czy jego serwer HTTP jest włączony?",
      "s.cd.streamerbot.notStreamerBot": "Ten port nie odpowiada jak Streamer.bot",
      "s.cd.streamerbot.port": "Port musi być liczbą od 1 do 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot nie odpowiada. Czy jego serwer HTTP jest włączony?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Wybierz akcję Streamer.bot w ustawieniach Control Deck na komputerze",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Włącz „Zezwalaj na akcje Streamer.bot z telefonu” w opcjach tego widżetu w Ustawieniach"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Zezwalaj na akcje Streamer.bot z telefonu"
    }
  },
  "ru": {
    "strings": {
      "s.cd.streamerbotHint": "Запускает действие Streamer.bot на этом компьютере. В Streamer.bot запустите Servers/Clients › HTTP Server, затем загрузите список и выберите. Цель: идентификатор действия. Устройство / порт / ветка: порт сервера, если это не 7474. Показывают Макропанель и Панель скриптов.",
      "s.cd.streamerbotLoad": "Загрузить действия Streamer.bot",
      "s.cd.streamerbotChoose": "Выберите действие…",
      "s.cd.streamerbotNone": "В Streamer.bot пока нет действий.",
      "s.cd.streamerbot.unreachable": "Streamer.bot не отвечает. Его HTTP-сервер включён?",
      "s.cd.streamerbot.notStreamerBot": "Этот порт отвечает не как Streamer.bot",
      "s.cd.streamerbot.port": "Порт должен быть числом от 1 до 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot не отвечает. Его HTTP-сервер включён?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Выберите действие Streamer.bot в настройках Control Deck на компьютере",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Включите «Разрешить действия Streamer.bot с телефона» в параметрах этого виджета в настройках"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Разрешить действия Streamer.bot с телефона"
    }
  },
  "el": {
    "strings": {
      "s.cd.streamerbotHint": "Εκτελεί μια ενέργεια του Streamer.bot σε αυτόν τον υπολογιστή. Στο Streamer.bot ξεκινήστε το Servers/Clients › HTTP Server, μετά φορτώστε τη λίστα και επιλέξτε. Στόχος: το id της ενέργειας. Συσκευή / θύρα / κλάδος: η θύρα του διακομιστή, αν δεν είναι 7474. Εμφανίζεται στα Pad μακροεντολών και Πίνακας scripts.",
      "s.cd.streamerbotLoad": "Φόρτωση ενεργειών Streamer.bot",
      "s.cd.streamerbotChoose": "Επιλέξτε ενέργεια…",
      "s.cd.streamerbotNone": "Το Streamer.bot δεν έχει ακόμη ενέργειες.",
      "s.cd.streamerbot.unreachable": "Το Streamer.bot δεν απαντά. Είναι ενεργός ο διακομιστής HTTP του;",
      "s.cd.streamerbot.notStreamerBot": "Αυτή η θύρα δεν απαντά όπως το Streamer.bot",
      "s.cd.streamerbot.port": "Η θύρα πρέπει να είναι αριθμός από 1 έως 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Το Streamer.bot δεν απαντά. Είναι ενεργός ο διακομιστής HTTP του;",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Επιλέξτε μια ενέργεια Streamer.bot στις ρυθμίσεις Control Deck του υπολογιστή",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Ενεργοποιήστε το «Να επιτρέπονται ενέργειες του Streamer.bot από το τηλέφωνο» στις επιλογές αυτού του widget, στις Ρυθμίσεις"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Να επιτρέπονται ενέργειες του Streamer.bot από το τηλέφωνο"
    }
  },
  "vi": {
    "strings": {
      "s.cd.streamerbotHint": "Chạy một hành động của Streamer.bot trên máy tính này. Trong Streamer.bot, khởi động Servers/Clients › HTTP Server, rồi tải danh sách và chọn. Đích: id của hành động. Thiết bị / cổng / nhánh: cổng của máy chủ, nếu không phải 7474. Hiện trong Bàn macro và Bàn script.",
      "s.cd.streamerbotLoad": "Tải hành động Streamer.bot",
      "s.cd.streamerbotChoose": "Chọn một hành động…",
      "s.cd.streamerbotNone": "Streamer.bot chưa có hành động nào.",
      "s.cd.streamerbot.unreachable": "Streamer.bot không phản hồi. Máy chủ HTTP của nó đã bật chưa?",
      "s.cd.streamerbot.notStreamerBot": "Cổng này không phản hồi như Streamer.bot",
      "s.cd.streamerbot.port": "Cổng phải là số từ 1 đến 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot không phản hồi. Máy chủ HTTP của nó đã bật chưa?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Chọn một hành động Streamer.bot trong cài đặt Control Deck trên máy tính",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Bật “Cho phép hành động Streamer.bot từ điện thoại” trong tùy chọn của widget này ở phần Cài đặt"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Cho phép hành động Streamer.bot từ điện thoại"
    }
  },
  "zh": {
    "strings": {
      "s.cd.streamerbotHint": "运行此电脑上 Streamer.bot 的一个动作。在 Streamer.bot 中启动 Servers/Clients › HTTP Server，然后加载列表并选择。目标：动作的 ID。设备/端口/分支：服务器的端口（如果不是 7474）。会显示在 宏键盘 和 脚本板 中。",
      "s.cd.streamerbotLoad": "加载 Streamer.bot 动作",
      "s.cd.streamerbotChoose": "选择一个动作…",
      "s.cd.streamerbotNone": "Streamer.bot 还没有动作。",
      "s.cd.streamerbot.unreachable": "Streamer.bot 没有响应。它的 HTTP 服务器开启了吗？",
      "s.cd.streamerbot.notStreamerBot": "该端口的响应不像 Streamer.bot",
      "s.cd.streamerbot.port": "端口必须是 1 到 65535 之间的数字"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot 没有响应。它的 HTTP 服务器开启了吗？",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "请在电脑的 Control Deck 设置中选择一个 Streamer.bot 动作",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "请在设置中此小组件的选项里打开“允许从手机运行 Streamer.bot 动作”"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "允许从手机运行 Streamer.bot 动作"
    }
  },
  "ja": {
    "strings": {
      "s.cd.streamerbotHint": "このコンピューターの Streamer.bot のアクションを実行します。Streamer.bot で Servers/Clients › HTTP Server を開始してから、一覧を読み込んで選んでください。ターゲット：アクションの ID。デバイス/ポート/ブランチ：7474 以外の場合はサーバーのポート。マクロパッド と スクリプトパッド に表示されます。",
      "s.cd.streamerbotLoad": "Streamer.bot のアクションを読み込む",
      "s.cd.streamerbotChoose": "アクションを選択…",
      "s.cd.streamerbotNone": "Streamer.bot にはまだアクションがありません。",
      "s.cd.streamerbot.unreachable": "Streamer.bot が応答しません。HTTP サーバーはオンになっていますか？",
      "s.cd.streamerbot.notStreamerBot": "このポートの応答は Streamer.bot のものではありません",
      "s.cd.streamerbot.port": "ポートは 1～65535 の数字で入力してください"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot が応答しません。HTTP サーバーはオンになっていますか？",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "コンピューターの Control Deck 設定で Streamer.bot のアクションを選んでください",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "設定でこのウィジェットのオプション「スマートフォンからの Streamer.bot アクションを許可」をオンにしてください"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "スマートフォンからの Streamer.bot アクションを許可"
    }
  },
  "ko": {
    "strings": {
      "s.cd.streamerbotHint": "이 컴퓨터에 있는 Streamer.bot의 동작을 실행합니다. Streamer.bot에서 Servers/Clients › HTTP Server를 시작한 다음 목록을 불러와 선택하세요. 대상: 동작의 ID. 장치 / 포트 / 지점: 7474가 아니면 서버의 포트. 매크로 패드와 스크립트 경로에 표시됩니다.",
      "s.cd.streamerbotLoad": "Streamer.bot 동작 불러오기",
      "s.cd.streamerbotChoose": "동작 선택…",
      "s.cd.streamerbotNone": "Streamer.bot에 아직 동작이 없습니다.",
      "s.cd.streamerbot.unreachable": "Streamer.bot이 응답하지 않습니다. HTTP 서버가 켜져 있나요?",
      "s.cd.streamerbot.notStreamerBot": "이 포트의 응답은 Streamer.bot과 다릅니다",
      "s.cd.streamerbot.port": "포트는 1에서 65535 사이의 숫자여야 합니다"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot이 응답하지 않습니다. HTTP 서버가 켜져 있나요?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "컴퓨터의 Control Deck 설정에서 Streamer.bot 동작을 선택하세요",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "설정에서 이 위젯의 옵션 ‘휴대폰에서 Streamer.bot 액션 허용’을(를) 켜세요"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "휴대폰에서 Streamer.bot 액션 허용"
    }
  },
  "id": {
    "strings": {
      "s.cd.streamerbotHint": "Menjalankan aksi Streamer.bot di komputer ini. Di Streamer.bot, mulai Servers/Clients › HTTP Server, lalu muat daftarnya dan pilih. Target: id aksi. Divais / port / cabang: port server, jika bukan 7474. Ditampilkan oleh Pad makro dan Jalan skrip.",
      "s.cd.streamerbotLoad": "Muat aksi Streamer.bot",
      "s.cd.streamerbotChoose": "Pilih aksi…",
      "s.cd.streamerbotNone": "Streamer.bot belum punya aksi.",
      "s.cd.streamerbot.unreachable": "Streamer.bot tidak menjawab. Apakah server HTTP-nya aktif?",
      "s.cd.streamerbot.notStreamerBot": "Port itu tidak menjawab seperti Streamer.bot",
      "s.cd.streamerbot.port": "Port harus berupa angka dari 1 sampai 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot tidak menjawab. Apakah server HTTP-nya aktif?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Pilih aksi Streamer.bot di pengaturan Control Deck di komputer",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Nyalakan “Izinkan aksi Streamer.bot dari ponsel” di opsi widget ini, di Pengaturan"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Izinkan aksi Streamer.bot dari ponsel"
    }
  },
  "th": {
    "strings": {
      "s.cd.streamerbotHint": "เรียกใช้การทำงานของ Streamer.bot บนคอมพิวเตอร์เครื่องนี้ ใน Streamer.bot ให้เริ่ม Servers/Clients › HTTP Server แล้วโหลดรายการและเลือก เป้าหมาย: id ของการทำงาน อุปกรณ์ / พอร์ท / แผนก: พอร์ตของเซิร์ฟเวอร์ หากไม่ใช่ 7474 แสดงใน แท็บมาโคร และ พาธสคริปต์",
      "s.cd.streamerbotLoad": "โหลดการทำงานของ Streamer.bot",
      "s.cd.streamerbotChoose": "เลือกการทำงาน…",
      "s.cd.streamerbotNone": "Streamer.bot ยังไม่มีการทำงาน",
      "s.cd.streamerbot.unreachable": "Streamer.bot ไม่ตอบกลับ เซิร์ฟเวอร์ HTTP เปิดอยู่หรือไม่",
      "s.cd.streamerbot.notStreamerBot": "พอร์ตนี้ไม่ได้ตอบกลับแบบ Streamer.bot",
      "s.cd.streamerbot.port": "พอร์ตต้องเป็นตัวเลขตั้งแต่ 1 ถึง 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot ไม่ตอบกลับ เซิร์ฟเวอร์ HTTP เปิดอยู่หรือไม่",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "เลือกการทำงานของ Streamer.bot ในการตั้งค่า Control Deck บนคอมพิวเตอร์",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "เปิด “อนุญาตการทำงานของ Streamer.bot จากโทรศัพท์” ในตัวเลือกของวิดเจ็ตนี้ในการตั้งค่า"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "อนุญาตการทำงานของ Streamer.bot จากโทรศัพท์"
    }
  },
  "uk": {
    "strings": {
      "s.cd.streamerbotHint": "Запускає дію Streamer.bot на цьому комп'ютері. У Streamer.bot запустіть Servers/Clients › HTTP Server, потім завантажте список і виберіть. Призначення: ідентифікатор дії. Пристрій / порт / гілка: порт сервера, якщо це не 7474. Показують Макро- блок і Шлях скрипту.",
      "s.cd.streamerbotLoad": "Завантажити дії Streamer.bot",
      "s.cd.streamerbotChoose": "Виберіть дію…",
      "s.cd.streamerbotNone": "У Streamer.bot ще немає дій.",
      "s.cd.streamerbot.unreachable": "Streamer.bot не відповідає. Його HTTP-сервер увімкнено?",
      "s.cd.streamerbot.notStreamerBot": "Цей порт відповідає не як Streamer.bot",
      "s.cd.streamerbot.port": "Порт має бути числом від 1 до 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot не відповідає. Його HTTP-сервер увімкнено?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Виберіть дію Streamer.bot у налаштуваннях Control Deck на комп'ютері",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Увімкніть «Дозволити дії Streamer.bot з телефона» у параметрах цього віджета в налаштуваннях"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Дозволити дії Streamer.bot з телефона"
    }
  },
  "hi": {
    "strings": {
      "s.cd.streamerbotHint": "इस कंप्यूटर पर Streamer.bot की एक क्रिया चलाता है। Streamer.bot में Servers/Clients › HTTP Server शुरू करें, फिर सूची लोड करके चुनें। लक्ष्य: क्रिया की id। उपकरण / पोर्ट / शाखा: सर्वर का पोर्ट, यदि वह 7474 नहीं है। यह मेक्रो पैड और स्क्रिप्ट पथ में दिखता है।",
      "s.cd.streamerbotLoad": "Streamer.bot की क्रियाएँ लोड करें",
      "s.cd.streamerbotChoose": "एक क्रिया चुनें…",
      "s.cd.streamerbotNone": "Streamer.bot में अभी कोई क्रिया नहीं है।",
      "s.cd.streamerbot.unreachable": "Streamer.bot जवाब नहीं दे रहा। क्या उसका HTTP सर्वर चालू है?",
      "s.cd.streamerbot.notStreamerBot": "यह पोर्ट Streamer.bot की तरह जवाब नहीं देता",
      "s.cd.streamerbot.port": "पोर्ट 1 से 65535 के बीच की संख्या होनी चाहिए"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot जवाब नहीं दे रहा। क्या उसका HTTP सर्वर चालू है?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "कंप्यूटर की Control Deck सेटिंग्स में Streamer.bot की एक क्रिया चुनें",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "सेटिंग्स में इस विजेट के विकल्पों में “फ़ोन से Streamer.bot के एक्शन की अनुमति दें” चालू करें"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "फ़ोन से Streamer.bot के एक्शन की अनुमति दें"
    }
  },
  "cs": {
    "strings": {
      "s.cd.streamerbotHint": "Spustí akci Streamer.bot na tomto počítači. Ve Streamer.bot spusťte Servers/Clients › HTTP Server, pak načtěte seznam a vyberte. Target: id akce. Zařízení / port / pobočka: port serveru, pokud to není 7474. Zobrazují ji Macro pad a Skriptovací blok.",
      "s.cd.streamerbotLoad": "Načíst akce Streamer.bot",
      "s.cd.streamerbotChoose": "Vyberte akci…",
      "s.cd.streamerbotNone": "Streamer.bot zatím nemá žádné akce.",
      "s.cd.streamerbot.unreachable": "Streamer.bot neodpovídá. Je jeho HTTP server zapnutý?",
      "s.cd.streamerbot.notStreamerBot": "Tento port neodpovídá jako Streamer.bot",
      "s.cd.streamerbot.port": "Port musí být číslo od 1 do 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot neodpovídá. Je jeho HTTP server zapnutý?",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "Vyberte akci Streamer.bot v nastavení Control Deck na počítači",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "Zapněte „Povolit akce Streamer.bot z telefonu“ v možnostech tohoto widgetu v Nastavení"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "Povolit akce Streamer.bot z telefonu"
    }
  },
  "ar": {
    "strings": {
      "s.cd.streamerbotHint": "يشغّل إجراءً من Streamer.bot على هذا الكمبيوتر. في Streamer.bot شغّل Servers/Clients › HTTP Server، ثم حمّل القائمة واختر. الهدف: معرّف الإجراء. جهاز/منفذ/فرع: منفذ الخادم إذا لم يكن 7474. يظهر في لوحة ماكرو ولوح النصوص.",
      "s.cd.streamerbotLoad": "تحميل إجراءات Streamer.bot",
      "s.cd.streamerbotChoose": "اختر إجراءً…",
      "s.cd.streamerbotNone": "لا توجد إجراءات في Streamer.bot بعد.",
      "s.cd.streamerbot.unreachable": "Streamer.bot لا يستجيب. هل خادم HTTP الخاص به قيد التشغيل؟",
      "s.cd.streamerbot.notStreamerBot": "هذا المنفذ لا يستجيب مثل Streamer.bot",
      "s.cd.streamerbot.port": "يجب أن يكون المنفذ رقمًا من 1 إلى 65535"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot لا يستجيب. هل خادم HTTP الخاص به قيد التشغيل؟",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "اختر إجراءً من Streamer.bot في إعدادات Control Deck على الكمبيوتر",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "فعّل «السماح بإجراءات Streamer.bot من الهاتف» في خيارات هذه الأداة في الإعدادات"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "السماح بإجراءات Streamer.bot من الهاتف"
    }
  },
  "fa": {
    "strings": {
      "s.cd.streamerbotHint": "یک کنش Streamer.bot را روی این رایانه اجرا می‌کند. در Streamer.bot بخش Servers/Clients › HTTP Server را روشن کنید، سپس فهرست را بار کنید و انتخاب کنید. هدف: شناسهٔ کنش. دستگاه / پورت / شاخه: درگاه سرور، اگر 7474 نیست. در صفحه ماکرو و صفحه اسکریپت نشان داده می‌شود.",
      "s.cd.streamerbotLoad": "بار کردن کنش‌های Streamer.bot",
      "s.cd.streamerbotChoose": "یک کنش انتخاب کنید…",
      "s.cd.streamerbotNone": "Streamer.bot هنوز کنشی ندارد.",
      "s.cd.streamerbot.unreachable": "Streamer.bot پاسخ نمی‌دهد. آیا سرور HTTP آن روشن است؟",
      "s.cd.streamerbot.notStreamerBot": "این درگاه مانند Streamer.bot پاسخ نمی‌دهد",
      "s.cd.streamerbot.port": "درگاه باید عددی از 1 تا 65535 باشد"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot پاسخ نمی‌دهد. آیا سرور HTTP آن روشن است؟",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "یک کنش Streamer.bot را در تنظیمات Control Deck رایانه انتخاب کنید",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "«اجازهٔ اجرای کنش‌های Streamer.bot از تلفن» را در گزینه‌های این ویجت در تنظیمات روشن کنید"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "اجازهٔ اجرای کنش‌های Streamer.bot از تلفن"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.cd.streamerbotHint": "執行這部電腦上 Streamer.bot 的一個動作。在 Streamer.bot 中啟動 Servers/Clients › HTTP Server，然後載入清單並選擇。目標：動作的 ID。裝置/端口/分支：伺服器的連接埠（若不是 7474）。會顯示在 宏鍵盤 和 指令碼面板 中。",
      "s.cd.streamerbotLoad": "載入 Streamer.bot 動作",
      "s.cd.streamerbotChoose": "選擇一個動作…",
      "s.cd.streamerbotNone": "Streamer.bot 還沒有動作。",
      "s.cd.streamerbot.unreachable": "Streamer.bot 沒有回應。它的 HTTP 伺服器開啟了嗎？",
      "s.cd.streamerbot.notStreamerBot": "該連接埠的回應不像 Streamer.bot",
      "s.cd.streamerbot.port": "連接埠必須是 1 到 65535 之間的數字"
    },
    "panel": {
      "Streamer.bot does not answer. Is its HTTP server on?": "Streamer.bot 沒有回應。它的 HTTP 伺服器開啟了嗎？",
      "Choose a Streamer.bot action in the computer’s Control Deck settings": "請在電腦的 控制面板 設定中選擇一個 Streamer.bot 動作",
      "Turn on “Allow Streamer.bot actions from the phone” in this widget's options in Settings": "請在設定中此小工具的選項裡開啟「允許從手機執行 Streamer.bot 動作」"
    },
    "catalog": {
      "Allow Streamer.bot actions from the phone": "允許從手機執行 Streamer.bot 動作"
    }
  }
}));
