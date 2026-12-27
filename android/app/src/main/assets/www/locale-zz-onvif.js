// PhoneBox interface translations for finding an ONVIF camera in Settings › General › Cameras. See
// docs/DEVELOPMENT.md for the locale checks. Merged deeply into the other packs: a plain top-level assign would replace
// whole language entries.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.camera.search": "Search the network",
      "s.camera.ask": "Ask the camera…",
      "s.camera.streams": "Show streams",
      "s.camera.pickFound": "(choose a camera)",
      "s.camera.pickStream": "(choose a stream)",
      "s.camera.noneFound": "No camera answered. Type its address in the address field.",
      "s.camera.needAddress": "First type the camera’s address in the address field (like 192.168.1.20), or search the network.",
      "s.camera.thenAsk": "Address filled in. Now press “Ask the camera…”.",
      "s.camera.streamSet": "Stream address filled in. Press Save to use it.",
      "s.camera.notLocal": "Only a camera on your own network can be asked.",
      "s.camera.badLogin": "The camera refused the user name or password.",
      "s.camera.basicOnly": "This camera only takes a sign-in that sends the password as plain text, so PhoneBox doesn’t use it. Type the stream address by hand.",
      "s.camera.noAnswer": "No answer. Check the address, or search the network.",
      "s.camera.unusable": "The camera gave no usable stream address. Type it by hand."
    }
  },
  "tr": {
    "strings": {
      "s.camera.search": "Ağda ara",
      "s.camera.ask": "Kameraya sor…",
      "s.camera.streams": "Yayınları göster",
      "s.camera.pickFound": "(bir kamera seçin)",
      "s.camera.pickStream": "(bir yayın seçin)",
      "s.camera.noneFound": "Hiçbir kamera yanıt vermedi. Adresini adres alanına yazın.",
      "s.camera.needAddress": "Önce kameranın adresini adres alanına yazın (192.168.1.20 gibi) ya da ağda arayın.",
      "s.camera.thenAsk": "Adres dolduruldu. Şimdi “Kameraya sor…” düğmesine basın.",
      "s.camera.streamSet": "Yayın adresi dolduruldu. Kullanmak için Kaydet’e basın.",
      "s.camera.notLocal": "Yalnızca kendi ağınızdaki bir kameraya sorulabilir.",
      "s.camera.badLogin": "Kamera kullanıcı adını veya parolayı reddetti.",
      "s.camera.basicOnly": "Bu kamera yalnızca parolayı düz metin olarak gönderen bir girişi kabul ediyor, bu yüzden PhoneBox bunu kullanmaz. Yayın adresini elle yazın.",
      "s.camera.noAnswer": "Yanıt yok. Adresi kontrol edin ya da ağda arayın.",
      "s.camera.unusable": "Kamera kullanılabilir bir yayın adresi vermedi. Elle yazın."
    }
  },
  "de": {
    "strings": {
      "s.camera.search": "Im Netzwerk suchen",
      "s.camera.ask": "Kamera fragen…",
      "s.camera.streams": "Streams anzeigen",
      "s.camera.pickFound": "(Kamera wählen)",
      "s.camera.pickStream": "(Stream wählen)",
      "s.camera.noneFound": "Keine Kamera hat geantwortet. Trage ihre Adresse in das Adressfeld ein.",
      "s.camera.needAddress": "Trage zuerst die Adresse der Kamera in das Adressfeld ein (z. B. 192.168.1.20) oder suche im Netzwerk.",
      "s.camera.thenAsk": "Adresse eingetragen. Drücke jetzt „Kamera fragen…“.",
      "s.camera.streamSet": "Stream-Adresse eingetragen. Zum Übernehmen „Speichern“ drücken.",
      "s.camera.notLocal": "Nur eine Kamera in deinem eigenen Netzwerk kann gefragt werden.",
      "s.camera.badLogin": "Die Kamera hat Benutzername oder Passwort abgelehnt.",
      "s.camera.basicOnly": "Diese Kamera akzeptiert nur eine Anmeldung, die das Passwort im Klartext sendet, deshalb nutzt PhoneBox sie nicht. Trage die Stream-Adresse von Hand ein.",
      "s.camera.noAnswer": "Keine Antwort. Prüfe die Adresse oder suche im Netzwerk.",
      "s.camera.unusable": "Die Kamera hat keine nutzbare Stream-Adresse geliefert. Trage sie von Hand ein."
    }
  },
  "fr": {
    "strings": {
      "s.camera.search": "Chercher sur le réseau",
      "s.camera.ask": "Interroger la caméra…",
      "s.camera.streams": "Afficher les flux",
      "s.camera.pickFound": "(choisir une caméra)",
      "s.camera.pickStream": "(choisir un flux)",
      "s.camera.noneFound": "Aucune caméra n’a répondu. Saisissez son adresse dans le champ d’adresse.",
      "s.camera.needAddress": "Saisissez d’abord l’adresse de la caméra dans le champ d’adresse (par ex. 192.168.1.20), ou cherchez sur le réseau.",
      "s.camera.thenAsk": "Adresse remplie. Appuyez maintenant sur « Interroger la caméra… ».",
      "s.camera.streamSet": "Adresse du flux remplie. Appuyez sur Enregistrer pour l’utiliser.",
      "s.camera.notLocal": "Seule une caméra de votre propre réseau peut être interrogée.",
      "s.camera.badLogin": "La caméra a refusé le nom d’utilisateur ou le mot de passe.",
      "s.camera.basicOnly": "Cette caméra n’accepte qu’une connexion qui envoie le mot de passe en clair, PhoneBox ne l’utilise donc pas. Saisissez l’adresse du flux à la main.",
      "s.camera.noAnswer": "Pas de réponse. Vérifiez l’adresse, ou cherchez sur le réseau.",
      "s.camera.unusable": "La caméra n’a donné aucune adresse de flux utilisable. Saisissez-la à la main."
    }
  },
  "es": {
    "strings": {
      "s.camera.search": "Buscar en la red",
      "s.camera.ask": "Preguntar a la cámara…",
      "s.camera.streams": "Mostrar flujos",
      "s.camera.pickFound": "(elige una cámara)",
      "s.camera.pickStream": "(elige un flujo)",
      "s.camera.noneFound": "No respondió ninguna cámara. Escribe su dirección en el campo de dirección.",
      "s.camera.needAddress": "Primero escribe la dirección de la cámara en el campo de dirección (p. ej. 192.168.1.20) o busca en la red.",
      "s.camera.thenAsk": "Dirección rellenada. Ahora pulsa «Preguntar a la cámara…».",
      "s.camera.streamSet": "Dirección del flujo rellenada. Pulsa Guardar para usarla.",
      "s.camera.notLocal": "Solo se puede preguntar a una cámara de tu propia red.",
      "s.camera.badLogin": "La cámara rechazó el usuario o la contraseña.",
      "s.camera.basicOnly": "Esta cámara solo admite un inicio de sesión que envía la contraseña sin cifrar, así que PhoneBox no lo usa. Escribe a mano la dirección del flujo.",
      "s.camera.noAnswer": "Sin respuesta. Comprueba la dirección o busca en la red.",
      "s.camera.unusable": "La cámara no dio ninguna dirección de flujo utilizable. Escríbela a mano."
    }
  },
  "it": {
    "strings": {
      "s.camera.search": "Cerca nella rete",
      "s.camera.ask": "Chiedi alla videocamera…",
      "s.camera.streams": "Mostra i flussi",
      "s.camera.pickFound": "(scegli una videocamera)",
      "s.camera.pickStream": "(scegli un flusso)",
      "s.camera.noneFound": "Nessuna videocamera ha risposto. Scrivi il suo indirizzo nel campo dell’indirizzo.",
      "s.camera.needAddress": "Prima scrivi l’indirizzo della videocamera nel campo dell’indirizzo (ad es. 192.168.1.20), oppure cerca nella rete.",
      "s.camera.thenAsk": "Indirizzo inserito. Ora premi «Chiedi alla videocamera…».",
      "s.camera.streamSet": "Indirizzo del flusso inserito. Premi Salva per usarlo.",
      "s.camera.notLocal": "Si può interrogare solo una videocamera della tua rete.",
      "s.camera.badLogin": "La videocamera ha rifiutato il nome utente o la password.",
      "s.camera.basicOnly": "Questa videocamera accetta solo un accesso che invia la password in chiaro, quindi PhoneBox non lo usa. Scrivi a mano l’indirizzo del flusso.",
      "s.camera.noAnswer": "Nessuna risposta. Controlla l’indirizzo o cerca nella rete.",
      "s.camera.unusable": "La videocamera non ha dato un indirizzo di flusso utilizzabile. Scrivilo a mano."
    }
  },
  "pt": {
    "strings": {
      "s.camera.search": "Procurar na rede",
      "s.camera.ask": "Perguntar à câmara…",
      "s.camera.streams": "Mostrar fluxos",
      "s.camera.pickFound": "(escolha uma câmara)",
      "s.camera.pickStream": "(escolha um fluxo)",
      "s.camera.noneFound": "Nenhuma câmara respondeu. Escreva o endereço dela no campo de endereço.",
      "s.camera.needAddress": "Primeiro escreva o endereço da câmara no campo de endereço (p. ex. 192.168.1.20) ou procure na rede.",
      "s.camera.thenAsk": "Endereço preenchido. Agora prima “Perguntar à câmara…”.",
      "s.camera.streamSet": "Endereço do fluxo preenchido. Prima Guardar para o usar.",
      "s.camera.notLocal": "Só é possível perguntar a uma câmara da sua própria rede.",
      "s.camera.badLogin": "A câmara recusou o nome de utilizador ou a palavra-passe.",
      "s.camera.basicOnly": "Esta câmara só aceita um início de sessão que envia a palavra-passe em texto simples, por isso o PhoneBox não o usa. Escreva o endereço do fluxo à mão.",
      "s.camera.noAnswer": "Sem resposta. Verifique o endereço ou procure na rede.",
      "s.camera.unusable": "A câmara não deu um endereço de fluxo utilizável. Escreva-o à mão."
    }
  },
  "pt-BR": {
    "strings": {
      "s.camera.search": "Procurar na rede",
      "s.camera.ask": "Perguntar à câmera…",
      "s.camera.streams": "Mostrar streams",
      "s.camera.pickFound": "(escolha uma câmera)",
      "s.camera.pickStream": "(escolha um stream)",
      "s.camera.noneFound": "Nenhuma câmera respondeu. Digite o endereço dela no campo de endereço.",
      "s.camera.needAddress": "Primeiro digite o endereço da câmera no campo de endereço (ex.: 192.168.1.20) ou procure na rede.",
      "s.camera.thenAsk": "Endereço preenchido. Agora clique em “Perguntar à câmera…”.",
      "s.camera.streamSet": "Endereço do stream preenchido. Clique em Salvar para usá-lo.",
      "s.camera.notLocal": "Só é possível perguntar a uma câmera da sua própria rede.",
      "s.camera.badLogin": "A câmera recusou o nome de usuário ou a senha.",
      "s.camera.basicOnly": "Esta câmera só aceita um login que envia a senha em texto puro, por isso o PhoneBox não o usa. Digite o endereço do stream à mão.",
      "s.camera.noAnswer": "Sem resposta. Verifique o endereço ou procure na rede.",
      "s.camera.unusable": "A câmera não informou um endereço de stream utilizável. Digite-o à mão."
    }
  },
  "ro": {
    "strings": {
      "s.camera.search": "Caută în rețea",
      "s.camera.ask": "Întreabă camera…",
      "s.camera.streams": "Arată fluxurile",
      "s.camera.pickFound": "(alege o cameră)",
      "s.camera.pickStream": "(alege un flux)",
      "s.camera.noneFound": "Nicio cameră nu a răspuns. Scrie adresa ei în câmpul de adresă.",
      "s.camera.needAddress": "Scrie mai întâi adresa camerei în câmpul de adresă (de ex. 192.168.1.20) sau caută în rețea.",
      "s.camera.thenAsk": "Adresa a fost completată. Acum apasă „Întreabă camera…”.",
      "s.camera.streamSet": "Adresa fluxului a fost completată. Apasă Salvează ca să o folosești.",
      "s.camera.notLocal": "Poate fi întrebată doar o cameră din propria ta rețea.",
      "s.camera.badLogin": "Camera a refuzat numele de utilizator sau parola.",
      "s.camera.basicOnly": "Această cameră acceptă doar o autentificare care trimite parola necriptată, așa că PhoneBox nu o folosește. Scrie manual adresa fluxului.",
      "s.camera.noAnswer": "Niciun răspuns. Verifică adresa sau caută în rețea.",
      "s.camera.unusable": "Camera nu a dat o adresă de flux utilizabilă. Scrie-o manual."
    }
  },
  "nl": {
    "strings": {
      "s.camera.search": "Zoeken in het netwerk",
      "s.camera.ask": "Camera bevragen…",
      "s.camera.streams": "Streams tonen",
      "s.camera.pickFound": "(kies een camera)",
      "s.camera.pickStream": "(kies een stream)",
      "s.camera.noneFound": "Geen enkele camera antwoordde. Typ het adres in het adresveld.",
      "s.camera.needAddress": "Typ eerst het adres van de camera in het adresveld (bijv. 192.168.1.20) of zoek in het netwerk.",
      "s.camera.thenAsk": "Adres ingevuld. Druk nu op ‘Camera bevragen…’.",
      "s.camera.streamSet": "Streamadres ingevuld. Druk op Opslaan om het te gebruiken.",
      "s.camera.notLocal": "Alleen een camera in je eigen netwerk kan worden bevraagd.",
      "s.camera.badLogin": "De camera weigerde de gebruikersnaam of het wachtwoord.",
      "s.camera.basicOnly": "Deze camera accepteert alleen een aanmelding die het wachtwoord onversleuteld verstuurt, dus gebruikt PhoneBox die niet. Typ het streamadres zelf.",
      "s.camera.noAnswer": "Geen antwoord. Controleer het adres of zoek in het netwerk.",
      "s.camera.unusable": "De camera gaf geen bruikbaar streamadres. Typ het zelf."
    }
  },
  "pl": {
    "strings": {
      "s.camera.search": "Szukaj w sieci",
      "s.camera.ask": "Zapytaj kamerę…",
      "s.camera.streams": "Pokaż strumienie",
      "s.camera.pickFound": "(wybierz kamerę)",
      "s.camera.pickStream": "(wybierz strumień)",
      "s.camera.noneFound": "Żadna kamera nie odpowiedziała. Wpisz jej adres w polu adresu.",
      "s.camera.needAddress": "Najpierw wpisz adres kamery w polu adresu (np. 192.168.1.20) albo poszukaj w sieci.",
      "s.camera.thenAsk": "Adres wpisany. Teraz naciśnij „Zapytaj kamerę…”.",
      "s.camera.streamSet": "Adres strumienia wpisany. Naciśnij Zapisz, aby go użyć.",
      "s.camera.notLocal": "Zapytać można tylko kamerę w Twojej sieci.",
      "s.camera.badLogin": "Kamera odrzuciła nazwę użytkownika lub hasło.",
      "s.camera.basicOnly": "Ta kamera przyjmuje tylko logowanie, które wysyła hasło otwartym tekstem, więc PhoneBox go nie używa. Wpisz adres strumienia ręcznie.",
      "s.camera.noAnswer": "Brak odpowiedzi. Sprawdź adres albo poszukaj w sieci.",
      "s.camera.unusable": "Kamera nie podała użytecznego adresu strumienia. Wpisz go ręcznie."
    }
  },
  "ru": {
    "strings": {
      "s.camera.search": "Искать в сети",
      "s.camera.ask": "Спросить камеру…",
      "s.camera.streams": "Показать потоки",
      "s.camera.pickFound": "(выберите камеру)",
      "s.camera.pickStream": "(выберите поток)",
      "s.camera.noneFound": "Ни одна камера не ответила. Введите её адрес в поле адреса.",
      "s.camera.needAddress": "Сначала введите адрес камеры в поле адреса (например, 192.168.1.20) или выполните поиск в сети.",
      "s.camera.thenAsk": "Адрес подставлен. Теперь нажмите «Спросить камеру…».",
      "s.camera.streamSet": "Адрес потока подставлен. Нажмите «Сохранить», чтобы использовать его.",
      "s.camera.notLocal": "Спросить можно только камеру в вашей сети.",
      "s.camera.badLogin": "Камера отклонила имя пользователя или пароль.",
      "s.camera.basicOnly": "Эта камера принимает только вход с передачей пароля открытым текстом, поэтому PhoneBox его не использует. Введите адрес потока вручную.",
      "s.camera.noAnswer": "Нет ответа. Проверьте адрес или выполните поиск в сети.",
      "s.camera.unusable": "Камера не дала пригодный адрес потока. Введите его вручную."
    }
  },
  "el": {
    "strings": {
      "s.camera.search": "Αναζήτηση στο δίκτυο",
      "s.camera.ask": "Ερώτηση στην κάμερα…",
      "s.camera.streams": "Εμφάνιση ροών",
      "s.camera.pickFound": "(επίλεξε κάμερα)",
      "s.camera.pickStream": "(επίλεξε ροή)",
      "s.camera.noneFound": "Καμία κάμερα δεν απάντησε. Γράψε τη διεύθυνσή της στο πεδίο διεύθυνσης.",
      "s.camera.needAddress": "Γράψε πρώτα τη διεύθυνση της κάμερας στο πεδίο διεύθυνσης (π.χ. 192.168.1.20) ή κάνε αναζήτηση στο δίκτυο.",
      "s.camera.thenAsk": "Η διεύθυνση συμπληρώθηκε. Τώρα πάτησε «Ερώτηση στην κάμερα…».",
      "s.camera.streamSet": "Η διεύθυνση της ροής συμπληρώθηκε. Πάτησε Αποθήκευση για να τη χρησιμοποιήσεις.",
      "s.camera.notLocal": "Μπορεί να ερωτηθεί μόνο κάμερα του δικού σου δικτύου.",
      "s.camera.badLogin": "Η κάμερα απέρριψε το όνομα χρήστη ή τον κωδικό πρόσβασης.",
      "s.camera.basicOnly": "Αυτή η κάμερα δέχεται μόνο σύνδεση που στέλνει τον κωδικό ως απλό κείμενο, γι’ αυτό το PhoneBox δεν τη χρησιμοποιεί. Γράψε τη διεύθυνση της ροής με το χέρι.",
      "s.camera.noAnswer": "Καμία απάντηση. Έλεγξε τη διεύθυνση ή κάνε αναζήτηση στο δίκτυο.",
      "s.camera.unusable": "Η κάμερα δεν έδωσε χρησιμοποιήσιμη διεύθυνση ροής. Γράψε την με το χέρι."
    }
  },
  "vi": {
    "strings": {
      "s.camera.search": "Tìm trong mạng",
      "s.camera.ask": "Hỏi camera…",
      "s.camera.streams": "Hiện các luồng",
      "s.camera.pickFound": "(chọn một camera)",
      "s.camera.pickStream": "(chọn một luồng)",
      "s.camera.noneFound": "Không camera nào trả lời. Hãy nhập địa chỉ của camera vào ô địa chỉ.",
      "s.camera.needAddress": "Trước tiên hãy nhập địa chỉ camera vào ô địa chỉ (ví dụ 192.168.1.20), hoặc tìm trong mạng.",
      "s.camera.thenAsk": "Đã điền địa chỉ. Bây giờ hãy bấm “Hỏi camera…”.",
      "s.camera.streamSet": "Đã điền địa chỉ luồng. Bấm Lưu để dùng.",
      "s.camera.notLocal": "Chỉ có thể hỏi camera trong mạng của bạn.",
      "s.camera.badLogin": "Camera đã từ chối tên người dùng hoặc mật khẩu.",
      "s.camera.basicOnly": "Camera này chỉ nhận kiểu đăng nhập gửi mật khẩu dưới dạng văn bản thuần, nên PhoneBox không dùng. Hãy tự nhập địa chỉ luồng.",
      "s.camera.noAnswer": "Không có phản hồi. Kiểm tra địa chỉ hoặc tìm trong mạng.",
      "s.camera.unusable": "Camera không đưa ra địa chỉ luồng dùng được. Hãy tự nhập."
    }
  },
  "zh": {
    "strings": {
      "s.camera.search": "在网络中搜索",
      "s.camera.ask": "询问摄像头…",
      "s.camera.streams": "显示视频流",
      "s.camera.pickFound": "（选择一个摄像头）",
      "s.camera.pickStream": "（选择一个视频流）",
      "s.camera.noneFound": "没有摄像头应答。请在地址栏中输入摄像头的地址。",
      "s.camera.needAddress": "请先在地址栏中输入摄像头的地址（例如 192.168.1.20），或在网络中搜索。",
      "s.camera.thenAsk": "地址已填入。现在请按“询问摄像头…”。",
      "s.camera.streamSet": "视频流地址已填入。按“保存”后生效。",
      "s.camera.notLocal": "只能询问你自己网络中的摄像头。",
      "s.camera.badLogin": "摄像头拒绝了用户名或密码。",
      "s.camera.basicOnly": "此摄像头只接受以明文发送密码的登录方式，因此 PhoneBox 不使用它。请手动输入视频流地址。",
      "s.camera.noAnswer": "没有应答。请检查地址，或在网络中搜索。",
      "s.camera.unusable": "摄像头没有给出可用的视频流地址。请手动输入。"
    }
  },
  "ja": {
    "strings": {
      "s.camera.search": "ネットワークを検索",
      "s.camera.ask": "カメラに問い合わせる…",
      "s.camera.streams": "ストリームを表示",
      "s.camera.pickFound": "（カメラを選択）",
      "s.camera.pickStream": "（ストリームを選択）",
      "s.camera.noneFound": "応答するカメラはありませんでした。アドレス欄にカメラのアドレスを入力してください。",
      "s.camera.needAddress": "先にアドレス欄へカメラのアドレス（例: 192.168.1.20）を入力するか、ネットワークを検索してください。",
      "s.camera.thenAsk": "アドレスを入力しました。次に「カメラに問い合わせる…」を押してください。",
      "s.camera.streamSet": "ストリームのアドレスを入力しました。使うには「保存」を押してください。",
      "s.camera.notLocal": "問い合わせできるのは自分のネットワーク内のカメラだけです。",
      "s.camera.badLogin": "カメラがユーザー名またはパスワードを拒否しました。",
      "s.camera.basicOnly": "このカメラはパスワードを平文で送るログインしか受け付けないため、PhoneBox は使用しません。ストリームのアドレスを手動で入力してください。",
      "s.camera.noAnswer": "応答がありません。アドレスを確認するか、ネットワークを検索してください。",
      "s.camera.unusable": "カメラから使えるストリームのアドレスが得られませんでした。手動で入力してください。"
    }
  },
  "ko": {
    "strings": {
      "s.camera.search": "네트워크 검색",
      "s.camera.ask": "카메라에 묻기…",
      "s.camera.streams": "스트림 보기",
      "s.camera.pickFound": "(카메라 선택)",
      "s.camera.pickStream": "(스트림 선택)",
      "s.camera.noneFound": "응답한 카메라가 없습니다. 주소 칸에 카메라 주소를 입력하세요.",
      "s.camera.needAddress": "먼저 주소 칸에 카메라 주소(예: 192.168.1.20)를 입력하거나 네트워크를 검색하세요.",
      "s.camera.thenAsk": "주소를 채웠습니다. 이제 “카메라에 묻기…”를 누르세요.",
      "s.camera.streamSet": "스트림 주소를 채웠습니다. 사용하려면 저장을 누르세요.",
      "s.camera.notLocal": "내 네트워크에 있는 카메라에만 물을 수 있습니다.",
      "s.camera.badLogin": "카메라가 사용자 이름 또는 비밀번호를 거부했습니다.",
      "s.camera.basicOnly": "이 카메라는 비밀번호를 평문으로 보내는 로그인만 받으므로 PhoneBox는 사용하지 않습니다. 스트림 주소를 직접 입력하세요.",
      "s.camera.noAnswer": "응답이 없습니다. 주소를 확인하거나 네트워크를 검색하세요.",
      "s.camera.unusable": "카메라가 사용할 수 있는 스트림 주소를 알려 주지 않았습니다. 직접 입력하세요."
    }
  },
  "id": {
    "strings": {
      "s.camera.search": "Cari di jaringan",
      "s.camera.ask": "Tanya kamera…",
      "s.camera.streams": "Tampilkan stream",
      "s.camera.pickFound": "(pilih kamera)",
      "s.camera.pickStream": "(pilih stream)",
      "s.camera.noneFound": "Tidak ada kamera yang menjawab. Ketik alamatnya di kolom alamat.",
      "s.camera.needAddress": "Ketik dulu alamat kamera di kolom alamat (misalnya 192.168.1.20), atau cari di jaringan.",
      "s.camera.thenAsk": "Alamat sudah diisi. Sekarang tekan “Tanya kamera…”.",
      "s.camera.streamSet": "Alamat stream sudah diisi. Tekan Simpan untuk memakainya.",
      "s.camera.notLocal": "Hanya kamera di jaringan Anda sendiri yang bisa ditanya.",
      "s.camera.badLogin": "Kamera menolak nama pengguna atau kata sandi.",
      "s.camera.basicOnly": "Kamera ini hanya menerima login yang mengirim kata sandi sebagai teks biasa, jadi PhoneBox tidak memakainya. Ketik alamat stream secara manual.",
      "s.camera.noAnswer": "Tidak ada jawaban. Periksa alamatnya, atau cari di jaringan.",
      "s.camera.unusable": "Kamera tidak memberikan alamat stream yang bisa dipakai. Ketik secara manual."
    }
  },
  "th": {
    "strings": {
      "s.camera.search": "ค้นหาในเครือข่าย",
      "s.camera.ask": "ถามกล้อง…",
      "s.camera.streams": "แสดงสตรีม",
      "s.camera.pickFound": "(เลือกกล้อง)",
      "s.camera.pickStream": "(เลือกสตรีม)",
      "s.camera.noneFound": "ไม่มีกล้องตอบกลับ ให้พิมพ์ที่อยู่ของกล้องในช่องที่อยู่",
      "s.camera.needAddress": "พิมพ์ที่อยู่ของกล้องในช่องที่อยู่ก่อน (เช่น 192.168.1.20) หรือค้นหาในเครือข่าย",
      "s.camera.thenAsk": "เติมที่อยู่แล้ว ตอนนี้กด “ถามกล้อง…”",
      "s.camera.streamSet": "เติมที่อยู่สตรีมแล้ว กดบันทึกเพื่อใช้งาน",
      "s.camera.notLocal": "ถามได้เฉพาะกล้องในเครือข่ายของคุณเองเท่านั้น",
      "s.camera.badLogin": "กล้องปฏิเสธชื่อผู้ใช้หรือรหัสผ่าน",
      "s.camera.basicOnly": "กล้องนี้รับเฉพาะการเข้าสู่ระบบที่ส่งรหัสผ่านเป็นข้อความธรรมดา PhoneBox จึงไม่ใช้ ให้พิมพ์ที่อยู่สตรีมเอง",
      "s.camera.noAnswer": "ไม่มีการตอบกลับ ตรวจสอบที่อยู่ หรือค้นหาในเครือข่าย",
      "s.camera.unusable": "กล้องไม่ได้ให้ที่อยู่สตรีมที่ใช้ได้ ให้พิมพ์เอง"
    }
  },
  "uk": {
    "strings": {
      "s.camera.search": "Шукати в мережі",
      "s.camera.ask": "Запитати камеру…",
      "s.camera.streams": "Показати потоки",
      "s.camera.pickFound": "(виберіть камеру)",
      "s.camera.pickStream": "(виберіть потік)",
      "s.camera.noneFound": "Жодна камера не відповіла. Введіть її адресу в поле адреси.",
      "s.camera.needAddress": "Спочатку введіть адресу камери в поле адреси (наприклад, 192.168.1.20) або пошукайте в мережі.",
      "s.camera.thenAsk": "Адресу заповнено. Тепер натисніть «Запитати камеру…».",
      "s.camera.streamSet": "Адресу потоку заповнено. Натисніть «Зберегти», щоб використати її.",
      "s.camera.notLocal": "Запитати можна лише камеру у вашій мережі.",
      "s.camera.badLogin": "Камера відхилила ім’я користувача або пароль.",
      "s.camera.basicOnly": "Ця камера приймає лише вхід, що надсилає пароль відкритим текстом, тому PhoneBox його не використовує. Введіть адресу потоку вручну.",
      "s.camera.noAnswer": "Немає відповіді. Перевірте адресу або пошукайте в мережі.",
      "s.camera.unusable": "Камера не дала придатної адреси потоку. Введіть її вручну."
    }
  },
  "hi": {
    "strings": {
      "s.camera.search": "नेटवर्क में खोजें",
      "s.camera.ask": "कैमरा से पूछें…",
      "s.camera.streams": "स्ट्रीम दिखाएँ",
      "s.camera.pickFound": "(कैमरा चुनें)",
      "s.camera.pickStream": "(स्ट्रीम चुनें)",
      "s.camera.noneFound": "किसी कैमरा ने जवाब नहीं दिया। पता वाले खाने में उसका पता लिखें।",
      "s.camera.needAddress": "पहले पता वाले खाने में कैमरा का पता लिखें (जैसे 192.168.1.20), या नेटवर्क में खोजें।",
      "s.camera.thenAsk": "पता भर दिया गया है। अब “कैमरा से पूछें…” दबाएँ।",
      "s.camera.streamSet": "स्ट्रीम का पता भर दिया गया है। इस्तेमाल करने के लिए सहेजें दबाएँ।",
      "s.camera.notLocal": "सिर्फ़ आपके अपने नेटवर्क वाले कैमरा से पूछा जा सकता है।",
      "s.camera.badLogin": "कैमरा ने यूज़र नाम या कूटशब्द अस्वीकार कर दिया।",
      "s.camera.basicOnly": "यह कैमरा सिर्फ़ वह साइन-इन लेता है जो कूटशब्द को सादे टेक्स्ट में भेजता है, इसलिए PhoneBox उसका इस्तेमाल नहीं करता। स्ट्रीम का पता हाथ से लिखें।",
      "s.camera.noAnswer": "कोई जवाब नहीं। पता जाँचें, या नेटवर्क में खोजें।",
      "s.camera.unusable": "कैमरा ने स्ट्रीम का कोई काम का पता नहीं दिया। उसे हाथ से लिखें।"
    }
  },
  "cs": {
    "strings": {
      "s.camera.search": "Hledat v síti",
      "s.camera.ask": "Zeptat se kamery…",
      "s.camera.streams": "Zobrazit streamy",
      "s.camera.pickFound": "(vyberte kameru)",
      "s.camera.pickStream": "(vyberte stream)",
      "s.camera.noneFound": "Žádná kamera neodpověděla. Napište její adresu do pole adresy.",
      "s.camera.needAddress": "Nejprve napište adresu kamery do pole adresy (např. 192.168.1.20), nebo hledejte v síti.",
      "s.camera.thenAsk": "Adresa je vyplněna. Teď stiskněte „Zeptat se kamery…“.",
      "s.camera.streamSet": "Adresa streamu je vyplněna. Použijete ji stisknutím Uložit.",
      "s.camera.notLocal": "Zeptat se lze jen kamery ve vaší vlastní síti.",
      "s.camera.badLogin": "Kamera odmítla uživatelské jméno nebo heslo.",
      "s.camera.basicOnly": "Tato kamera přijímá jen přihlášení, které posílá heslo jako prostý text, proto ho PhoneBox nepoužívá. Adresu streamu napište ručně.",
      "s.camera.noAnswer": "Žádná odpověď. Zkontrolujte adresu, nebo hledejte v síti.",
      "s.camera.unusable": "Kamera nedala použitelnou adresu streamu. Napište ji ručně."
    }
  },
  "ar": {
    "strings": {
      "s.camera.search": "البحث في الشبكة",
      "s.camera.ask": "سؤال الكاميرا…",
      "s.camera.streams": "عرض البثوث",
      "s.camera.pickFound": "(اختر كاميرا)",
      "s.camera.pickStream": "(اختر بثًا)",
      "s.camera.noneFound": "لم تُجب أي كاميرا. اكتب عنوانها في حقل العنوان.",
      "s.camera.needAddress": "اكتب أولًا عنوان الكاميرا في حقل العنوان (مثل 192.168.1.20)، أو ابحث في الشبكة.",
      "s.camera.thenAsk": "تم ملء العنوان. اضغط الآن «سؤال الكاميرا…».",
      "s.camera.streamSet": "تم ملء عنوان البث. اضغط حفظ لاستخدامه.",
      "s.camera.notLocal": "لا يمكن سؤال إلا كاميرا على شبكتك.",
      "s.camera.badLogin": "رفضت الكاميرا اسم المستخدم أو كلمة السر.",
      "s.camera.basicOnly": "لا تقبل هذه الكاميرا إلا تسجيل دخول يرسل كلمة السر كنص صريح، لذلك لا يستخدمه PhoneBox. اكتب عنوان البث يدويًا.",
      "s.camera.noAnswer": "لا يوجد رد. تحقق من العنوان، أو ابحث في الشبكة.",
      "s.camera.unusable": "لم تُعطِ الكاميرا عنوان بث يمكن استخدامه. اكتبه يدويًا."
    }
  },
  "fa": {
    "strings": {
      "s.camera.search": "جستجو در شبکه",
      "s.camera.ask": "پرسیدن از دوربین…",
      "s.camera.streams": "نمایش جریان‌ها",
      "s.camera.pickFound": "(دوربینی را انتخاب کنید)",
      "s.camera.pickStream": "(جریانی را انتخاب کنید)",
      "s.camera.noneFound": "هیچ دوربینی پاسخ نداد. نشانی آن را در کادر نشانی بنویسید.",
      "s.camera.needAddress": "ابتدا نشانی دوربین را در کادر نشانی بنویسید (مانند 192.168.1.20)، یا در شبکه جستجو کنید.",
      "s.camera.thenAsk": "نشانی پر شد. اکنون «پرسیدن از دوربین…» را بزنید.",
      "s.camera.streamSet": "نشانی جریان پر شد. برای استفاده، ذخیره را بزنید.",
      "s.camera.notLocal": "فقط می‌توان از دوربینی در شبکه خودتان پرسید.",
      "s.camera.badLogin": "دوربین نام کاربری یا گذرواژه را نپذیرفت.",
      "s.camera.basicOnly": "این دوربین فقط ورودی را می‌پذیرد که گذرواژه را به‌صورت متن ساده می‌فرستد، بنابراین PhoneBox از آن استفاده نمی‌کند. نشانی جریان را دستی بنویسید.",
      "s.camera.noAnswer": "پاسخی نیامد. نشانی را بررسی کنید، یا در شبکه جستجو کنید.",
      "s.camera.unusable": "دوربین نشانی جریان قابل استفاده‌ای نداد. آن را دستی بنویسید."
    }
  },
  "zh-Hant": {
    "strings": {
      "s.camera.search": "在網路中搜尋",
      "s.camera.ask": "詢問攝影機…",
      "s.camera.streams": "顯示串流",
      "s.camera.pickFound": "（選擇一個攝影機）",
      "s.camera.pickStream": "（選擇一個串流）",
      "s.camera.noneFound": "沒有攝影機回應。請在地址欄中輸入攝影機的地址。",
      "s.camera.needAddress": "請先在地址欄中輸入攝影機的地址（例如 192.168.1.20），或在網路中搜尋。",
      "s.camera.thenAsk": "地址已填入。現在請按「詢問攝影機…」。",
      "s.camera.streamSet": "串流地址已填入。按「儲存」後生效。",
      "s.camera.notLocal": "只能詢問你自己網路中的攝影機。",
      "s.camera.badLogin": "攝影機拒絕了使用者名稱或密碼。",
      "s.camera.basicOnly": "此攝影機只接受以明文傳送密碼的登入方式，因此 PhoneBox 不使用它。請手動輸入串流地址。",
      "s.camera.noAnswer": "沒有回應。請檢查地址，或在網路中搜尋。",
      "s.camera.unusable": "攝影機沒有提供可用的串流地址。請手動輸入。"
    }
  }
}));
