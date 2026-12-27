'use strict';
// PhoneBox interface translations for the Lights widget and Settings › Connections › Lights. See docs/DEVELOPMENT.md for the
// locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.lights.title": "Lights",
      "s.lights.enable": "Read Elgato lights (for the Lights widget)",
      "s.lights.hint": "For Elgato lights on your local network, such as a Key Light. Enter each light's IP address, as your router lists it. A light is asked only while an enabled page shows it. It changes only from a Lights widget whose own option allows it, which is off by default. The phone never gets the address.",
      "s.lights.add": "＋ Add a light",
      "s.lights.testOk": "Found: {name}",
      "w.lights.turnOn": "Turn on the lights in Settings › Connections › Lights",
      "w.lights.none": "Add a light in Settings › Connections › Lights",
      "w.lights.notFound": "No light with this name",
      "w.lights.on": "On",
      "w.lights.off": "Off",
      "w.lights.brightness": "Brightness",
      "w.lights.temperature": "Color temperature",
      "w.lights.err.network": "The light can't be reached. Check its IP address and that it is on the network.",
      "w.lights.err.notLocal": "This address is not on your local network. Enter the light's local IP address.",
      "w.lights.err.notLight": "Something answered, but not an Elgato light. Check the address and the port (9123).",
      "w.lights.refused": "The light did not take the change"
    }
  },
  "tr": {
    "strings": {
      "s.lights.title": "Işıklar",
      "s.lights.enable": "Elgato ışıklarını oku (Işıklar widget'ı için)",
      "s.lights.hint": "Yerel ağınızdaki Elgato ışıkları için, örneğin bir Key Light. Her ışığın IP adresini modeminizin listelediği gibi girin. Bir ışığa yalnızca etkin bir sayfa onu gösterirken sorulur. Işık yalnızca kendi seçeneği izin veren bir Işıklar widget'ından değişir; bu seçenek varsayılan olarak kapalıdır. Adres telefona hiç gönderilmez.",
      "s.lights.add": "＋ Işık ekle",
      "s.lights.testOk": "Bulundu: {name}",
      "w.lights.turnOn": "Işıkları açın: Ayarlar › Bağlantılar › Işıklar",
      "w.lights.none": "Bir ışık ekleyin: Ayarlar › Bağlantılar › Işıklar",
      "w.lights.notFound": "Bu adda bir ışık yok",
      "w.lights.on": "Açık",
      "w.lights.off": "Kapalı",
      "w.lights.brightness": "Parlaklık",
      "w.lights.temperature": "Renk sıcaklığı",
      "w.lights.err.network": "Işığa ulaşılamıyor. IP adresini ve ağa bağlı olduğunu kontrol edin.",
      "w.lights.err.notLocal": "Bu adres yerel ağınızda değil. Işığın yerel IP adresini girin.",
      "w.lights.err.notLight": "Bir şey yanıt verdi ama Elgato ışığı değil. Adresi ve portu (9123) kontrol edin.",
      "w.lights.refused": "Işık değişikliği kabul etmedi"
    },
    "catalog": {
      "Lights": "Işıklar",
      "Light name (empty = all lights)": "Işık adı (boş = tüm ışıklar)",
      "Allow controlling the lights from the phone": "Işıkların telefondan kontrol edilmesine izin ver",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Ağınızdaki Elgato ışıkları, örneğin bir Key Light: her birinin açık olup olmadığı, parlaklığı ve renk sıcaklığı; izin verirseniz bir anahtar ve kaydırıcılarla. Ayarlar › Bağlantılar › Işıklar bölümünde kurun."
    }
  },
  "de": {
    "strings": {
      "s.lights.title": "Lichter",
      "s.lights.enable": "Elgato-Lichter auslesen (für das Widget Lichter)",
      "s.lights.hint": "Für Elgato-Lichter in deinem lokalen Netzwerk, etwa ein Key Light. Trage die IP-Adresse jedes Lichts ein, wie dein Router sie auflistet. Ein Licht wird nur gefragt, solange eine aktivierte Seite es zeigt. Es ändert sich nur über ein Lichter-Widget, dessen eigene Option das erlaubt; sie ist standardmäßig aus. Die Adresse erreicht nie das Telefon.",
      "s.lights.add": "＋ Licht hinzufügen",
      "s.lights.testOk": "Gefunden: {name}",
      "w.lights.turnOn": "Schalte die Lichter unter Einstellungen › Verbindungen › Lichter ein",
      "w.lights.none": "Füge unter Einstellungen › Verbindungen › Lichter ein Licht hinzu",
      "w.lights.notFound": "Kein Licht mit diesem Namen",
      "w.lights.on": "An",
      "w.lights.off": "Aus",
      "w.lights.brightness": "Helligkeit",
      "w.lights.temperature": "Farbtemperatur",
      "w.lights.err.network": "Das Licht ist nicht erreichbar. Prüfe die IP-Adresse und ob es im Netzwerk ist.",
      "w.lights.err.notLocal": "Diese Adresse liegt nicht in deinem lokalen Netzwerk. Gib die lokale IP-Adresse des Lichts ein.",
      "w.lights.err.notLight": "Etwas hat geantwortet, aber kein Elgato-Licht. Prüfe Adresse und Port (9123).",
      "w.lights.refused": "Das Licht hat die Änderung nicht übernommen"
    },
    "catalog": {
      "Lights": "Lichter",
      "Light name (empty = all lights)": "Name des Lichts (leer = alle Lichter)",
      "Allow controlling the lights from the phone": "Steuern der Lichter vom Telefon erlauben",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Elgato-Lichter in deinem Netzwerk, etwa ein Key Light: ob jedes an ist, seine Helligkeit und seine Farbtemperatur, mit Schalter und Reglern, wenn du es erlaubst. Einrichten unter Einstellungen › Verbindungen › Lichter."
    }
  },
  "fr": {
    "strings": {
      "s.lights.title": "Lumières",
      "s.lights.enable": "Lire les lumières Elgato (pour le widget Lumières)",
      "s.lights.hint": "Pour les lumières Elgato de votre réseau local, comme une Key Light. Saisissez l’adresse IP de chaque lumière, telle que votre routeur l’affiche. Une lumière n’est interrogée que lorsqu’une page activée la montre. Elle ne change que depuis un widget Lumières dont l’option l’autorise, désactivée par défaut. Le téléphone ne reçoit jamais l’adresse.",
      "s.lights.add": "＋ Ajouter une lumière",
      "s.lights.testOk": "Trouvée : {name}",
      "w.lights.turnOn": "Activez les lumières dans Paramètres › Connexions › Lumières",
      "w.lights.none": "Ajoutez une lumière dans Paramètres › Connexions › Lumières",
      "w.lights.notFound": "Aucune lumière de ce nom",
      "w.lights.on": "Allumée",
      "w.lights.off": "Éteinte",
      "w.lights.brightness": "Luminosité",
      "w.lights.temperature": "Température de couleur",
      "w.lights.err.network": "La lumière est injoignable. Vérifiez son adresse IP et qu’elle est bien sur le réseau.",
      "w.lights.err.notLocal": "Cette adresse n’est pas sur votre réseau local. Saisissez l’adresse IP locale de la lumière.",
      "w.lights.err.notLight": "Quelque chose a répondu, mais pas une lumière Elgato. Vérifiez l’adresse et le port (9123).",
      "w.lights.refused": "La lumière n’a pas accepté le changement"
    },
    "catalog": {
      "Lights": "Lumières",
      "Light name (empty = all lights)": "Nom de la lumière (vide = toutes)",
      "Allow controlling the lights from the phone": "Autoriser le contrôle des lumières depuis le téléphone",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Les lumières Elgato de votre réseau, comme une Key Light : si chacune est allumée, sa luminosité et sa température de couleur, avec un interrupteur et des curseurs si vous l’autorisez. À configurer dans Paramètres › Connexions › Lumières."
    }
  },
  "es": {
    "strings": {
      "s.lights.title": "Luces",
      "s.lights.enable": "Leer luces Elgato (para el widget Luces)",
      "s.lights.hint": "Para luces Elgato de tu red local, como una Key Light. Escribe la dirección IP de cada luz, tal como la muestra tu router. Solo se consulta una luz mientras una página activada la muestra. Solo cambia desde un widget Luces cuya propia opción lo permita, desactivada por defecto. El teléfono nunca recibe la dirección.",
      "s.lights.add": "＋ Añadir una luz",
      "s.lights.testOk": "Encontrada: {name}",
      "w.lights.turnOn": "Activa las luces en Ajustes › Conexiones › Luces",
      "w.lights.none": "Añade una luz en Ajustes › Conexiones › Luces",
      "w.lights.notFound": "No hay ninguna luz con este nombre",
      "w.lights.on": "Encendida",
      "w.lights.off": "Apagada",
      "w.lights.brightness": "Brillo",
      "w.lights.temperature": "Temperatura de color",
      "w.lights.err.network": "No se puede acceder a la luz. Comprueba su dirección IP y que esté en la red.",
      "w.lights.err.notLocal": "Esta dirección no está en tu red local. Escribe la dirección IP local de la luz.",
      "w.lights.err.notLight": "Algo respondió, pero no es una luz Elgato. Comprueba la dirección y el puerto (9123).",
      "w.lights.refused": "La luz no aceptó el cambio"
    },
    "catalog": {
      "Lights": "Luces",
      "Light name (empty = all lights)": "Nombre de la luz (vacío = todas)",
      "Allow controlling the lights from the phone": "Permitir controlar las luces desde el teléfono",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Luces Elgato de tu red, como una Key Light: si cada una está encendida, su brillo y su temperatura de color, con un interruptor y controles deslizantes si lo permites. Configúralas en Ajustes › Conexiones › Luces."
    }
  },
  "it": {
    "strings": {
      "s.lights.title": "Luci",
      "s.lights.enable": "Leggi le luci Elgato (per il widget Luci)",
      "s.lights.hint": "Per le luci Elgato della tua rete locale, come una Key Light. Inserisci l’indirizzo IP di ogni luce, come lo mostra il tuo router. Una luce viene interrogata solo mentre una pagina attiva la mostra. Cambia solo da un widget Luci la cui opzione lo consente, disattivata per impostazione predefinita. Il telefono non riceve mai l’indirizzo.",
      "s.lights.add": "＋ Aggiungi una luce",
      "s.lights.testOk": "Trovata: {name}",
      "w.lights.turnOn": "Attiva le luci in Impostazioni › Connessioni › Luci",
      "w.lights.none": "Aggiungi una luce in Impostazioni › Connessioni › Luci",
      "w.lights.notFound": "Nessuna luce con questo nome",
      "w.lights.on": "Accesa",
      "w.lights.off": "Spenta",
      "w.lights.brightness": "Luminosità",
      "w.lights.temperature": "Temperatura colore",
      "w.lights.err.network": "La luce non è raggiungibile. Controlla il suo indirizzo IP e che sia in rete.",
      "w.lights.err.notLocal": "Questo indirizzo non è nella tua rete locale. Inserisci l’indirizzo IP locale della luce.",
      "w.lights.err.notLight": "Qualcosa ha risposto, ma non è una luce Elgato. Controlla l’indirizzo e la porta (9123).",
      "w.lights.refused": "La luce non ha accettato la modifica"
    },
    "catalog": {
      "Lights": "Luci",
      "Light name (empty = all lights)": "Nome della luce (vuoto = tutte)",
      "Allow controlling the lights from the phone": "Consenti di controllare le luci dal telefono",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Le luci Elgato della tua rete, come una Key Light: se ciascuna è accesa, la sua luminosità e la sua temperatura colore, con un interruttore e dei cursori se lo consenti. Configurale in Impostazioni › Connessioni › Luci."
    }
  },
  "pt": {
    "strings": {
      "s.lights.title": "Luzes",
      "s.lights.enable": "Ler luzes Elgato (para o widget Luzes)",
      "s.lights.hint": "Para luzes Elgato na sua rede local, como uma Key Light. Introduza o endereço IP de cada luz, tal como o router o mostra. Uma luz só é consultada enquanto uma página ativada a mostra. Só muda a partir de um widget Luzes cuja própria opção o permita, desativada por predefinição. O telemóvel nunca recebe o endereço.",
      "s.lights.add": "＋ Adicionar uma luz",
      "s.lights.testOk": "Encontrada: {name}",
      "w.lights.turnOn": "Ative as luzes em Definições › Ligações › Luzes",
      "w.lights.none": "Adicione uma luz em Definições › Ligações › Luzes",
      "w.lights.notFound": "Nenhuma luz com este nome",
      "w.lights.on": "Ligada",
      "w.lights.off": "Desligada",
      "w.lights.brightness": "Brilho",
      "w.lights.temperature": "Temperatura da cor",
      "w.lights.err.network": "Não é possível contactar a luz. Verifique o endereço IP e se está na rede.",
      "w.lights.err.notLocal": "Este endereço não está na sua rede local. Introduza o endereço IP local da luz.",
      "w.lights.err.notLight": "Algo respondeu, mas não é uma luz Elgato. Verifique o endereço e a porta (9123).",
      "w.lights.refused": "A luz não aceitou a alteração"
    },
    "catalog": {
      "Lights": "Luzes",
      "Light name (empty = all lights)": "Nome da luz (vazio = todas)",
      "Allow controlling the lights from the phone": "Permitir controlar as luzes a partir do telemóvel",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Luzes Elgato na sua rede, como uma Key Light: se cada uma está ligada, o brilho e a temperatura da cor, com um interruptor e controlos deslizantes se o permitir. Configure-as em Definições › Ligações › Luzes."
    }
  },
  "pt-BR": {
    "strings": {
      "s.lights.title": "Luzes",
      "s.lights.enable": "Ler luzes Elgato (para o widget Luzes)",
      "s.lights.hint": "Para luzes Elgato na sua rede local, como uma Key Light. Digite o endereço IP de cada luz, como o roteador o mostra. Uma luz só é consultada enquanto uma página ativada a mostra. Ela só muda a partir de um widget Luzes cuja própria opção permita, desativada por padrão. O celular nunca recebe o endereço.",
      "s.lights.add": "＋ Adicionar uma luz",
      "s.lights.testOk": "Encontrada: {name}",
      "w.lights.turnOn": "Ative as luzes em Configurações › Conexões › Luzes",
      "w.lights.none": "Adicione uma luz em Configurações › Conexões › Luzes",
      "w.lights.notFound": "Nenhuma luz com este nome",
      "w.lights.on": "Ligada",
      "w.lights.off": "Desligada",
      "w.lights.brightness": "Brilho",
      "w.lights.temperature": "Temperatura de cor",
      "w.lights.err.network": "Não foi possível acessar a luz. Verifique o endereço IP e se ela está na rede.",
      "w.lights.err.notLocal": "Este endereço não está na sua rede local. Digite o endereço IP local da luz.",
      "w.lights.err.notLight": "Algo respondeu, mas não é uma luz Elgato. Verifique o endereço e a porta (9123).",
      "w.lights.refused": "A luz não aceitou a alteração"
    },
    "catalog": {
      "Lights": "Luzes",
      "Light name (empty = all lights)": "Nome da luz (vazio = todas)",
      "Allow controlling the lights from the phone": "Permitir controlar as luzes pelo celular",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Luzes Elgato na sua rede, como uma Key Light: se cada uma está ligada, o brilho e a temperatura de cor, com um interruptor e controles deslizantes se você permitir. Configure em Configurações › Conexões › Luzes."
    }
  },
  "ro": {
    "strings": {
      "s.lights.title": "Lumini",
      "s.lights.enable": "Citește luminile Elgato (pentru widgetul Lumini)",
      "s.lights.hint": "Pentru lumini Elgato din rețeaua ta locală, cum ar fi un Key Light. Introdu adresa IP a fiecărei lumini, așa cum o afișează routerul. O lumină este întrebată doar cât timp o pagină activată o arată. Se schimbă doar dintr-un widget Lumini a cărui opțiune permite asta, dezactivată implicit. Telefonul nu primește niciodată adresa.",
      "s.lights.add": "＋ Adaugă o lumină",
      "s.lights.testOk": "Găsită: {name}",
      "w.lights.turnOn": "Activează luminile în Setări › Conexiuni › Lumini",
      "w.lights.none": "Adaugă o lumină în Setări › Conexiuni › Lumini",
      "w.lights.notFound": "Nicio lumină cu acest nume",
      "w.lights.on": "Aprinsă",
      "w.lights.off": "Stinsă",
      "w.lights.brightness": "Luminozitate",
      "w.lights.temperature": "Temperatura culorii",
      "w.lights.err.network": "Lumina nu poate fi contactată. Verifică adresa IP și dacă este în rețea.",
      "w.lights.err.notLocal": "Această adresă nu este în rețeaua ta locală. Introdu adresa IP locală a luminii.",
      "w.lights.err.notLight": "Ceva a răspuns, dar nu este o lumină Elgato. Verifică adresa și portul (9123).",
      "w.lights.refused": "Lumina nu a acceptat modificarea"
    },
    "catalog": {
      "Lights": "Lumini",
      "Light name (empty = all lights)": "Numele luminii (gol = toate)",
      "Allow controlling the lights from the phone": "Permite controlul luminilor de pe telefon",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Lumini Elgato din rețeaua ta, cum ar fi un Key Light: dacă fiecare este aprinsă, luminozitatea și temperatura culorii, cu un comutator și glisoare dacă permiți. Configurează-le în Setări › Conexiuni › Lumini."
    }
  },
  "nl": {
    "strings": {
      "s.lights.title": "Lampen",
      "s.lights.enable": "Elgato-lampen uitlezen (voor de widget Lampen)",
      "s.lights.hint": "Voor Elgato-lampen in je lokale netwerk, zoals een Key Light. Vul het IP-adres van elke lamp in, zoals je router het toont. Een lamp wordt alleen bevraagd zolang een ingeschakelde pagina hem toont. Hij verandert alleen vanuit een Lampen-widget waarvan de eigen optie dat toestaat; die staat standaard uit. De telefoon krijgt het adres nooit.",
      "s.lights.add": "＋ Lamp toevoegen",
      "s.lights.testOk": "Gevonden: {name}",
      "w.lights.turnOn": "Zet de lampen aan in Instellingen › Verbindingen › Lampen",
      "w.lights.none": "Voeg een lamp toe in Instellingen › Verbindingen › Lampen",
      "w.lights.notFound": "Geen lamp met deze naam",
      "w.lights.on": "Aan",
      "w.lights.off": "Uit",
      "w.lights.brightness": "Helderheid",
      "w.lights.temperature": "Kleurtemperatuur",
      "w.lights.err.network": "De lamp is niet bereikbaar. Controleer het IP-adres en of de lamp in het netwerk zit.",
      "w.lights.err.notLocal": "Dit adres ligt niet in je lokale netwerk. Vul het lokale IP-adres van de lamp in.",
      "w.lights.err.notLight": "Er kwam antwoord, maar niet van een Elgato-lamp. Controleer het adres en de poort (9123).",
      "w.lights.refused": "De lamp nam de wijziging niet over"
    },
    "catalog": {
      "Lights": "Lampen",
      "Light name (empty = all lights)": "Naam van de lamp (leeg = alle lampen)",
      "Allow controlling the lights from the phone": "Bediening van de lampen vanaf de telefoon toestaan",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Elgato-lampen in je netwerk, zoals een Key Light: of elke lamp aan is, de helderheid en de kleurtemperatuur, met een schakelaar en schuifregelaars als je dat toestaat. Stel ze in via Instellingen › Verbindingen › Lampen."
    }
  },
  "pl": {
    "strings": {
      "s.lights.title": "Światła",
      "s.lights.enable": "Odczytuj światła Elgato (dla widżetu Światła)",
      "s.lights.hint": "Dla świateł Elgato w sieci lokalnej, takich jak Key Light. Wpisz adres IP każdego światła, tak jak pokazuje go router. Światło jest odpytywane tylko wtedy, gdy pokazuje je włączona strona. Zmienia się tylko z widżetu Światła, którego własna opcja na to pozwala; domyślnie jest wyłączona. Telefon nigdy nie dostaje adresu.",
      "s.lights.add": "＋ Dodaj światło",
      "s.lights.testOk": "Znaleziono: {name}",
      "w.lights.turnOn": "Włącz światła w Ustawienia › Połączenia › Światła",
      "w.lights.none": "Dodaj światło w Ustawienia › Połączenia › Światła",
      "w.lights.notFound": "Brak światła o tej nazwie",
      "w.lights.on": "Włączone",
      "w.lights.off": "Wyłączone",
      "w.lights.brightness": "Jasność",
      "w.lights.temperature": "Temperatura barwowa",
      "w.lights.err.network": "Nie można połączyć się ze światłem. Sprawdź adres IP i to, czy jest w sieci.",
      "w.lights.err.notLocal": "Ten adres nie należy do sieci lokalnej. Wpisz lokalny adres IP światła.",
      "w.lights.err.notLight": "Coś odpowiedziało, ale nie światło Elgato. Sprawdź adres i port (9123).",
      "w.lights.refused": "Światło nie przyjęło zmiany"
    },
    "catalog": {
      "Lights": "Światła",
      "Light name (empty = all lights)": "Nazwa światła (puste = wszystkie)",
      "Allow controlling the lights from the phone": "Zezwól na sterowanie światłami z telefonu",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Światła Elgato w Twojej sieci, takie jak Key Light: czy każde jest włączone, jego jasność i temperatura barwowa, z przełącznikiem i suwakami, jeśli na to pozwolisz. Skonfiguruj je w Ustawienia › Połączenia › Światła."
    }
  },
  "ru": {
    "strings": {
      "s.lights.title": "Свет",
      "s.lights.enable": "Читать светильники Elgato (для виджета «Свет»)",
      "s.lights.hint": "Для светильников Elgato в вашей локальной сети, например Key Light. Введите IP-адрес каждого светильника, как его показывает роутер. Светильник опрашивается, только пока его показывает включённая страница. Он меняется только из виджета «Свет», собственный параметр которого это разрешает; по умолчанию он выключен. Телефон никогда не получает адрес.",
      "s.lights.add": "＋ Добавить светильник",
      "s.lights.testOk": "Найдено: {name}",
      "w.lights.turnOn": "Включите свет в Настройки › Подключения › Свет",
      "w.lights.none": "Добавьте светильник в Настройки › Подключения › Свет",
      "w.lights.notFound": "Нет светильника с таким именем",
      "w.lights.on": "Включён",
      "w.lights.off": "Выключен",
      "w.lights.brightness": "Яркость",
      "w.lights.temperature": "Цветовая температура",
      "w.lights.err.network": "Светильник недоступен. Проверьте его IP-адрес и что он в сети.",
      "w.lights.err.notLocal": "Этот адрес не в вашей локальной сети. Введите локальный IP-адрес светильника.",
      "w.lights.err.notLight": "Что-то ответило, но это не светильник Elgato. Проверьте адрес и порт (9123).",
      "w.lights.refused": "Светильник не принял изменение"
    },
    "catalog": {
      "Lights": "Свет",
      "Light name (empty = all lights)": "Имя светильника (пусто = все)",
      "Allow controlling the lights from the phone": "Разрешить управление светом с телефона",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Светильники Elgato в вашей сети, например Key Light: включён ли каждый, его яркость и цветовая температура, с переключателем и ползунками, если вы разрешите. Настройте их в Настройки › Подключения › Свет."
    }
  },
  "el": {
    "strings": {
      "s.lights.title": "Φώτα",
      "s.lights.enable": "Ανάγνωση φώτων Elgato (για το widget Φώτα)",
      "s.lights.hint": "Για φώτα Elgato στο τοπικό σας δίκτυο, όπως ένα Key Light. Εισαγάγετε τη διεύθυνση IP κάθε φωτός, όπως τη δείχνει ο δρομολογητής σας. Ένα φως ερωτάται μόνο όσο το δείχνει μια ενεργή σελίδα. Αλλάζει μόνο από ένα widget Φώτα του οποίου η επιλογή το επιτρέπει, απενεργοποιημένη από προεπιλογή. Το τηλέφωνο δεν λαμβάνει ποτέ τη διεύθυνση.",
      "s.lights.add": "＋ Προσθήκη φωτός",
      "s.lights.testOk": "Βρέθηκε: {name}",
      "w.lights.turnOn": "Ενεργοποιήστε τα φώτα στο Ρυθμίσεις › Συνδέσεις › Φώτα",
      "w.lights.none": "Προσθέστε ένα φως στο Ρυθμίσεις › Συνδέσεις › Φώτα",
      "w.lights.notFound": "Δεν υπάρχει φως με αυτό το όνομα",
      "w.lights.on": "Αναμμένο",
      "w.lights.off": "Σβηστό",
      "w.lights.brightness": "Φωτεινότητα",
      "w.lights.temperature": "Θερμοκρασία χρώματος",
      "w.lights.err.network": "Δεν είναι δυνατή η σύνδεση με το φως. Ελέγξτε τη διεύθυνση IP και ότι βρίσκεται στο δίκτυο.",
      "w.lights.err.notLocal": "Αυτή η διεύθυνση δεν είναι στο τοπικό σας δίκτυο. Εισαγάγετε την τοπική διεύθυνση IP του φωτός.",
      "w.lights.err.notLight": "Κάτι απάντησε, αλλά όχι ένα φως Elgato. Ελέγξτε τη διεύθυνση και τη θύρα (9123).",
      "w.lights.refused": "Το φως δεν δέχτηκε την αλλαγή"
    },
    "catalog": {
      "Lights": "Φώτα",
      "Light name (empty = all lights)": "Όνομα φωτός (κενό = όλα)",
      "Allow controlling the lights from the phone": "Να επιτρέπεται ο έλεγχος των φώτων από το τηλέφωνο",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Φώτα Elgato στο δίκτυό σας, όπως ένα Key Light: αν το καθένα είναι αναμμένο, η φωτεινότητα και η θερμοκρασία χρώματος, με διακόπτη και ρυθμιστικά αν το επιτρέψετε. Ρυθμίστε τα στο Ρυθμίσεις › Συνδέσεις › Φώτα."
    }
  },
  "vi": {
    "strings": {
      "s.lights.title": "Đèn",
      "s.lights.enable": "Đọc đèn Elgato (cho widget Đèn)",
      "s.lights.hint": "Dành cho đèn Elgato trong mạng nội bộ của bạn, chẳng hạn Key Light. Nhập địa chỉ IP của từng đèn như bộ định tuyến hiển thị. Đèn chỉ được hỏi khi một trang đang bật hiển thị nó. Đèn chỉ thay đổi từ widget Đèn có tùy chọn riêng cho phép, mặc định là tắt. Điện thoại không bao giờ nhận được địa chỉ.",
      "s.lights.add": "＋ Thêm đèn",
      "s.lights.testOk": "Đã tìm thấy: {name}",
      "w.lights.turnOn": "Bật đèn trong Cài đặt › Kết nối › Đèn",
      "w.lights.none": "Thêm đèn trong Cài đặt › Kết nối › Đèn",
      "w.lights.notFound": "Không có đèn nào mang tên này",
      "w.lights.on": "Bật",
      "w.lights.off": "Tắt",
      "w.lights.brightness": "Độ sáng",
      "w.lights.temperature": "Nhiệt độ màu",
      "w.lights.err.network": "Không kết nối được với đèn. Hãy kiểm tra địa chỉ IP và đèn có trong mạng không.",
      "w.lights.err.notLocal": "Địa chỉ này không thuộc mạng nội bộ của bạn. Hãy nhập địa chỉ IP nội bộ của đèn.",
      "w.lights.err.notLight": "Có thiết bị trả lời nhưng không phải đèn Elgato. Hãy kiểm tra địa chỉ và cổng (9123).",
      "w.lights.refused": "Đèn không nhận thay đổi"
    },
    "catalog": {
      "Lights": "Đèn",
      "Light name (empty = all lights)": "Tên đèn (để trống = tất cả)",
      "Allow controlling the lights from the phone": "Cho phép điều khiển đèn từ điện thoại",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Đèn Elgato trong mạng của bạn, chẳng hạn Key Light: từng đèn đang bật hay tắt, độ sáng và nhiệt độ màu, kèm công tắc và thanh trượt nếu bạn cho phép. Thiết lập trong Cài đặt › Kết nối › Đèn."
    }
  },
  "zh": {
    "strings": {
      "s.lights.title": "灯光",
      "s.lights.enable": "读取 Elgato 灯（用于灯光小组件）",
      "s.lights.hint": "适用于本地网络中的 Elgato 灯，例如 Key Light。请按路由器中显示的内容输入每盏灯的 IP 地址。只有已启用的页面显示某盏灯时才会查询它。只有自身选项允许的灯光小组件才能更改灯，该选项默认关闭。手机永远不会收到地址。",
      "s.lights.add": "＋ 添加灯",
      "s.lights.testOk": "已找到：{name}",
      "w.lights.turnOn": "在 设置 › 连接 › 灯光 中开启",
      "w.lights.none": "在 设置 › 连接 › 灯光 中添加灯",
      "w.lights.notFound": "没有这个名称的灯",
      "w.lights.on": "开",
      "w.lights.off": "关",
      "w.lights.brightness": "亮度",
      "w.lights.temperature": "色温",
      "w.lights.err.network": "无法连接到灯。请检查 IP 地址以及灯是否在网络中。",
      "w.lights.err.notLocal": "此地址不在您的本地网络中。请输入灯的本地 IP 地址。",
      "w.lights.err.notLight": "有设备应答，但不是 Elgato 灯。请检查地址和端口（9123）。",
      "w.lights.refused": "灯未接受更改"
    },
    "catalog": {
      "Lights": "灯光",
      "Light name (empty = all lights)": "灯的名称（留空 = 全部）",
      "Allow controlling the lights from the phone": "允许从手机控制灯",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "网络中的 Elgato 灯，例如 Key Light：每盏灯是否开启、亮度和色温；如果您允许，还有开关和滑块。请在 设置 › 连接 › 灯光 中设置。"
    }
  },
  "ja": {
    "strings": {
      "s.lights.title": "ライト",
      "s.lights.enable": "Elgato ライトを読み取る（ライト ウィジェット用）",
      "s.lights.hint": "Key Light など、ローカルネットワーク上の Elgato ライト用です。各ライトの IP アドレスを、ルーターに表示されるとおりに入力してください。ライトへの問い合わせは、有効なページに表示されている間だけ行います。変更できるのは、ウィジェット自身のオプションで許可したライト ウィジェットからだけで、初期設定はオフです。アドレスがスマートフォンに送られることはありません。",
      "s.lights.add": "＋ ライトを追加",
      "s.lights.testOk": "見つかりました: {name}",
      "w.lights.turnOn": "設定 › 接続 › ライト でオンにしてください",
      "w.lights.none": "設定 › 接続 › ライト でライトを追加してください",
      "w.lights.notFound": "この名前のライトはありません",
      "w.lights.on": "オン",
      "w.lights.off": "オフ",
      "w.lights.brightness": "明るさ",
      "w.lights.temperature": "色温度",
      "w.lights.err.network": "ライトに接続できません。IP アドレスと、ネットワークにつながっているかを確認してください。",
      "w.lights.err.notLocal": "このアドレスはローカルネットワーク上にありません。ライトのローカル IP アドレスを入力してください。",
      "w.lights.err.notLight": "応答がありましたが、Elgato ライトではありません。アドレスとポート（9123）を確認してください。",
      "w.lights.refused": "ライトが変更を受け付けませんでした"
    },
    "catalog": {
      "Lights": "ライト",
      "Light name (empty = all lights)": "ライト名（空欄 = すべて）",
      "Allow controlling the lights from the phone": "スマートフォンからのライトの操作を許可",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Key Light など、ネットワーク上の Elgato ライト。それぞれのオン/オフ、明るさ、色温度を表示し、許可すればスイッチとスライダーも使えます。設定 › 接続 › ライト で設定します。"
    }
  },
  "ko": {
    "strings": {
      "s.lights.title": "조명",
      "s.lights.enable": "Elgato 조명 읽기(조명 위젯용)",
      "s.lights.hint": "Key Light 같은 로컬 네트워크의 Elgato 조명용입니다. 공유기에 표시된 대로 각 조명의 IP 주소를 입력하세요. 활성화된 페이지에 조명이 표시되는 동안에만 조명에 묻습니다. 자체 옵션으로 허용한 조명 위젯에서만 조명을 바꿀 수 있으며, 기본값은 꺼짐입니다. 주소는 휴대폰으로 전송되지 않습니다.",
      "s.lights.add": "＋ 조명 추가",
      "s.lights.testOk": "찾음: {name}",
      "w.lights.turnOn": "설정 › 연결 › 조명에서 켜세요",
      "w.lights.none": "설정 › 연결 › 조명에서 조명을 추가하세요",
      "w.lights.notFound": "이 이름의 조명이 없습니다",
      "w.lights.on": "켜짐",
      "w.lights.off": "꺼짐",
      "w.lights.brightness": "밝기",
      "w.lights.temperature": "색온도",
      "w.lights.err.network": "조명에 연결할 수 없습니다. IP 주소와 네트워크 연결을 확인하세요.",
      "w.lights.err.notLocal": "이 주소는 로컬 네트워크에 없습니다. 조명의 로컬 IP 주소를 입력하세요.",
      "w.lights.err.notLight": "응답은 있지만 Elgato 조명이 아닙니다. 주소와 포트(9123)를 확인하세요.",
      "w.lights.refused": "조명이 변경을 받아들이지 않았습니다"
    },
    "catalog": {
      "Lights": "조명",
      "Light name (empty = all lights)": "조명 이름 (비우면 모든 조명)",
      "Allow controlling the lights from the phone": "휴대폰에서 조명 제어 허용",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Key Light 같은 네트워크의 Elgato 조명: 각 조명이 켜져 있는지, 밝기와 색온도를 보여 주며, 허용하면 스위치와 슬라이더도 표시됩니다. 설정 › 연결 › 조명에서 설정하세요."
    }
  },
  "id": {
    "strings": {
      "s.lights.title": "Lampu",
      "s.lights.enable": "Baca lampu Elgato (untuk widget Lampu)",
      "s.lights.hint": "Untuk lampu Elgato di jaringan lokal Anda, seperti Key Light. Masukkan alamat IP setiap lampu seperti yang ditampilkan router. Lampu hanya ditanya selama halaman aktif menampilkannya. Lampu hanya berubah dari widget Lampu yang opsinya mengizinkan, nonaktif secara bawaan. Ponsel tidak pernah menerima alamatnya.",
      "s.lights.add": "＋ Tambah lampu",
      "s.lights.testOk": "Ditemukan: {name}",
      "w.lights.turnOn": "Nyalakan lampu di Pengaturan › Koneksi › Lampu",
      "w.lights.none": "Tambahkan lampu di Pengaturan › Koneksi › Lampu",
      "w.lights.notFound": "Tidak ada lampu dengan nama ini",
      "w.lights.on": "Menyala",
      "w.lights.off": "Mati",
      "w.lights.brightness": "Kecerahan",
      "w.lights.temperature": "Suhu warna",
      "w.lights.err.network": "Lampu tidak dapat dijangkau. Periksa alamat IP dan apakah lampu ada di jaringan.",
      "w.lights.err.notLocal": "Alamat ini tidak ada di jaringan lokal Anda. Masukkan alamat IP lokal lampu.",
      "w.lights.err.notLight": "Ada yang menjawab, tetapi bukan lampu Elgato. Periksa alamat dan port (9123).",
      "w.lights.refused": "Lampu tidak menerima perubahan"
    },
    "catalog": {
      "Lights": "Lampu",
      "Light name (empty = all lights)": "Nama lampu (kosong = semua lampu)",
      "Allow controlling the lights from the phone": "Izinkan mengontrol lampu dari ponsel",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Lampu Elgato di jaringan Anda, seperti Key Light: apakah masing-masing menyala, kecerahan dan suhu warnanya, dengan sakelar dan penggeser jika Anda mengizinkan. Atur di Pengaturan › Koneksi › Lampu."
    }
  },
  "th": {
    "strings": {
      "s.lights.title": "ไฟ",
      "s.lights.enable": "อ่านไฟ Elgato (สำหรับวิดเจ็ตไฟ)",
      "s.lights.hint": "สำหรับไฟ Elgato ในเครือข่ายภายในของคุณ เช่น Key Light ป้อนที่อยู่ IP ของไฟแต่ละดวงตามที่เราเตอร์แสดง ระบบจะถามไฟเฉพาะเมื่อหน้าที่เปิดใช้แสดงไฟนั้น ไฟจะเปลี่ยนได้จากวิดเจ็ตไฟที่ตัวเลือกของตัวเองอนุญาตเท่านั้น ซึ่งปิดไว้เป็นค่าเริ่มต้น โทรศัพท์จะไม่ได้รับที่อยู่นี้",
      "s.lights.add": "＋ เพิ่มไฟ",
      "s.lights.testOk": "พบแล้ว: {name}",
      "w.lights.turnOn": "เปิดใช้ไฟใน การตั้งค่า › การเชื่อมต่อ › ไฟ",
      "w.lights.none": "เพิ่มไฟใน การตั้งค่า › การเชื่อมต่อ › ไฟ",
      "w.lights.notFound": "ไม่มีไฟชื่อนี้",
      "w.lights.on": "เปิด",
      "w.lights.off": "ปิด",
      "w.lights.brightness": "ความสว่าง",
      "w.lights.temperature": "อุณหภูมิสี",
      "w.lights.err.network": "เชื่อมต่อกับไฟไม่ได้ ตรวจสอบที่อยู่ IP และดูว่าไฟอยู่ในเครือข่าย",
      "w.lights.err.notLocal": "ที่อยู่นี้ไม่ได้อยู่ในเครือข่ายภายในของคุณ ป้อนที่อยู่ IP ภายในของไฟ",
      "w.lights.err.notLight": "มีอุปกรณ์ตอบกลับ แต่ไม่ใช่ไฟ Elgato ตรวจสอบที่อยู่และพอร์ต (9123)",
      "w.lights.refused": "ไฟไม่รับการเปลี่ยนแปลง"
    },
    "catalog": {
      "Lights": "ไฟ",
      "Light name (empty = all lights)": "ชื่อไฟ (ว่าง = ทุกดวง)",
      "Allow controlling the lights from the phone": "อนุญาตให้ควบคุมไฟจากโทรศัพท์",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "ไฟ Elgato ในเครือข่ายของคุณ เช่น Key Light: แต่ละดวงเปิดอยู่หรือไม่ ความสว่าง และอุณหภูมิสี พร้อมสวิตช์และแถบเลื่อนหากคุณอนุญาต ตั้งค่าใน การตั้งค่า › การเชื่อมต่อ › ไฟ"
    }
  },
  "uk": {
    "strings": {
      "s.lights.title": "Світло",
      "s.lights.enable": "Читати світильники Elgato (для віджета «Світло»)",
      "s.lights.hint": "Для світильників Elgato у вашій локальній мережі, наприклад Key Light. Введіть IP-адресу кожного світильника, як її показує роутер. Світильник опитується, лише поки його показує ввімкнена сторінка. Він змінюється лише з віджета «Світло», власний параметр якого це дозволяє; типово він вимкнений. Телефон ніколи не отримує адресу.",
      "s.lights.add": "＋ Додати світильник",
      "s.lights.testOk": "Знайдено: {name}",
      "w.lights.turnOn": "Увімкніть світло у Налаштування › Підключення › Світло",
      "w.lights.none": "Додайте світильник у Налаштування › Підключення › Світло",
      "w.lights.notFound": "Немає світильника з такою назвою",
      "w.lights.on": "Увімкнено",
      "w.lights.off": "Вимкнено",
      "w.lights.brightness": "Яскравість",
      "w.lights.temperature": "Колірна температура",
      "w.lights.err.network": "Світильник недоступний. Перевірте його IP-адресу та чи він у мережі.",
      "w.lights.err.notLocal": "Ця адреса не у вашій локальній мережі. Введіть локальну IP-адресу світильника.",
      "w.lights.err.notLight": "Щось відповіло, але це не світильник Elgato. Перевірте адресу й порт (9123).",
      "w.lights.refused": "Світильник не прийняв зміну"
    },
    "catalog": {
      "Lights": "Світло",
      "Light name (empty = all lights)": "Назва світильника (порожньо = усі)",
      "Allow controlling the lights from the phone": "Дозволити керувати світлом із телефона",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Світильники Elgato у вашій мережі, наприклад Key Light: чи ввімкнено кожен, його яскравість і колірна температура, з перемикачем і повзунками, якщо ви дозволите. Налаштуйте їх у Налаштування › Підключення › Світло."
    }
  },
  "hi": {
    "strings": {
      "s.lights.title": "लाइटें",
      "s.lights.enable": "Elgato लाइटें पढ़ें (लाइटें विजेट के लिए)",
      "s.lights.hint": "आपके स्थानीय नेटवर्क की Elgato लाइटों के लिए, जैसे Key Light। हर लाइट का IP पता वैसे ही दर्ज करें जैसा आपका राउटर दिखाता है। लाइट से तभी पूछा जाता है जब कोई चालू पेज उसे दिखाता है। वह केवल उस लाइटें विजेट से बदलती है जिसका अपना विकल्प इसकी अनुमति देता है, जो डिफ़ॉल्ट रूप से बंद है। फ़ोन को पता कभी नहीं मिलता।",
      "s.lights.add": "＋ लाइट जोड़ें",
      "s.lights.testOk": "मिली: {name}",
      "w.lights.turnOn": "सेटिंग्स › कनेक्शन › लाइटें में चालू करें",
      "w.lights.none": "सेटिंग्स › कनेक्शन › लाइटें में लाइट जोड़ें",
      "w.lights.notFound": "इस नाम की कोई लाइट नहीं है",
      "w.lights.on": "चालू",
      "w.lights.off": "बंद",
      "w.lights.brightness": "चमक",
      "w.lights.temperature": "रंग तापमान",
      "w.lights.err.network": "लाइट तक नहीं पहुँचा जा सका। उसका IP पता जाँचें और देखें कि वह नेटवर्क पर है।",
      "w.lights.err.notLocal": "यह पता आपके स्थानीय नेटवर्क पर नहीं है। लाइट का स्थानीय IP पता दर्ज करें।",
      "w.lights.err.notLight": "किसी ने जवाब दिया, लेकिन वह Elgato लाइट नहीं है। पता और पोर्ट (9123) जाँचें।",
      "w.lights.refused": "लाइट ने बदलाव स्वीकार नहीं किया"
    },
    "catalog": {
      "Lights": "लाइटें",
      "Light name (empty = all lights)": "लाइट का नाम (खाली = सभी लाइटें)",
      "Allow controlling the lights from the phone": "फ़ोन से लाइटें नियंत्रित करने दें",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "आपके नेटवर्क की Elgato लाइटें, जैसे Key Light: हर एक चालू है या नहीं, उसकी चमक और रंग तापमान, और आपकी अनुमति हो तो स्विच और स्लाइडर भी। इन्हें सेटिंग्स › कनेक्शन › लाइटें में सेट करें।"
    }
  },
  "cs": {
    "strings": {
      "s.lights.title": "Světla",
      "s.lights.enable": "Číst světla Elgato (pro widget Světla)",
      "s.lights.hint": "Pro světla Elgato v místní síti, například Key Light. Zadejte IP adresu každého světla tak, jak ji ukazuje router. Světlo je dotazováno, jen když ho zobrazuje zapnutá stránka. Mění se jen z widgetu Světla, jehož vlastní volba to dovoluje; ve výchozím stavu je vypnutá. Telefon adresu nikdy nedostane.",
      "s.lights.add": "＋ Přidat světlo",
      "s.lights.testOk": "Nalezeno: {name}",
      "w.lights.turnOn": "Zapněte světla v Nastavení › Připojení › Světla",
      "w.lights.none": "Přidejte světlo v Nastavení › Připojení › Světla",
      "w.lights.notFound": "Žádné světlo s tímto názvem",
      "w.lights.on": "Zapnuto",
      "w.lights.off": "Vypnuto",
      "w.lights.brightness": "Jas",
      "w.lights.temperature": "Teplota barev",
      "w.lights.err.network": "Světlo není dostupné. Zkontrolujte jeho IP adresu a zda je v síti.",
      "w.lights.err.notLocal": "Tato adresa není ve vaší místní síti. Zadejte místní IP adresu světla.",
      "w.lights.err.notLight": "Něco odpovědělo, ale není to světlo Elgato. Zkontrolujte adresu a port (9123).",
      "w.lights.refused": "Světlo změnu nepřijalo"
    },
    "catalog": {
      "Lights": "Světla",
      "Light name (empty = all lights)": "Název světla (prázdné = všechna)",
      "Allow controlling the lights from the phone": "Povolit ovládání světel z telefonu",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "Světla Elgato ve vaší síti, například Key Light: zda je každé zapnuté, jeho jas a teplota barev, s přepínačem a posuvníky, pokud to dovolíte. Nastavte je v Nastavení › Připojení › Světla."
    }
  },
  "ar": {
    "strings": {
      "s.lights.title": "الأضواء",
      "s.lights.enable": "قراءة أضواء Elgato (لأداة الأضواء)",
      "s.lights.hint": "لأضواء Elgato على شبكتك المحلية، مثل Key Light. أدخل عنوان IP لكل ضوء كما يعرضه جهاز التوجيه. لا يُسأل الضوء إلا أثناء عرضه في صفحة مفعّلة. ولا يتغير إلا من أداة أضواء يسمح خيارها الخاص بذلك، وهو متوقف افتراضيًا. لا يصل العنوان إلى الهاتف أبدًا.",
      "s.lights.add": "＋ إضافة ضوء",
      "s.lights.testOk": "تم العثور على: {name}",
      "w.lights.turnOn": "فعّل الأضواء في الإعدادات › الاتصالات › الأضواء",
      "w.lights.none": "أضف ضوءًا في الإعدادات › الاتصالات › الأضواء",
      "w.lights.notFound": "لا يوجد ضوء بهذا الاسم",
      "w.lights.on": "مضاء",
      "w.lights.off": "مطفأ",
      "w.lights.brightness": "السطوع",
      "w.lights.temperature": "حرارة اللون",
      "w.lights.err.network": "يتعذر الوصول إلى الضوء. تحقق من عنوان IP ومن أنه على الشبكة.",
      "w.lights.err.notLocal": "هذا العنوان ليس على شبكتك المحلية. أدخل عنوان IP المحلي للضوء.",
      "w.lights.err.notLight": "ردّ جهاز ما، لكنه ليس ضوء Elgato. تحقق من العنوان والمنفذ (9123).",
      "w.lights.refused": "لم يقبل الضوء التغيير"
    },
    "catalog": {
      "Lights": "الأضواء",
      "Light name (empty = all lights)": "اسم الضوء (فارغ = كل الأضواء)",
      "Allow controlling the lights from the phone": "السماح بالتحكم في الأضواء من الهاتف",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "أضواء Elgato على شبكتك، مثل Key Light: هل كل منها مضاء، وسطوعه وحرارة لونه، مع مفتاح وأشرطة تمرير إذا سمحت بذلك. اضبطها في الإعدادات › الاتصالات › الأضواء."
    }
  },
  "zh-Hant": {
    "strings": {
      "s.lights.title": "燈光",
      "s.lights.enable": "讀取 Elgato 燈（用於燈光小工具）",
      "s.lights.hint": "適用於區域網路中的 Elgato 燈，例如 Key Light。請依路由器顯示的內容輸入每盞燈的 IP 位址。只有已啟用的頁面顯示某盞燈時才會查詢它。只有自身選項允許的燈光小工具才能變更燈，該選項預設關閉。手機永遠不會收到位址。",
      "s.lights.add": "＋ 新增燈",
      "s.lights.testOk": "已找到：{name}",
      "w.lights.turnOn": "在 設定 › 連線 › 燈光 中開啟",
      "w.lights.none": "在 設定 › 連線 › 燈光 中新增燈",
      "w.lights.notFound": "沒有這個名稱的燈",
      "w.lights.on": "開",
      "w.lights.off": "關",
      "w.lights.brightness": "亮度",
      "w.lights.temperature": "色溫",
      "w.lights.err.network": "無法連線到燈。請檢查 IP 位址以及燈是否在網路中。",
      "w.lights.err.notLocal": "此位址不在您的區域網路中。請輸入燈的區域 IP 位址。",
      "w.lights.err.notLight": "有裝置回應，但不是 Elgato 燈。請檢查位址和連接埠（9123）。",
      "w.lights.refused": "燈未接受變更"
    },
    "catalog": {
      "Lights": "燈光",
      "Light name (empty = all lights)": "燈的名稱（留空 = 全部）",
      "Allow controlling the lights from the phone": "允許從手機控制燈",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "網路中的 Elgato 燈，例如 Key Light：每盞燈是否開啟、亮度和色溫；如果您允許，還有開關和滑桿。請在 設定 › 連線 › 燈光 中設定。"
    }
  },
  "fa": {
    "strings": {
      "s.lights.title": "چراغ‌ها",
      "s.lights.enable": "خواندن چراغ‌های Elgato (برای ویجت چراغ‌ها)",
      "s.lights.hint": "برای چراغ‌های Elgato در شبکهٔ محلی شما، مانند Key Light. نشانی IP هر چراغ را همان‌طور که مودم نشان می‌دهد وارد کنید. از چراغ فقط زمانی پرسیده می‌شود که صفحه‌ای فعال آن را نشان دهد. چراغ فقط از ویجت چراغ‌هایی تغییر می‌کند که گزینهٔ خودش اجازه دهد؛ این گزینه به‌طور پیش‌فرض خاموش است. تلفن هرگز نشانی را دریافت نمی‌کند.",
      "s.lights.add": "＋ افزودن چراغ",
      "s.lights.testOk": "پیدا شد: {name}",
      "w.lights.turnOn": "چراغ‌ها را در تنظیمات › اتصال‌ها › چراغ‌ها روشن کنید",
      "w.lights.none": "در تنظیمات › اتصال‌ها › چراغ‌ها یک چراغ اضافه کنید",
      "w.lights.notFound": "چراغی با این نام نیست",
      "w.lights.on": "روشن",
      "w.lights.off": "خاموش",
      "w.lights.brightness": "روشنایی",
      "w.lights.temperature": "دمای رنگ",
      "w.lights.err.network": "چراغ در دسترس نیست. نشانی IP و اتصال آن به شبکه را بررسی کنید.",
      "w.lights.err.notLocal": "این نشانی در شبکهٔ محلی شما نیست. نشانی IP محلی چراغ را وارد کنید.",
      "w.lights.err.notLight": "چیزی پاسخ داد، اما چراغ Elgato نیست. نشانی و درگاه (9123) را بررسی کنید.",
      "w.lights.refused": "چراغ تغییر را نپذیرفت"
    },
    "catalog": {
      "Lights": "چراغ‌ها",
      "Light name (empty = all lights)": "نام چراغ (خالی = همهٔ چراغ‌ها)",
      "Allow controlling the lights from the phone": "اجازهٔ کنترل چراغ‌ها از تلفن",
      "Elgato lights on your network, such as a Key Light: whether each one is on, its brightness and its color temperature, with a switch and sliders if you allow it. Set them up in Settings › Connections › Lights.": "چراغ‌های Elgato در شبکهٔ شما، مانند Key Light: روشن بودن هر کدام، روشنایی و دمای رنگ آن، همراه با کلید و لغزنده در صورت اجازهٔ شما. آن‌ها را در تنظیمات › اتصال‌ها › چراغ‌ها تنظیم کنید."
    }
  }
}));
