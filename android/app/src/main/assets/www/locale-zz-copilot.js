'use strict';
// English panel labels use the literal fallback in tp(), not a partial PANEL.en table.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Choose which hosts signed in with the GitHub CLI (gh) to show in GitHub tasks.",
      "s.github.hosts": "GitHub hosts",
      "s.github.notSignedIn": "Not signed in now",
      "s.github.findHosts": "Find hosts",
      "s.github.account": "Account",
      "s.github.oldGh": "GitHub CLI (gh) 2.81.0 or later is required to select multiple hosts.",
      "s.github.discoveryError": "Could not discover GitHub hosts.",
      "s.quotas.copilotHint": "Copilot is off by default. Sign in with gh auth login. PhoneBox requests quotas for the selected hosts with gh api --hostname at most once every 5 minutes, and only when Copilot is checked here and an enabled page shows its quotas. PhoneBox does not read or send the token.",
      "s.copilot.title": "GitHub Copilot sessions",
      "s.copilot.hint": "Show GitHub Copilot app and CLI sessions on the AI sessions widget (off by default). PhoneBox reads session metadata only, never prompts or replies. On Windows, watching WSL reads running distributions only. Copilot quotas are configured with the other AI quota providers.",
      "s.copilot.sessions": "Show GitHub Copilot sessions on this computer",
      "s.copilot.watchWsl": "Watch GitHub Copilot sessions in running WSL distributions (Windows only; works without the host switch; a stopped distribution is never started)",
      "s.copilot.shareSessionTitles": "Show GitHub Copilot session titles on the phone (off by default)"
    },
    "catalog": {
      "Copilot": "Copilot"
    }
  },
  "tr": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "GitHub CLI (gh) ile oturum açtığınız sunuculardan hangilerinin GitHub görevlerinde gösterileceğini seçin.",
      "s.github.hosts": "GitHub sunucuları",
      "s.github.notSignedIn": "Şu anda oturum açılmadı",
      "s.github.findHosts": "Sunucuları bul",
      "s.github.account": "Hesap",
      "s.github.oldGh": "Birden fazla sunucu seçmek için GitHub CLI (gh) 2.81.0 veya üzeri gerekir.",
      "s.github.discoveryError": "GitHub sunucuları bulunamadı.",
      "s.quotas.copilotHint": "Copilot varsayılan olarak kapalıdır. gh auth login ile oturum açın. PhoneBox, seçili sunucuların kotalarını gh api --hostname ile en sık 5 dakikada bir, yalnızca Copilot burada seçiliyse ve etkin bir sayfa kotalarını gösteriyorsa sorgular. PhoneBox belirteci okumaz veya göndermez.",
      "s.copilot.title": "GitHub Copilot oturumları",
      "s.copilot.hint": "GitHub Copilot uygulama ve CLI oturumlarını yapay zekâ oturumları widget'ında göster (varsayılan olarak kapalı). PhoneBox yalnızca oturum meta verilerini okur; istemleri veya yanıtları asla okumaz. Windows'ta WSL izleme yalnızca çalışan dağıtımları okur. Copilot kotaları diğer yapay zekâ kota sağlayıcılarıyla yapılandırılır.",
      "s.copilot.sessions": "Bu bilgisayardaki GitHub Copilot oturumlarını göster",
      "s.copilot.watchWsl": "Çalışan WSL dağıtımlarındaki GitHub Copilot oturumlarını izle (yalnızca Windows; ana makine anahtarı olmadan çalışır; durdurulmuş bir dağıtım asla başlatılmaz)",
      "s.copilot.shareSessionTitles": "GitHub Copilot oturum başlıklarını telefonda göster (varsayılan olarak kapalı)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Premium istekler",
      "Could not list GitHub hosts.": "GitHub sunucuları bulunamadı.",
      "GitHub request failed.": "GitHub isteği başarısız oldu.",
      "Chat": "Sohbet",
      "Completions": "Tamamlamalar",
      "Run gh auth login to sign in to GitHub.": "GitHub’da oturum açmak için gh auth login komutunu çalıştırın.",
      "GitHub did not report usable Copilot quotas.": "GitHub kullanılabilir Copilot kotası bildirmedi.",
      "GitHub refused the Copilot quota request.": "GitHub Copilot kota isteğini reddetti.",
      "Could not reach GitHub for Copilot quotas.": "Copilot kotaları için GitHub’a ulaşılamadı."
    }
  },
  "de": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Wähle, welche Hosts mit Anmeldung über die GitHub CLI (gh) in den GitHub-Aufgaben angezeigt werden.",
      "s.github.hosts": "GitHub-Hosts",
      "s.github.notSignedIn": "Jetzt nicht angemeldet",
      "s.github.findHosts": "Hosts suchen",
      "s.github.account": "Konto",
      "s.github.oldGh": "Um mehrere Hosts auszuwählen, brauchst du die GitHub CLI (gh) ab Version 2.81.0.",
      "s.github.discoveryError": "GitHub-Hosts konnten nicht ermittelt werden.",
      "s.quotas.copilotHint": "Copilot ist standardmäßig aus. Melde dich mit gh auth login an. PhoneBox fragt die Kontingente der ausgewählten Hosts mit gh api --hostname höchstens einmal alle 5 Minuten ab, und nur, wenn Copilot hier aktiviert ist und eine aktive Seite seine Kontingente zeigt. PhoneBox liest und sendet das Token nicht.",
      "s.copilot.title": "GitHub Copilot-Sitzungen",
      "s.copilot.hint": "GitHub Copilot App- und CLI-Sitzungen im Widget für KI-Sitzungen anzeigen (standardmäßig aus). PhoneBox liest nur Sitzungsmetadaten, niemals Prompts oder Antworten. Unter Windows liest die WSL-Überwachung nur laufende Distributionen. Copilot-Kontingente werden mit den anderen KI-Kontingentanbietern eingerichtet.",
      "s.copilot.sessions": "GitHub Copilot-Sitzungen auf diesem Computer anzeigen",
      "s.copilot.watchWsl": "GitHub Copilot-Sitzungen in laufenden WSL-Distributionen überwachen (nur Windows; funktioniert ohne den Host-Schalter; eine gestoppte Distribution wird nie gestartet)",
      "s.copilot.shareSessionTitles": "Titel der GitHub Copilot-Sitzungen auf dem Telefon anzeigen (standardmäßig aus)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Premium-Anfragen",
      "Could not list GitHub hosts.": "GitHub-Hosts konnten nicht ermittelt werden.",
      "GitHub request failed.": "GitHub-Anfrage fehlgeschlagen.",
      "Chat": "Chat",
      "Completions": "Vervollständigungen",
      "Run gh auth login to sign in to GitHub.": "Führe gh auth login aus, um dich bei GitHub anzumelden.",
      "GitHub did not report usable Copilot quotas.": "GitHub hat keine nutzbaren Copilot-Kontingente gemeldet.",
      "GitHub refused the Copilot quota request.": "GitHub hat die Copilot-Kontingentabfrage abgelehnt.",
      "Could not reach GitHub for Copilot quotas.": "GitHub war für die Copilot-Kontingentabfrage nicht erreichbar."
    }
  },
  "fr": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Choisissez les hôtes sur lesquels vous êtes connecté via la CLI GitHub (gh) à afficher dans les tâches GitHub.",
      "s.github.hosts": "Hôtes GitHub",
      "s.github.notSignedIn": "Non connecté actuellement",
      "s.github.findHosts": "Trouver les hôtes",
      "s.github.account": "Compte",
      "s.github.oldGh": "La CLI GitHub (gh) version 2.81.0 ou ultérieure est requise pour sélectionner plusieurs hôtes.",
      "s.github.discoveryError": "Impossible de détecter les hôtes GitHub.",
      "s.quotas.copilotHint": "Copilot est désactivé par défaut. Connectez-vous avec gh auth login. PhoneBox interroge les quotas des hôtes sélectionnés avec gh api --hostname, au plus une fois toutes les 5 minutes et seulement si Copilot est coché ici et qu’une page active affiche ses quotas. PhoneBox ne lit ni n’envoie le jeton.",
      "s.copilot.title": "Sessions GitHub Copilot",
      "s.copilot.hint": "Afficher les sessions GitHub Copilot de l'app et de la CLI dans le widget Sessions IA (désactivé par défaut). PhoneBox lit uniquement les métadonnées des sessions, jamais les prompts ni les réponses. Sous Windows, la surveillance WSL lit uniquement les distributions en cours d'exécution. Les quotas Copilot se configurent avec les autres fournisseurs de quotas IA.",
      "s.copilot.sessions": "Afficher les sessions GitHub Copilot sur cet ordinateur",
      "s.copilot.watchWsl": "Surveiller les sessions GitHub Copilot dans les distributions WSL en cours d'exécution (Windows uniquement ; fonctionne sans l'interrupteur de l'hôte ; une distribution arrêtée n'est jamais démarrée)",
      "s.copilot.shareSessionTitles": "Afficher les titres des sessions GitHub Copilot sur le téléphone (désactivé par défaut)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Requêtes premium",
      "Could not list GitHub hosts.": "Impossible de détecter les hôtes GitHub.",
      "GitHub request failed.": "Échec de la requête GitHub.",
      "Chat": "Discussion",
      "Completions": "Complétions",
      "Run gh auth login to sign in to GitHub.": "Exécutez gh auth login pour vous connecter à GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub n’a fourni aucun quota Copilot utilisable.",
      "GitHub refused the Copilot quota request.": "GitHub a refusé la demande de quotas Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Impossible de joindre GitHub pour obtenir les quotas Copilot."
    }
  },
  "es": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Elige en qué servidores con sesión iniciada mediante la CLI de GitHub (gh) quieres consultar tus tareas de GitHub.",
      "s.github.hosts": "Servidores de GitHub",
      "s.github.notSignedIn": "No iniciado sesión ahora",
      "s.github.findHosts": "Buscar servidores",
      "s.github.account": "Cuenta",
      "s.github.oldGh": "Para seleccionar varios servidores, necesitas la CLI de GitHub (gh) 2.81.0 o posterior.",
      "s.github.discoveryError": "No se pudieron detectar los servidores de GitHub.",
      "s.quotas.copilotHint": "Copilot está desactivado por defecto. Inicia sesión con gh auth login. PhoneBox consulta las cuotas de los servidores seleccionados con gh api --hostname, como máximo una vez cada 5 minutos y solo si Copilot está marcado aquí y una página activa muestra sus cuotas. PhoneBox no lee ni envía el token.",
      "s.copilot.title": "Sesiones de GitHub Copilot",
      "s.copilot.hint": "Muestra las sesiones de la app y la CLI de GitHub Copilot en el widget de sesiones de IA (desactivado por defecto). PhoneBox solo lee metadatos de sesión, nunca prompts ni respuestas. En Windows, la vigilancia de WSL lee solo las distribuciones en ejecución. Las cuotas de Copilot se configuran con los demás proveedores de cuotas de IA.",
      "s.copilot.sessions": "Mostrar las sesiones de GitHub Copilot en este equipo",
      "s.copilot.watchWsl": "Vigilar las sesiones de GitHub Copilot en las distribuciones WSL en ejecución (solo Windows; funciona sin el interruptor del host; nunca se inicia una distribución detenida)",
      "s.copilot.shareSessionTitles": "Mostrar los títulos de las sesiones de GitHub Copilot en el teléfono (desactivado por defecto)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Solicitudes prémium",
      "Could not list GitHub hosts.": "No se pudieron detectar los servidores de GitHub.",
      "GitHub request failed.": "Falló la solicitud a GitHub.",
      "Chat": "Chat",
      "Completions": "Autocompletados",
      "Run gh auth login to sign in to GitHub.": "Ejecuta gh auth login para iniciar sesión en GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub no proporcionó cuotas de Copilot utilizables.",
      "GitHub refused the Copilot quota request.": "GitHub rechazó la consulta de cuotas de Copilot.",
      "Could not reach GitHub for Copilot quotas.": "No se pudo contactar con GitHub para consultar las cuotas de Copilot."
    }
  },
  "it": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Scegli quali host a cui hai effettuato l’accesso tramite la CLI di GitHub (gh) mostrare nelle attività di GitHub.",
      "s.github.hosts": "Host di GitHub",
      "s.github.notSignedIn": "Non connesso ora",
      "s.github.findHosts": "Trova host",
      "s.github.account": "Account",
      "s.github.oldGh": "Per selezionare più host è necessaria la CLI di GitHub (gh) 2.81.0 o successiva.",
      "s.github.discoveryError": "Impossibile rilevare gli host di GitHub.",
      "s.quotas.copilotHint": "Copilot è disattivato per impostazione predefinita. Accedi con gh auth login. PhoneBox richiede le quote degli host selezionati con gh api --hostname, al massimo una volta ogni 5 minuti e solo se Copilot è selezionato qui e una pagina attiva mostra le sue quote. PhoneBox non legge né invia il token.",
      "s.copilot.title": "Sessioni di GitHub Copilot",
      "s.copilot.hint": "Mostra le sessioni dell'app e della CLI di GitHub Copilot nel widget delle sessioni IA (disattivato per impostazione predefinita). PhoneBox legge solo i metadati delle sessioni, mai prompt o risposte. In Windows, il monitoraggio WSL legge solo le distribuzioni in esecuzione. Le quote di Copilot si configurano con gli altri provider di quote IA.",
      "s.copilot.sessions": "Mostra le sessioni di GitHub Copilot su questo computer",
      "s.copilot.watchWsl": "Monitora le sessioni di GitHub Copilot nelle distribuzioni WSL in esecuzione (solo Windows; funziona senza l'interruttore dell'host; una distribuzione ferma non viene mai avviata)",
      "s.copilot.shareSessionTitles": "Mostra i titoli delle sessioni di GitHub Copilot sul telefono (disattivato per impostazione predefinita)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Richieste premium",
      "Could not list GitHub hosts.": "Impossibile rilevare gli host di GitHub.",
      "GitHub request failed.": "Richiesta a GitHub non riuscita.",
      "Chat": "Chat",
      "Completions": "Completamenti",
      "Run gh auth login to sign in to GitHub.": "Esegui gh auth login per accedere a GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub non ha restituito quote Copilot utilizzabili.",
      "GitHub refused the Copilot quota request.": "GitHub ha rifiutato la richiesta delle quote Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Impossibile contattare GitHub per ottenere le quote Copilot."
    }
  },
  "pt": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Escolha os servidores onde iniciou sessão com a CLI do GitHub (gh) a apresentar nas tarefas do GitHub.",
      "s.github.hosts": "Servidores do GitHub",
      "s.github.notSignedIn": "Sem sessão iniciada agora",
      "s.github.findHosts": "Procurar servidores",
      "s.github.account": "Conta",
      "s.github.oldGh": "É necessária a versão 2.81.0 ou posterior da CLI do GitHub (gh) para selecionar vários servidores.",
      "s.github.discoveryError": "Não foi possível detetar os servidores do GitHub.",
      "s.quotas.copilotHint": "O Copilot está desligado por omissão. Inicie sessão com gh auth login. O PhoneBox consulta as quotas dos servidores selecionados com gh api --hostname, no máximo uma vez a cada 5 minutos e apenas se o Copilot estiver selecionado aqui e uma página ativa mostrar as suas quotas. O PhoneBox não lê nem envia o token.",
      "s.copilot.title": "Sessões do GitHub Copilot",
      "s.copilot.hint": "Mostra as sessões da app e da CLI do GitHub Copilot no widget de sessões de IA (desativado por predefinição). O PhoneBox lê apenas metadados das sessões, nunca prompts ou respostas. No Windows, a monitorização WSL lê apenas as distribuições em execução. As quotas do Copilot configuram-se com os outros fornecedores de quotas de IA.",
      "s.copilot.sessions": "Mostrar as sessões do GitHub Copilot neste computador",
      "s.copilot.watchWsl": "Monitorizar as sessões do GitHub Copilot nas distribuições WSL em execução (apenas Windows; funciona sem o interruptor do anfitrião; uma distribuição parada nunca é iniciada)",
      "s.copilot.shareSessionTitles": "Mostrar os títulos das sessões do GitHub Copilot no telefone (desativado por predefinição)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Pedidos premium",
      "Could not list GitHub hosts.": "Não foi possível detetar os servidores do GitHub.",
      "GitHub request failed.": "O pedido ao GitHub falhou.",
      "Chat": "Conversas",
      "Completions": "Conclusões de código",
      "Run gh auth login to sign in to GitHub.": "Execute gh auth login para iniciar sessão no GitHub.",
      "GitHub did not report usable Copilot quotas.": "O GitHub não forneceu quotas utilizáveis do Copilot.",
      "GitHub refused the Copilot quota request.": "O GitHub recusou a consulta das quotas do Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Não foi possível contactar o GitHub para consultar as quotas do Copilot."
    }
  },
  "pt-BR": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Escolha os servidores em que você entrou pela CLI do GitHub (gh) para exibir nas tarefas do GitHub.",
      "s.github.hosts": "Servidores do GitHub",
      "s.github.notSignedIn": "Sem sessão iniciada agora",
      "s.github.findHosts": "Encontrar hosts",
      "s.github.account": "Conta",
      "s.github.oldGh": "Para selecionar vários servidores, é necessário usar a CLI do GitHub (gh) 2.81.0 ou posterior.",
      "s.github.discoveryError": "Não foi possível detectar os servidores do GitHub.",
      "s.quotas.copilotHint": "O Copilot vem desativado. Entre com gh auth login. O PhoneBox consulta as cotas dos servidores selecionados com gh api --hostname, no máximo uma vez a cada 5 minutos e só se o Copilot estiver marcado aqui e uma página ativa exibir as cotas dele. O PhoneBox não lê nem envia o token.",
      "s.copilot.title": "Sessões do GitHub Copilot",
      "s.copilot.hint": "Mostra as sessões do app e da CLI do GitHub Copilot no widget de sessões de IA (desativado por padrão). O PhoneBox lê apenas metadados das sessões, nunca prompts ou respostas. No Windows, o monitoramento WSL lê apenas as distribuições em execução. As cotas do Copilot são configuradas com os outros provedores de cotas de IA.",
      "s.copilot.sessions": "Mostrar as sessões do GitHub Copilot neste computador",
      "s.copilot.watchWsl": "Monitorar as sessões do GitHub Copilot nas distribuições WSL em execução (apenas Windows; funciona sem o interruptor do host; uma distribuição parada nunca é iniciada)",
      "s.copilot.shareSessionTitles": "Mostrar os títulos das sessões do GitHub Copilot no telefone (desativado por padrão)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Solicitações premium",
      "Could not list GitHub hosts.": "Não foi possível detectar os servidores do GitHub.",
      "GitHub request failed.": "Falha na solicitação ao GitHub.",
      "Chat": "Conversas",
      "Completions": "Autocompletar",
      "Run gh auth login to sign in to GitHub.": "Execute gh auth login para entrar no GitHub.",
      "GitHub did not report usable Copilot quotas.": "O GitHub não retornou cotas utilizáveis do Copilot.",
      "GitHub refused the Copilot quota request.": "O GitHub recusou a consulta de cotas do Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Não foi possível acessar o GitHub para consultar as cotas do Copilot."
    }
  },
  "ro": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Alege serverele pe care te-ai autentificat prin CLI-ul GitHub (gh) care să apară în sarcinile GitHub.",
      "s.github.hosts": "Servere GitHub",
      "s.github.notSignedIn": "Nu ești autentificat acum",
      "s.github.findHosts": "Găsește serverele",
      "s.github.account": "Cont",
      "s.github.oldGh": "Pentru a selecta mai multe servere, ai nevoie de CLI-ul GitHub (gh) 2.81.0 sau mai nou.",
      "s.github.discoveryError": "Serverele GitHub nu au putut fi detectate.",
      "s.quotas.copilotHint": "Copilot este dezactivat implicit. Autentifică-te cu gh auth login. PhoneBox solicită cotele pentru serverele selectate cu gh api --hostname, cel mult o dată la 5 minute și numai dacă ai bifat Copilot aici și o pagină activă îi afișează cotele. PhoneBox nu citește și nu trimite tokenul.",
      "s.copilot.title": "Sesiuni GitHub Copilot",
      "s.copilot.hint": "Afișează sesiunile aplicației și CLI-ului GitHub Copilot în widgetul de sesiuni IA (dezactivat implicit). PhoneBox citește doar metadatele sesiunilor, niciodată prompturile sau răspunsurile. În Windows, monitorizarea WSL citește doar distribuțiile care rulează. Cotele Copilot se configurează cu ceilalți furnizori de cote IA.",
      "s.copilot.sessions": "Afișează sesiunile GitHub Copilot de pe acest computer",
      "s.copilot.watchWsl": "Monitorizează sesiunile GitHub Copilot în distribuțiile WSL care rulează (doar Windows; funcționează fără comutatorul gazdă; o distribuție oprită nu este pornită niciodată)",
      "s.copilot.shareSessionTitles": "Afișează titlurile sesiunilor GitHub Copilot pe telefon (dezactivat implicit)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Cereri premium",
      "Could not list GitHub hosts.": "Serverele GitHub nu au putut fi detectate.",
      "GitHub request failed.": "Solicitarea către GitHub a eșuat.",
      "Chat": "Conversații",
      "Completions": "Completări",
      "Run gh auth login to sign in to GitHub.": "Rulează gh auth login pentru a te autentifica pe GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub nu a furnizat cote Copilot utilizabile.",
      "GitHub refused the Copilot quota request.": "GitHub a refuzat cererea pentru cotele Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Nu s-a putut accesa GitHub pentru a afla cotele Copilot."
    }
  },
  "nl": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Kies welke hosts waarop je via de GitHub CLI (gh) bent aangemeld je wilt tonen in GitHub-taken.",
      "s.github.hosts": "GitHub-hosts",
      "s.github.notSignedIn": "Nu niet ingelogd",
      "s.github.findHosts": "Hosts zoeken",
      "s.github.account": "Account",
      "s.github.oldGh": "Om meerdere hosts te selecteren heb je GitHub CLI (gh) 2.81.0 of hoger nodig.",
      "s.github.discoveryError": "GitHub-hosts konden niet worden gevonden.",
      "s.quotas.copilotHint": "Copilot staat standaard uit. Meld je aan met gh auth login. PhoneBox vraagt de quota voor de geselecteerde hosts op met gh api --hostname, hoogstens eens per 5 minuten en alleen als Copilot hier is aangevinkt en een ingeschakelde pagina de quota toont. PhoneBox leest of verzendt het token niet.",
      "s.copilot.title": "GitHub Copilot-sessies",
      "s.copilot.hint": "Toon GitHub Copilot-app- en CLI-sessies in de AI-sessiewidget (standaard uit). PhoneBox leest alleen sessiemetagegevens, nooit prompts of antwoorden. Op Windows leest WSL-bewaking alleen actieve distributies. Copilot-quota worden ingesteld bij de andere AI-quotaproviders.",
      "s.copilot.sessions": "GitHub Copilot-sessies op deze computer tonen",
      "s.copilot.watchWsl": "GitHub Copilot-sessies in actieve WSL-distributies volgen (alleen Windows; werkt zonder de schakelaar van de host; een gestopte distributie wordt nooit gestart)",
      "s.copilot.shareSessionTitles": "Titels van GitHub Copilot-sessies op de telefoon tonen (standaard uit)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Premiumverzoeken",
      "Could not list GitHub hosts.": "GitHub-hosts konden niet worden gevonden.",
      "GitHub request failed.": "Verzoek aan GitHub mislukt.",
      "Chat": "Chat",
      "Completions": "Aanvullingen",
      "Run gh auth login to sign in to GitHub.": "Voer gh auth login uit om je aan te melden bij GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub heeft geen bruikbare Copilot-quota gemeld.",
      "GitHub refused the Copilot quota request.": "GitHub heeft het verzoek om Copilot-quota geweigerd.",
      "Could not reach GitHub for Copilot quotas.": "GitHub was niet bereikbaar om de Copilot-quota op te halen."
    }
  },
  "pl": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Wybierz, z których serwerów, na których zalogowano się przez GitHub CLI (gh), wyświetlać zadania GitHub.",
      "s.github.hosts": "Serwery GitHub",
      "s.github.notSignedIn": "Brak zalogowania",
      "s.github.findHosts": "Znajdź serwery",
      "s.github.account": "Konto",
      "s.github.oldGh": "Wybór wielu serwerów wymaga GitHub CLI (gh) w wersji 2.81.0 lub nowszej.",
      "s.github.discoveryError": "Nie udało się wykryć serwerów GitHub.",
      "s.quotas.copilotHint": "Copilot jest domyślnie wyłączony. Zaloguj się poleceniem gh auth login. PhoneBox pobiera limity wybranych serwerów poleceniem gh api --hostname, najwyżej raz na 5 minut i tylko gdy Copilot jest tu zaznaczony, a włączona strona wyświetla jego limity. PhoneBox nie odczytuje ani nie wysyła tokenu.",
      "s.copilot.title": "Sesje GitHub Copilot",
      "s.copilot.hint": "Pokaż sesje aplikacji i CLI GitHub Copilot w widżecie sesji AI (domyślnie wyłączone). PhoneBox odczytuje tylko metadane sesji, nigdy monitów ani odpowiedzi. W systemie Windows obserwacja WSL odczytuje tylko uruchomione dystrybucje. Limity Copilot konfiguruje się razem z innymi dostawcami limitów AI.",
      "s.copilot.sessions": "Pokaż sesje GitHub Copilot na tym komputerze",
      "s.copilot.watchWsl": "Obserwuj sesje GitHub Copilot w uruchomionych dystrybucjach WSL (tylko Windows; działa bez przełącznika hosta; zatrzymana dystrybucja nigdy nie jest uruchamiana)",
      "s.copilot.shareSessionTitles": "Pokaż tytuły sesji GitHub Copilot na telefonie (domyślnie wyłączone)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Żądania premium",
      "Could not list GitHub hosts.": "Nie udało się wykryć serwerów GitHub.",
      "GitHub request failed.": "Żądanie do GitHub nie powiodło się.",
      "Chat": "Czat",
      "Completions": "Uzupełnienia",
      "Run gh auth login to sign in to GitHub.": "Uruchom polecenie gh auth login, aby zalogować się do GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub nie zwrócił użytecznych limitów Copilot.",
      "GitHub refused the Copilot quota request.": "GitHub odrzucił żądanie limitów Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Nie udało się połączyć z GitHub, aby odczytać limity Copilot."
    }
  },
  "ru": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Выберите, с каких серверов, на которых выполнен вход через GitHub CLI (gh), показывать задачи GitHub.",
      "s.github.hosts": "Серверы GitHub",
      "s.github.notSignedIn": "Сейчас вход не выполнен",
      "s.github.findHosts": "Найти серверы",
      "s.github.account": "Учётная запись",
      "s.github.oldGh": "Для выбора нескольких серверов требуется GitHub CLI (gh) версии 2.81.0 или новее.",
      "s.github.discoveryError": "Не удалось обнаружить серверы GitHub.",
      "s.quotas.copilotHint": "Copilot по умолчанию выключен. Войдите с помощью команды gh auth login. PhoneBox запрашивает квоты для выбранных серверов командой gh api --hostname не чаще раза в 5 минут и только если здесь выбран Copilot и его квоты показаны на включённой странице. PhoneBox не читает и не отправляет токен.",
      "s.copilot.title": "Сессии GitHub Copilot",
      "s.copilot.hint": "Показывать сессии приложения и CLI GitHub Copilot в виджете сессий ИИ (по умолчанию выключено). PhoneBox читает только метаданные сессий и никогда не читает запросы или ответы. В Windows отслеживание WSL читает только запущенные дистрибутивы. Квоты Copilot настраиваются вместе с другими поставщиками квот ИИ.",
      "s.copilot.sessions": "Показывать сессии GitHub Copilot на этом компьютере",
      "s.copilot.watchWsl": "Отслеживать сессии GitHub Copilot в запущенных дистрибутивах WSL (только Windows; работает без переключателя хоста; остановленный дистрибутив никогда не запускается)",
      "s.copilot.shareSessionTitles": "Показывать заголовки сессий GitHub Copilot на телефоне (по умолчанию выключено)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Премиум-запросы",
      "Could not list GitHub hosts.": "Не удалось обнаружить серверы GitHub.",
      "GitHub request failed.": "Ошибка запроса к GitHub.",
      "Chat": "Чат",
      "Completions": "Дополнения кода",
      "Run gh auth login to sign in to GitHub.": "Выполните gh auth login, чтобы войти в GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub не вернул пригодные данные о квотах Copilot.",
      "GitHub refused the Copilot quota request.": "GitHub отклонил запрос квот Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Не удалось связаться с GitHub для получения квот Copilot."
    }
  },
  "el": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Επίλεξε από ποιους διακομιστές στους οποίους έχεις συνδεθεί μέσω του GitHub CLI (gh) θα εμφανίζονται εργασίες GitHub.",
      "s.github.hosts": "Διακομιστές GitHub",
      "s.github.notSignedIn": "Δεν είστε συνδεδεμένοι τώρα",
      "s.github.findHosts": "Εύρεση διακομιστών",
      "s.github.account": "Λογαριασμός",
      "s.github.oldGh": "Για την επιλογή πολλών διακομιστών απαιτείται GitHub CLI (gh) 2.81.0 ή νεότερο.",
      "s.github.discoveryError": "Δεν ήταν δυνατός ο εντοπισμός διακομιστών GitHub.",
      "s.quotas.copilotHint": "Το Copilot είναι απενεργοποιημένο από προεπιλογή. Συνδεθείτε με gh auth login. Το PhoneBox ζητά τα όρια για τους επιλεγμένους διακομιστές με gh api --hostname, το πολύ μία φορά ανά 5 λεπτά και μόνο αν το Copilot είναι επιλεγμένο εδώ και μια ενεργή σελίδα δείχνει τα όριά του. Το PhoneBox δεν διαβάζει ούτε στέλνει το διακριτικό.",
      "s.copilot.title": "Συνεδρίες GitHub Copilot",
      "s.copilot.hint": "Εμφάνιση συνεδριών εφαρμογής και CLI του GitHub Copilot στο γραφικό στοιχείο συνεδριών AI (απενεργοποιημένο από προεπιλογή). Το PhoneBox διαβάζει μόνο μεταδεδομένα συνεδριών, ποτέ προτροπές ή απαντήσεις. Στα Windows, η παρακολούθηση WSL διαβάζει μόνο ενεργές διανομές. Τα όρια Copilot ρυθμίζονται με τους άλλους παρόχους ορίων AI.",
      "s.copilot.sessions": "Εμφάνιση συνεδριών GitHub Copilot σε αυτόν τον υπολογιστή",
      "s.copilot.watchWsl": "Παρακολούθηση συνεδριών GitHub Copilot στις ενεργές διανομές WSL (μόνο Windows; λειτουργεί χωρίς τον διακόπτη του κεντρικού υπολογιστή· μια σταματημένη διανομή δεν ξεκινά ποτέ)",
      "s.copilot.shareSessionTitles": "Εμφάνιση τίτλων συνεδριών GitHub Copilot στο τηλέφωνο (απενεργοποιημένο από προεπιλογή)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Αιτήματα premium",
      "Could not list GitHub hosts.": "Δεν ήταν δυνατός ο εντοπισμός διακομιστών GitHub.",
      "GitHub request failed.": "Το αίτημα προς το GitHub απέτυχε.",
      "Chat": "Συνομιλία",
      "Completions": "Συμπληρώσεις",
      "Run gh auth login to sign in to GitHub.": "Εκτελέστε gh auth login για να συνδεθείτε στο GitHub.",
      "GitHub did not report usable Copilot quotas.": "Το GitHub δεν έδωσε αξιοποιήσιμα όρια για το Copilot.",
      "GitHub refused the Copilot quota request.": "Το GitHub απέρριψε το αίτημα για τα όρια του Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Δεν ήταν δυνατή η σύνδεση στο GitHub για τα όρια του Copilot."
    }
  },
  "vi": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Chọn những máy chủ đã đăng nhập bằng GitHub CLI (gh) để hiển thị công việc GitHub.",
      "s.github.hosts": "Máy chủ GitHub",
      "s.github.notSignedIn": "Hiện chưa đăng nhập",
      "s.github.findHosts": "Tìm máy chủ",
      "s.github.account": "Tài khoản",
      "s.github.oldGh": "Cần GitHub CLI (gh) 2.81.0 trở lên để chọn nhiều máy chủ.",
      "s.github.discoveryError": "Không thể tìm thấy các máy chủ GitHub.",
      "s.quotas.copilotHint": "Copilot mặc định tắt. Hãy đăng nhập bằng gh auth login. PhoneBox dùng gh api --hostname để truy vấn hạn mức của các máy chủ đã chọn, tối đa một lần mỗi 5 phút và chỉ khi bật Copilot tại đây và có trang đang bật hiển thị hạn mức của Copilot. PhoneBox không đọc hay gửi mã thông báo.",
      "s.copilot.title": "Phiên GitHub Copilot",
      "s.copilot.hint": "Hiển thị các phiên ứng dụng và CLI GitHub Copilot trên tiện ích phiên AI (tắt theo mặc định). PhoneBox chỉ đọc siêu dữ liệu phiên, không bao giờ đọc lời nhắc hoặc phản hồi. Trên Windows, theo dõi WSL chỉ đọc các bản phân phối đang chạy. Hạn mức Copilot được cấu hình cùng các nhà cung cấp hạn mức AI khác.",
      "s.copilot.sessions": "Hiển thị các phiên GitHub Copilot trên máy tính này",
      "s.copilot.watchWsl": "Theo dõi các phiên GitHub Copilot trong các bản phân phối WSL đang chạy (chỉ Windows; hoạt động không cần công tắc máy chủ; bản phân phối đã dừng không bao giờ được khởi động)",
      "s.copilot.shareSessionTitles": "Hiển thị tiêu đề phiên GitHub Copilot trên điện thoại (tắt theo mặc định)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Yêu cầu cao cấp",
      "Could not list GitHub hosts.": "Không thể tìm thấy các máy chủ GitHub.",
      "GitHub request failed.": "Yêu cầu đến GitHub không thành công.",
      "Chat": "Trò chuyện",
      "Completions": "Hoàn thành mã",
      "Run gh auth login to sign in to GitHub.": "Chạy lệnh gh auth login để đăng nhập GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub không trả về hạn mức Copilot có thể dùng được.",
      "GitHub refused the Copilot quota request.": "GitHub từ chối yêu cầu xem hạn mức Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Không thể kết nối với GitHub để lấy hạn mức Copilot."
    }
  },
  "zh": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "选择要显示 GitHub 任务的主机。只能选择已通过 GitHub CLI (gh) 登录的主机。",
      "s.github.hosts": "GitHub 主机",
      "s.github.notSignedIn": "当前未登录",
      "s.github.findHosts": "查找主机",
      "s.github.account": "账户",
      "s.github.oldGh": "选择多个主机需要 GitHub CLI (gh) 2.81.0 或更高版本。",
      "s.github.discoveryError": "无法发现 GitHub 主机。",
      "s.quotas.copilotHint": "Copilot 默认关闭。请使用 gh auth login 登录。仅在此处勾选 Copilot 且有已启用的页面显示其配额时，PhoneBox 才会使用 gh api --hostname 查询所选主机的配额，每 5 分钟最多查询一次。PhoneBox 不读取或发送令牌。",
      "s.copilot.title": "GitHub Copilot 会话",
      "s.copilot.hint": "在 AI 会话小组件中显示 GitHub Copilot 应用和 CLI 会话（默认关闭）。PhoneBox 只读取会话元数据，绝不读取提示或回复。在 Windows 上，WSL 监视只读取正在运行的发行版。Copilot 配额与其他 AI 配额提供程序一起配置。",
      "s.copilot.sessions": "显示此计算机上的 GitHub Copilot 会话",
      "s.copilot.watchWsl": "监视正在运行的 WSL 发行版中的 GitHub Copilot 会话（仅限 Windows；无需开启主机开关即可使用；绝不会启动已停止的发行版）",
      "s.copilot.shareSessionTitles": "在手机上显示 GitHub Copilot 会话标题（默认关闭）"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "高级请求",
      "Could not list GitHub hosts.": "无法发现 GitHub 主机。",
      "GitHub request failed.": "GitHub 请求失败。",
      "Chat": "聊天",
      "Completions": "代码补全",
      "Run gh auth login to sign in to GitHub.": "请运行 gh auth login 以登录 GitHub。",
      "GitHub did not report usable Copilot quotas.": "GitHub 未返回可用的 Copilot 配额。",
      "GitHub refused the Copilot quota request.": "GitHub 拒绝了 Copilot 配额查询。",
      "Could not reach GitHub for Copilot quotas.": "无法连接到 GitHub 查询 Copilot 配额。"
    }
  },
  "ja": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "GitHub CLI (gh) でサインイン済みのホストから、GitHub タスクを表示するホストを選択します。",
      "s.github.hosts": "GitHub ホスト",
      "s.github.notSignedIn": "現在サインインしていません",
      "s.github.findHosts": "ホストを検索",
      "s.github.account": "アカウント",
      "s.github.oldGh": "複数のホストを選択するには、GitHub CLI (gh) 2.81.0 以降が必要です。",
      "s.github.discoveryError": "GitHub ホストを検出できませんでした。",
      "s.quotas.copilotHint": "Copilot は既定でオフです。gh auth login でサインインしてください。ここで Copilot がオンで、有効なページに使用枠が表示されている場合に限り、PhoneBox は gh api --hostname で選択したホストの使用枠を最短 5 分間隔で取得します。PhoneBox はトークンの読み取りや送信を行いません。",
      "s.copilot.title": "GitHub Copilot セッション",
      "s.copilot.hint": "GitHub Copilot アプリと CLI のセッションを AI セッションウィジェットに表示します（既定ではオフ）。PhoneBox はセッションのメタデータのみを読み取り、プロンプトや応答は読み取りません。Windows では、WSL の監視は実行中のディストリビューションのみを読み取ります。Copilot のクォータは他の AI クォータプロバイダーと一緒に設定します。",
      "s.copilot.sessions": "このコンピューターの GitHub Copilot セッションを表示",
      "s.copilot.watchWsl": "実行中の WSL ディストリビューションの GitHub Copilot セッションを監視（Windows のみ。ホストのスイッチなしで動作し、停止したディストリビューションは起動しません）",
      "s.copilot.shareSessionTitles": "GitHub Copilot セッションのタイトルをスマートフォンに表示（既定ではオフ）"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "プレミアム リクエスト",
      "Could not list GitHub hosts.": "GitHub ホストを検出できませんでした。",
      "GitHub request failed.": "GitHub へのリクエストに失敗しました。",
      "Chat": "チャット",
      "Completions": "コード補完",
      "Run gh auth login to sign in to GitHub.": "gh auth login を実行して GitHub にサインインしてください。",
      "GitHub did not report usable Copilot quotas.": "GitHub から利用可能な Copilot 使用枠が返されませんでした。",
      "GitHub refused the Copilot quota request.": "GitHub が Copilot 使用枠の取得要求を拒否しました。",
      "Could not reach GitHub for Copilot quotas.": "Copilot 使用枠の取得のために GitHub に接続できませんでした。"
    }
  },
  "ko": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "GitHub CLI (gh)로 로그인한 호스트 중에서 GitHub 작업에 표시할 호스트를 선택하세요.",
      "s.github.hosts": "GitHub 호스트",
      "s.github.notSignedIn": "현재 로그인되지 않음",
      "s.github.findHosts": "호스트 찾기",
      "s.github.account": "계정",
      "s.github.oldGh": "여러 호스트를 선택하려면 GitHub CLI (gh) 2.81.0 이상이 필요합니다.",
      "s.github.discoveryError": "GitHub 호스트를 찾을 수 없습니다.",
      "s.quotas.copilotHint": "Copilot은 기본적으로 꺼져 있습니다. gh auth login으로 로그인하세요. 여기서 Copilot을 켜고 활성화된 페이지에 할당량이 표시될 때만 PhoneBox가 gh api --hostname으로 선택한 호스트의 할당량을 최소 5분 간격으로 조회합니다. PhoneBox는 토큰을 읽거나 전송하지 않습니다.",
      "s.copilot.title": "GitHub Copilot 세션",
      "s.copilot.hint": "AI 세션 위젯에 GitHub Copilot 앱 및 CLI 세션을 표시합니다(기본적으로 꺼짐). PhoneBox는 세션 메타데이터만 읽으며 프롬프트나 응답은 읽지 않습니다. Windows에서는 WSL 감시가 실행 중인 배포판만 읽습니다. Copilot 할당량은 다른 AI 할당량 제공자와 함께 구성합니다.",
      "s.copilot.sessions": "이 컴퓨터의 GitHub Copilot 세션 표시",
      "s.copilot.watchWsl": "실행 중인 WSL 배포판의 GitHub Copilot 세션 감시(Windows 전용, 호스트 스위치 없이 작동, 중지된 배포판은 시작하지 않음)",
      "s.copilot.shareSessionTitles": "핸드폰에 GitHub Copilot 세션 제목 표시(기본적으로 꺼짐)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "프리미엄 요청",
      "Could not list GitHub hosts.": "GitHub 호스트를 찾을 수 없습니다.",
      "GitHub request failed.": "GitHub 요청에 실패했습니다.",
      "Chat": "채팅",
      "Completions": "코드 완성",
      "Run gh auth login to sign in to GitHub.": "gh auth login을 실행하여 GitHub에 로그인하세요.",
      "GitHub did not report usable Copilot quotas.": "GitHub가 사용할 수 있는 Copilot 할당량을 반환하지 않았습니다.",
      "GitHub refused the Copilot quota request.": "GitHub가 Copilot 할당량 요청을 거부했습니다.",
      "Could not reach GitHub for Copilot quotas.": "Copilot 할당량을 가져오기 위해 GitHub에 연결할 수 없습니다."
    }
  },
  "id": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Pilih host yang sudah Anda masuki lewat GitHub CLI (gh) untuk ditampilkan di tugas GitHub.",
      "s.github.hosts": "Host GitHub",
      "s.github.notSignedIn": "Belum masuk sekarang",
      "s.github.findHosts": "Cari host",
      "s.github.account": "Akun",
      "s.github.oldGh": "GitHub CLI (gh) 2.81.0 atau yang lebih baru diperlukan untuk memilih beberapa host.",
      "s.github.discoveryError": "Host GitHub tidak dapat ditemukan.",
      "s.quotas.copilotHint": "Copilot nonaktif secara bawaan. Masuk dengan gh auth login. PhoneBox meminta kuota host yang dipilih melalui gh api --hostname, paling banyak sekali setiap 5 menit dan hanya jika Copilot dicentang di sini dan halaman yang aktif menampilkan kuotanya. PhoneBox tidak membaca atau mengirim token.",
      "s.copilot.title": "Sesi GitHub Copilot",
      "s.copilot.hint": "Tampilkan sesi aplikasi dan CLI GitHub Copilot di widget sesi AI (nonaktif secara bawaan). PhoneBox hanya membaca metadata sesi, tidak pernah membaca prompt atau balasan. Di Windows, pemantauan WSL hanya membaca distribusi yang sedang berjalan. Kuota Copilot dikonfigurasi bersama penyedia kuota AI lainnya.",
      "s.copilot.sessions": "Tampilkan sesi GitHub Copilot di komputer ini",
      "s.copilot.watchWsl": "Pantau sesi GitHub Copilot di distribusi WSL yang sedang berjalan (khusus Windows; berfungsi tanpa sakelar host; distribusi yang dihentikan tidak pernah dijalankan)",
      "s.copilot.shareSessionTitles": "Tampilkan judul sesi GitHub Copilot di ponsel (nonaktif secara bawaan)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Permintaan premium",
      "Could not list GitHub hosts.": "Host GitHub tidak dapat ditemukan.",
      "GitHub request failed.": "Permintaan ke GitHub gagal.",
      "Chat": "Obrolan",
      "Completions": "Pelengkapan kode",
      "Run gh auth login to sign in to GitHub.": "Jalankan gh auth login untuk masuk ke GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub tidak memberikan data kuota Copilot yang dapat digunakan.",
      "GitHub refused the Copilot quota request.": "GitHub menolak permintaan kuota Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Tidak dapat menghubungi GitHub untuk mengambil kuota Copilot."
    }
  },
  "th": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "เลือกโฮสต์ที่ลงชื่อเข้าใช้ผ่าน GitHub CLI (gh) เพื่อแสดงงาน GitHub",
      "s.github.hosts": "โฮสต์ GitHub",
      "s.github.notSignedIn": "ยังไม่ได้ลงชื่อเข้าใช้",
      "s.github.findHosts": "ค้นหาโฮสต์",
      "s.github.account": "บัญชี",
      "s.github.oldGh": "การเลือกหลายโฮสต์ต้องใช้ GitHub CLI (gh) 2.81.0 ขึ้นไป",
      "s.github.discoveryError": "ไม่สามารถค้นหาโฮสต์ GitHub ได้",
      "s.quotas.copilotHint": "Copilot ปิดไว้โดยค่าเริ่มต้น ลงชื่อเข้าใช้ด้วย gh auth login โดย PhoneBox จะขอข้อมูลโควตาของโฮสต์ที่เลือกผ่าน gh api --hostname ไม่เกินหนึ่งครั้งในทุก 5 นาที และจะขอก็ต่อเมื่อเลือก Copilot ที่นี่และมีหน้าที่เปิดใช้งานแสดงโควตา PhoneBox ไม่อ่านหรือส่งโทเค็น",
      "s.copilot.title": "เซสชัน GitHub Copilot",
      "s.copilot.hint": "แสดงเซสชันแอปและ CLI ของ GitHub Copilot ในวิดเจ็ตเซสชัน AI (ปิดตามค่าเริ่มต้น) PhoneBox อ่านเฉพาะข้อมูลเมตาของเซสชัน ไม่เคยอ่านพรอมต์หรือคำตอบ บน Windows การเฝ้าดู WSL อ่านเฉพาะดิสโทรที่กำลังทำงานเท่านั้น กำหนดโควตาของ Copilot ร่วมกับผู้ให้บริการโควตา AI อื่น ๆ",
      "s.copilot.sessions": "แสดงเซสชัน GitHub Copilot บนคอมพิวเตอร์นี้",
      "s.copilot.watchWsl": "เฝ้าดูเซสชัน GitHub Copilot ในดิสโทร WSL ที่กำลังทำงาน (เฉพาะ Windows ทำงานได้โดยไม่ต้องเปิดสวิตช์ของโฮสต์ ดิสโทรที่หยุดไว้จะไม่ถูกเริ่มต้น)",
      "s.copilot.shareSessionTitles": "แสดงชื่อเซสชัน GitHub Copilot บนโทรศัพท์ (ปิดตามค่าเริ่มต้น)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "คำขอพรีเมียม",
      "Could not list GitHub hosts.": "ไม่สามารถค้นหาโฮสต์ GitHub ได้",
      "GitHub request failed.": "คำขอไปยัง GitHub ล้มเหลว",
      "Chat": "แชต",
      "Completions": "การเติมโค้ด",
      "Run gh auth login to sign in to GitHub.": "เรียกใช้ gh auth login เพื่อลงชื่อเข้าใช้ GitHub",
      "GitHub did not report usable Copilot quotas.": "GitHub ไม่ได้ส่งข้อมูลโควตา Copilot ที่ใช้ได้",
      "GitHub refused the Copilot quota request.": "GitHub ปฏิเสธคำขอข้อมูลโควตา Copilot",
      "Could not reach GitHub for Copilot quotas.": "ไม่สามารถติดต่อ GitHub เพื่อดูโควตา Copilot ได้"
    }
  },
  "uk": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Виберіть, з яких серверів, на яких ви ввійшли через GitHub CLI (gh), показувати завдання GitHub.",
      "s.github.hosts": "Сервери GitHub",
      "s.github.notSignedIn": "Зараз не виконано вхід",
      "s.github.findHosts": "Знайти сервери",
      "s.github.account": "Обліковий запис",
      "s.github.oldGh": "Щоб вибрати кілька серверів, потрібна GitHub CLI (gh) версії 2.81.0 або новішої.",
      "s.github.discoveryError": "Не вдалося виявити сервери GitHub.",
      "s.quotas.copilotHint": "Copilot вимкнено за замовчуванням. Увійдіть за допомогою gh auth login. PhoneBox запитує квоти для вибраних серверів командою gh api --hostname не частіше ніж раз на 5 хвилин і лише якщо тут вибрано Copilot і ввімкнена сторінка показує його квоти. PhoneBox не читає й не надсилає токен.",
      "s.copilot.title": "Сесії GitHub Copilot",
      "s.copilot.hint": "Показувати сесії застосунку та CLI GitHub Copilot у віджеті сесій ШІ (типово вимкнено). PhoneBox читає лише метадані сесій, ніколи не читає запити чи відповіді. У Windows відстеження WSL читає лише запущені дистрибутиви. Квоти Copilot налаштовуються разом з іншими постачальниками квот ШІ.",
      "s.copilot.sessions": "Показувати сесії GitHub Copilot на цьому комп’ютері",
      "s.copilot.watchWsl": "Відстежувати сесії GitHub Copilot у запущених дистрибутивах WSL (лише Windows; працює без перемикача хоста; зупинений дистрибутив ніколи не запускається)",
      "s.copilot.shareSessionTitles": "Показувати заголовки сесій GitHub Copilot на телефоні (типово вимкнено)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Преміум-запити",
      "Could not list GitHub hosts.": "Не вдалося виявити сервери GitHub.",
      "GitHub request failed.": "Помилка запиту до GitHub.",
      "Chat": "Чат",
      "Completions": "Доповнення коду",
      "Run gh auth login to sign in to GitHub.": "Виконайте gh auth login, щоб увійти в GitHub.",
      "GitHub did not report usable Copilot quotas.": "GitHub не повернув придатних даних про квоти Copilot.",
      "GitHub refused the Copilot quota request.": "GitHub відхилив запит квот Copilot.",
      "Could not reach GitHub for Copilot quotas.": "Не вдалося зв’язатися з GitHub, щоб отримати квоти Copilot."
    }
  },
  "hi": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "GitHub CLI (gh) से साइन इन किए गए होस्ट में से चुनें कि GitHub कार्यों में कौन-से होस्ट दिखें।",
      "s.github.hosts": "GitHub होस्ट",
      "s.github.notSignedIn": "अभी साइन इन नहीं है",
      "s.github.findHosts": "होस्ट खोजें",
      "s.github.account": "खाता",
      "s.github.oldGh": "एक से ज़्यादा होस्ट चुनने के लिए GitHub CLI (gh) 2.81.0 या उसके बाद का संस्करण ज़रूरी है।",
      "s.github.discoveryError": "GitHub होस्ट नहीं मिल सके।",
      "s.quotas.copilotHint": "Copilot डिफ़ॉल्ट रूप से बंद है। gh auth login से साइन इन करें। PhoneBox चुने हुए होस्ट का कोटा gh api --hostname से हर 5 मिनट में ज़्यादा से ज़्यादा एक बार माँगता है, और तभी जब यहाँ Copilot चुना हो और कोई सक्षम पेज उसका कोटा दिखाता हो। PhoneBox टोकन न पढ़ता है, न भेजता है।",
      "s.copilot.title": "GitHub Copilot सत्र",
      "s.copilot.hint": "GitHub Copilot ऐप और CLI सत्रों को AI सत्र विजेट में दिखाएँ (डिफ़ॉल्ट रूप से बंद)। PhoneBox केवल सत्र मेटाडेटा पढ़ता है, प्रॉम्प्ट या उत्तर कभी नहीं। Windows पर WSL निगरानी केवल चल रहे डिस्ट्रिब्यूशन पढ़ती है। Copilot कोटा अन्य AI कोटा प्रदाताओं के साथ कॉन्फ़िगर किए जाते हैं।",
      "s.copilot.sessions": "इस कंप्यूटर पर GitHub Copilot सत्र दिखाएँ",
      "s.copilot.watchWsl": "चल रहे WSL डिस्ट्रिब्यूशन में GitHub Copilot सत्रों की निगरानी करें (केवल Windows; होस्ट स्विच के बिना काम करता है; रुका हुआ डिस्ट्रिब्यूशन कभी शुरू नहीं होता)",
      "s.copilot.shareSessionTitles": "फ़ोन पर GitHub Copilot सत्र शीर्षक दिखाएँ (डिफ़ॉल्ट रूप से बंद)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "प्रीमियम अनुरोध",
      "Could not list GitHub hosts.": "GitHub होस्ट नहीं मिल सके।",
      "GitHub request failed.": "GitHub अनुरोध विफल रहा।",
      "Chat": "चैट",
      "Completions": "कोड पूर्णताएँ",
      "Run gh auth login to sign in to GitHub.": "GitHub में साइन इन करने के लिए gh auth login चलाएँ।",
      "GitHub did not report usable Copilot quotas.": "GitHub ने इस्तेमाल योग्य Copilot कोटा नहीं लौटाया।",
      "GitHub refused the Copilot quota request.": "GitHub ने Copilot कोटा अनुरोध अस्वीकार कर दिया।",
      "Could not reach GitHub for Copilot quotas.": "Copilot कोटा पाने के लिए GitHub से संपर्क नहीं हो सका।"
    }
  },
  "cs": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "Vyberte, ze kterých serverů s přihlášením přes GitHub CLI (gh) chcete zobrazovat úkoly GitHubu.",
      "s.github.hosts": "Servery GitHubu",
      "s.github.notSignedIn": "Nyní nejste přihlášeni",
      "s.github.findHosts": "Najít servery",
      "s.github.account": "Účet",
      "s.github.oldGh": "Výběr více serverů vyžaduje GitHub CLI (gh) ve verzi 2.81.0 nebo novější.",
      "s.github.discoveryError": "Servery GitHubu se nepodařilo zjistit.",
      "s.quotas.copilotHint": "Copilot je ve výchozím nastavení vypnutý. Přihlaste se pomocí gh auth login. PhoneBox zjišťuje kvóty vybraných hostitelů pomocí gh api --hostname, nejvýše jednou za 5 minut a pouze pokud je zde Copilot zaškrtnutý a povolená stránka zobrazuje jeho kvóty. PhoneBox token nečte ani neodesílá.",
      "s.copilot.title": "Relace GitHub Copilot",
      "s.copilot.hint": "Zobrazit relace aplikace a CLI GitHub Copilot v widgetu relací AI (ve výchozím nastavení vypnuto). PhoneBox čte jen metadata relací, nikdy výzvy ani odpovědi. Ve Windows sledování WSL čte jen spuštěné distribuce. Kvóty Copilot se nastavují spolu s ostatními poskytovateli kvót AI.",
      "s.copilot.sessions": "Zobrazit relace GitHub Copilot na tomto počítači",
      "s.copilot.watchWsl": "Sledovat relace GitHub Copilot ve spuštěných distribucích WSL (jen Windows; funguje bez přepínače hostitele; zastavená distribuce se nikdy nespustí)",
      "s.copilot.shareSessionTitles": "Zobrazit názvy relací GitHub Copilot na telefonu (ve výchozím nastavení vypnuto)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "Prémiové požadavky",
      "Could not list GitHub hosts.": "Servery GitHubu se nepodařilo zjistit.",
      "GitHub request failed.": "Požadavek na GitHub se nezdařil.",
      "Chat": "Chat",
      "Completions": "Doplňování kódu",
      "Run gh auth login to sign in to GitHub.": "Přihlaste se ke GitHubu příkazem gh auth login.",
      "GitHub did not report usable Copilot quotas.": "GitHub nevrátil použitelné kvóty Copilotu.",
      "GitHub refused the Copilot quota request.": "GitHub odmítl požadavek na kvóty Copilotu.",
      "Could not reach GitHub for Copilot quotas.": "Kvůli zjištění kvót Copilotu se nepodařilo spojit s GitHubem."
    }
  },
  "ar": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "اختر المضيفين الذين سجّلت الدخول إليهم عبر GitHub CLI ‏(gh) لعرض مهام GitHub.",
      "s.github.hosts": "مضيفو GitHub",
      "s.github.notSignedIn": "لم تسجّل الدخول الآن",
      "s.github.findHosts": "البحث عن المضيفين",
      "s.github.account": "الحساب",
      "s.github.oldGh": "يتطلب تحديد أكثر من مضيف GitHub CLI ‏(gh) الإصدار 2.81.0 أو أحدث.",
      "s.github.discoveryError": "تعذّر اكتشاف مضيفي GitHub.",
      "s.quotas.copilotHint": "يكون Copilot متوقفًا افتراضيًا. سجّل الدخول باستخدام gh auth login. يستعلم PhoneBox عن حصص المضيفين المحددين باستخدام gh api --hostname، بحد أقصى مرة كل 5 دقائق، وفقط عند تحديد Copilot هنا وعرض حصصه في صفحة مفعّلة. لا يقرأ PhoneBox الرمز ولا يرسله.",
      "s.copilot.title": "جلسات GitHub Copilot",
      "s.copilot.hint": "إظهار جلسات تطبيق وCLI الخاصة بـ GitHub Copilot في أداة جلسات الذكاء الاصطناعي (معطّل افتراضيًا). يقرأ PhoneBox معلومات الجلسات فقط، ولا يقرأ المطالبات أو الردود أبدًا. على Windows، تقرأ مراقبة WSL التوزيعات قيد التشغيل فقط. يتم ضبط حصص Copilot مع موفري حصص الذكاء الاصطناعي الآخرين.",
      "s.copilot.sessions": "إظهار جلسات GitHub Copilot على هذا الكمبيوتر",
      "s.copilot.watchWsl": "مراقبة جلسات GitHub Copilot في توزيعات WSL قيد التشغيل (Windows فقط؛ يعمل دون مفتاح المضيف؛ لا يبدأ التوزيع المتوقف أبدًا)",
      "s.copilot.shareSessionTitles": "إظهار عناوين جلسات GitHub Copilot على الهاتف (معطّل افتراضيًا)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "الطلبات المميزة",
      "Could not list GitHub hosts.": "تعذّر اكتشاف مضيفي GitHub.",
      "GitHub request failed.": "فشل طلب GitHub.",
      "Chat": "الدردشة",
      "Completions": "إكمالات الشيفرة",
      "Run gh auth login to sign in to GitHub.": "شغّل gh auth login لتسجيل الدخول إلى GitHub.",
      "GitHub did not report usable Copilot quotas.": "لم يُرجع GitHub بيانات صالحة عن حصص Copilot.",
      "GitHub refused the Copilot quota request.": "رفض GitHub طلب معرفة حصص Copilot.",
      "Could not reach GitHub for Copilot quotas.": "تعذّر الاتصال بـ GitHub لجلب حصص Copilot."
    }
  },
  "zh-Hant": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "選擇要顯示 GitHub 工作的主機。只能選擇已透過 GitHub CLI (gh) 登入的主機。",
      "s.github.hosts": "GitHub 主機",
      "s.github.notSignedIn": "目前未登入",
      "s.github.findHosts": "尋找主機",
      "s.github.account": "帳號",
      "s.github.oldGh": "選取多部主機需要 GitHub CLI (gh) 2.81.0 或更新版本。",
      "s.github.discoveryError": "無法偵測 GitHub 主機。",
      "s.quotas.copilotHint": "Copilot 預設關閉。請使用 gh auth login 登入。只有在此處勾選 Copilot 且已啟用的頁面顯示其配額時，PhoneBox 才會透過 gh api --hostname 查詢所選主機的配額，每 5 分鐘最多查詢一次。PhoneBox 不會讀取或傳送權杖。",
      "s.copilot.title": "GitHub Copilot 工作階段",
      "s.copilot.hint": "在 AI 工作階段小工具中顯示 GitHub Copilot 應用程式與 CLI 工作階段（預設關閉）。PhoneBox 只讀取工作階段中繼資料，絕不讀取提示或回覆。在 Windows 上，WSL 監視只讀取執行中的發行版。Copilot 配額與其他 AI 配額提供者一起設定。",
      "s.copilot.sessions": "顯示此電腦上的 GitHub Copilot 工作階段",
      "s.copilot.watchWsl": "監視執行中的 WSL 發行版中的 GitHub Copilot 工作階段（僅限 Windows；無需開啟主機開關即可使用；絕不會啟動已停止的發行版）",
      "s.copilot.shareSessionTitles": "在手機上顯示 GitHub Copilot 工作階段標題（預設關閉）"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "進階請求",
      "Could not list GitHub hosts.": "無法偵測 GitHub 主機。",
      "GitHub request failed.": "GitHub 請求失敗。",
      "Chat": "聊天",
      "Completions": "程式碼補全",
      "Run gh auth login to sign in to GitHub.": "請執行 gh auth login 以登入 GitHub。",
      "GitHub did not report usable Copilot quotas.": "GitHub 未傳回可用的 Copilot 配額。",
      "GitHub refused the Copilot quota request.": "GitHub 拒絕了 Copilot 配額查詢。",
      "Could not reach GitHub for Copilot quotas.": "無法連線到 GitHub 查詢 Copilot 配額。"
    }
  },
  "fa": {
    "strings": {
      "s.github.title": "GitHub",
      "s.github.lead": "میزبان‌هایی را که از طریق GitHub CLI (gh) به آن‌ها وارد شده‌اید برای نمایش کارهای GitHub انتخاب کنید.",
      "s.github.hosts": "میزبان‌های GitHub",
      "s.github.notSignedIn": "اکنون وارد نشده\u200cاید",
      "s.github.findHosts": "یافتن میزبان\u200cها",
      "s.github.account": "حساب",
      "s.github.oldGh": "برای انتخاب چند میزبان به GitHub CLI (gh) نسخهٔ 2.81.0 یا جدیدتر نیاز دارید.",
      "s.github.discoveryError": "میزبان‌های GitHub پیدا نشدند.",
      "s.quotas.copilotHint": "Copilot به‌طور پیش‌فرض خاموش است. با gh auth login وارد شوید. PhoneBox سهمیهٔ میزبان‌های انتخاب‌شده را با gh api --hostname حداکثر هر 5 دقیقه یک‌بار درخواست می‌کند، آن هم فقط وقتی که Copilot اینجا انتخاب شده باشد و صفحه‌ای فعال سهمیه‌هایش را نشان دهد. PhoneBox توکن را نمی‌خواند و ارسال نمی‌کند.",
      "s.copilot.title": "نشست‌های GitHub Copilot",
      "s.copilot.hint": "نمایش نشست‌های برنامه و CLI مربوط به GitHub Copilot در ویجت نشست‌های هوش مصنوعی (به‌طور پیش‌فرض خاموش). PhoneBox فقط فراداده نشست‌ها را می‌خواند و هرگز درخواست‌ها یا پاسخ‌ها را نمی‌خواند. در Windows، پایش WSL فقط توزیع‌های در حال اجرا را می‌خواند. سهمیه‌های Copilot همراه با سایر ارائه‌دهندگان سهمیه هوش مصنوعی پیکربندی می‌شوند.",
      "s.copilot.sessions": "نمایش نشست‌های GitHub Copilot روی این رایانه",
      "s.copilot.watchWsl": "پایش نشست‌های GitHub Copilot در توزیع‌های WSL در حال اجرا (فقط Windows؛ بدون کلید میزبان کار می‌کند؛ توزیع متوقف هرگز اجرا نمی‌شود)",
      "s.copilot.shareSessionTitles": "نمایش عنوان‌های نشست‌های GitHub Copilot روی تلفن (به‌طور پیش‌فرض خاموش)"
    },
    "catalog": {
      "Copilot": "Copilot"
    },
    "panel": {
      "Premium requests": "درخواست‌های ویژه",
      "Could not list GitHub hosts.": "میزبان‌های GitHub پیدا نشدند.",
      "GitHub request failed.": "درخواست GitHub ناموفق بود.",
      "Chat": "گفت‌وگو",
      "Completions": "تکمیل کد",
      "Run gh auth login to sign in to GitHub.": "برای ورود به GitHub دستور gh auth login را اجرا کنید.",
      "GitHub did not report usable Copilot quotas.": "GitHub دادهٔ قابل استفاده‌ای دربارهٔ سهمیه‌های Copilot نداد.",
      "GitHub refused the Copilot quota request.": "GitHub درخواست سهمیه‌های Copilot را رد کرد.",
      "Could not reach GitHub for Copilot quotas.": "دسترسی به GitHub برای دریافت سهمیه‌های Copilot ممکن نبود."
    }
  }
}));
