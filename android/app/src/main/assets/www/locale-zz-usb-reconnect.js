// Settings › Phone connection: find the computer again when it starts with the phone already plugged in (#1825).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": { "strings": {
    "s.conn.usbReconnect": "Reconnect the phone when the computer starts",
    "s.conn.usbReconnectHint": "For a phone that stays plugged in. A computer that is still starting can look like a wall charger to the phone, which then only charges until the cable is plugged in again. A small script on the phone (Android 9 or later) makes it look again, for about 5 minutes. The agent starts it whenever the phone connects over USB; it ends when the phone restarts or you turn this off. Tried on one phone so far (Pixel 6)."
  } },
  "tr": { "strings": {
    "s.conn.usbReconnect": "Bilgisayar açılınca telefonu yeniden bağla",
    "s.conn.usbReconnectHint": "Sürekli takılı duran telefonlar için. Henüz açılmakta olan bir bilgisayar telefona duvar şarjı gibi görünebilir; telefon da kablo yeniden takılana kadar yalnızca şarj olur. Telefondaki küçük bir betik (Android 9 veya üstü) yaklaşık 5 dakika boyunca yeniden aramasını sağlar. Ajan, telefon USB ile her bağlandığında onu başlatır; telefon yeniden başlatılınca veya bunu kapatınca sona erer. Şimdiye kadar yalnızca bir telefonda denendi (Pixel 6)."
  } },
  "de": { "strings": {
    "s.conn.usbReconnect": "Telefon beim Start des Computers wieder verbinden",
    "s.conn.usbReconnectHint": "Für ein Telefon, das immer eingesteckt bleibt. Ein Computer, der noch startet, kann für das Telefon wie ein Netzteil aussehen; es lädt dann nur, bis das Kabel neu eingesteckt wird. Ein kleines Skript auf dem Telefon (Android 9 oder neuer) lässt es etwa 5 Minuten lang erneut suchen. Der Agent startet es bei jeder USB-Verbindung; es endet, wenn das Telefon neu startet oder du dies ausschaltest. Bisher nur auf einem Telefon getestet (Pixel 6)."
  } },
  "fr": { "strings": {
    "s.conn.usbReconnect": "Reconnecter le téléphone au démarrage de l'ordinateur",
    "s.conn.usbReconnectHint": "Pour un téléphone qui reste branché. Un ordinateur en train de démarrer peut passer pour un chargeur mural : le téléphone ne fait alors que charger, jusqu'à ce qu'on rebranche le câble. Un petit script sur le téléphone (Android 9 ou plus récent) relance la recherche pendant environ 5 minutes. L'agent le démarre à chaque connexion USB du téléphone ; il s'arrête quand le téléphone redémarre ou quand vous désactivez cette option. Testé pour l'instant sur un seul téléphone (Pixel 6)."
  } },
  "es": { "strings": {
    "s.conn.usbReconnect": "Volver a conectar el teléfono al encender el ordenador",
    "s.conn.usbReconnectHint": "Para un teléfono que está siempre enchufado. Un ordenador que aún está arrancando puede parecerle un cargador de pared, y el teléfono solo carga hasta que se vuelve a enchufar el cable. Un pequeño script en el teléfono (Android 9 o posterior) hace que vuelva a buscar durante unos 5 minutos. El agente lo inicia cada vez que el teléfono se conecta por USB; termina cuando el teléfono se reinicia o al desactivar esta opción. Probado por ahora en un solo teléfono (Pixel 6)."
  } },
  "it": { "strings": {
    "s.conn.usbReconnect": "Ricollega il telefono all'avvio del computer",
    "s.conn.usbReconnectHint": "Per un telefono che resta sempre collegato. Un computer ancora in avvio può sembrargli un caricatore da parete: il telefono si limita a caricarsi finché il cavo non viene ricollegato. Un piccolo script sul telefono (Android 9 o successivo) lo fa cercare di nuovo per circa 5 minuti. L'agente lo avvia a ogni connessione USB del telefono; termina quando il telefono si riavvia o disattivi questa opzione. Finora provato su un solo telefono (Pixel 6)."
  } },
  "pt": { "strings": {
    "s.conn.usbReconnect": "Voltar a ligar o telefone quando o computador arranca",
    "s.conn.usbReconnectHint": "Para um telefone que está sempre ligado ao cabo. Um computador que ainda está a arrancar pode parecer-lhe um carregador de parede, e o telefone só carrega até o cabo ser ligado de novo. Um pequeno script no telefone (Android 9 ou posterior) fá-lo procurar outra vez durante cerca de 5 minutos. O agente inicia-o sempre que o telefone se liga por USB; termina quando o telefone reinicia ou ao desativar esta opção. Testado até agora num único telefone (Pixel 6)."
  } },
  "pt-BR": { "strings": {
    "s.conn.usbReconnect": "Reconectar o telefone quando o computador ligar",
    "s.conn.usbReconnectHint": "Para um telefone que fica sempre conectado ao cabo. Um computador que ainda está iniciando pode parecer um carregador de parede, e o telefone só carrega até o cabo ser reconectado. Um pequeno script no telefone (Android 9 ou mais recente) faz com que ele procure de novo por cerca de 5 minutos. O agente o inicia sempre que o telefone se conecta por USB; ele termina quando o telefone reinicia ou quando você desativa esta opção. Testado até agora em um único telefone (Pixel 6)."
  } },
  "ro": { "strings": {
    "s.conn.usbReconnect": "Reconectează telefonul la pornirea computerului",
    "s.conn.usbReconnectHint": "Pentru un telefon care rămâne mereu conectat. Un computer care încă pornește îi poate părea un încărcător de perete, iar telefonul doar se încarcă până când cablul este reconectat. Un mic script de pe telefon (Android 9 sau mai nou) îl face să caute din nou timp de circa 5 minute. Agentul îl pornește la fiecare conectare prin USB; se oprește când telefonul repornește sau când dezactivezi opțiunea. Testat deocamdată pe un singur telefon (Pixel 6)."
  } },
  "nl": { "strings": {
    "s.conn.usbReconnect": "Telefoon opnieuw verbinden als de computer start",
    "s.conn.usbReconnectHint": "Voor een telefoon die altijd aangesloten blijft. Een computer die nog opstart kan voor de telefoon op een stopcontactlader lijken; die laadt dan alleen op tot de kabel opnieuw wordt aangesloten. Een klein script op de telefoon (Android 9 of nieuwer) laat hem ongeveer 5 minuten opnieuw zoeken. De agent start het bij elke USB-verbinding; het stopt als de telefoon herstart of als je dit uitzet. Tot nu toe op één telefoon getest (Pixel 6)."
  } },
  "pl": { "strings": {
    "s.conn.usbReconnect": "Połącz telefon ponownie po włączeniu komputera",
    "s.conn.usbReconnectHint": "Dla telefonu, który jest stale podłączony. Uruchamiający się jeszcze komputer może wyglądać dla telefonu jak ładowarka sieciowa; telefon tylko się wtedy ładuje, dopóki kabel nie zostanie podłączony ponownie. Mały skrypt w telefonie (Android 9 lub nowszy) każe mu szukać od nowa przez około 5 minut. Agent uruchamia go przy każdym połączeniu USB; kończy się po ponownym uruchomieniu telefonu lub wyłączeniu tej opcji. Przetestowano dotąd tylko na jednym telefonie (Pixel 6)."
  } },
  "ru": { "strings": {
    "s.conn.usbReconnect": "Подключать телефон снова при включении компьютера",
    "s.conn.usbReconnectHint": "Для телефона, который всегда подключён. Ещё загружающийся компьютер может выглядеть для телефона как сетевая зарядка: тогда он только заряжается, пока кабель не подключат заново. Небольшой скрипт на телефоне (Android 9 или новее) заставляет его искать снова в течение примерно 5 минут. Агент запускает его при каждом подключении по USB; он завершается при перезагрузке телефона или отключении этой настройки. Пока проверено только на одном телефоне (Pixel 6)."
  } },
  "el": { "strings": {
    "s.conn.usbReconnect": "Επανασύνδεση του τηλεφώνου όταν ξεκινά ο υπολογιστής",
    "s.conn.usbReconnectHint": "Για τηλέφωνο που μένει πάντα συνδεδεμένο. Ένας υπολογιστής που ακόμη ξεκινά μπορεί να μοιάζει με φορτιστή τοίχου, και το τηλέφωνο απλώς φορτίζει μέχρι να συνδεθεί ξανά το καλώδιο. Ένα μικρό σενάριο στο τηλέφωνο (Android 9 ή νεότερο) το κάνει να ψάξει ξανά για περίπου 5 λεπτά. Ο agent το ξεκινά σε κάθε σύνδεση USB· σταματά όταν το τηλέφωνο επανεκκινήσει ή όταν το απενεργοποιήσετε. Έχει δοκιμαστεί μέχρι στιγμής σε ένα μόνο τηλέφωνο (Pixel 6)."
  } },
  "vi": { "strings": {
    "s.conn.usbReconnect": "Kết nối lại điện thoại khi máy tính khởi động",
    "s.conn.usbReconnectHint": "Dành cho điện thoại luôn cắm cáp. Máy tính đang khởi động có thể bị điện thoại nhầm là củ sạc, nên điện thoại chỉ sạc cho đến khi cắm lại cáp. Một tập lệnh nhỏ trên điện thoại (Android 9 trở lên) giúp nó tìm lại trong khoảng 5 phút. Agent chạy tập lệnh mỗi khi điện thoại kết nối qua USB; nó kết thúc khi điện thoại khởi động lại hoặc khi bạn tắt mục này. Hiện mới được thử trên một điện thoại (Pixel 6)."
  } },
  "zh": { "strings": {
    "s.conn.usbReconnect": "电脑启动时重新连接手机",
    "s.conn.usbReconnectHint": "适合一直插着的手机。仍在启动的电脑可能被手机当成墙上充电器，此后手机只充电，直到重新插拔数据线。手机上的一个小脚本（Android 9 或更高版本）会让它在约 5 分钟内重新查找。手机每次经 USB 连接时，代理都会启动该脚本；手机重启或关闭此选项后，脚本即结束。目前仅在一部手机上测试过（Pixel 6）。"
  } },
  "ja": { "strings": {
    "s.conn.usbReconnect": "パソコンの起動時にスマホを再接続",
    "s.conn.usbReconnectHint": "つないだままのスマホ向けです。起動途中のパソコンはスマホから壁の充電器に見えることがあり、その場合はケーブルを挿し直すまで充電だけになります。スマホ上の小さなスクリプト（Android 9 以降）が約 5 分間、もう一度探させます。エージェントは USB 接続のたびにこれを開始し、スマホの再起動時かこの設定をオフにしたときに終了します。これまでに試したのは 1 台のスマホ（Pixel 6）だけです。"
  } },
  "ko": { "strings": {
    "s.conn.usbReconnect": "컴퓨터가 켜질 때 핸드폰 다시 연결",
    "s.conn.usbReconnectHint": "항상 꽂아 두는 핸드폰용입니다. 아직 부팅 중인 컴퓨터는 핸드폰에 벽면 충전기처럼 보일 수 있어, 케이블을 다시 꽂을 때까지 충전만 됩니다. 핸드폰의 작은 스크립트(Android 9 이상)가 약 5분 동안 다시 찾게 합니다. 에이전트는 USB로 연결될 때마다 스크립트를 시작하며, 핸드폰을 다시 시작하거나 이 설정을 끄면 종료됩니다. 지금까지 핸드폰 한 대(Pixel 6)에서만 테스트했습니다."
  } },
  "id": { "strings": {
    "s.conn.usbReconnect": "Hubungkan ulang ponsel saat komputer dinyalakan",
    "s.conn.usbReconnectHint": "Untuk ponsel yang selalu tercolok. Komputer yang masih menyala bisa tampak seperti pengisi daya dinding, sehingga ponsel hanya mengisi daya sampai kabel dicolokkan ulang. Skrip kecil di ponsel (Android 9 atau lebih baru) membuatnya mencari lagi selama sekitar 5 menit. Agen menjalankannya setiap kali ponsel terhubung lewat USB; skrip berakhir saat ponsel dimulai ulang atau opsi ini dimatikan. Sejauh ini baru diuji pada satu ponsel (Pixel 6)."
  } },
  "th": { "strings": {
    "s.conn.usbReconnect": "เชื่อมต่อโทรศัพท์อีกครั้งเมื่อคอมพิวเตอร์เริ่มทำงาน",
    "s.conn.usbReconnectHint": "สำหรับโทรศัพท์ที่เสียบสายไว้ตลอด คอมพิวเตอร์ที่กำลังเริ่มทำงานอาจดูเหมือนที่ชาร์จติดผนัง โทรศัพท์จึงชาร์จอย่างเดียวจนกว่าจะเสียบสายใหม่ สคริปต์เล็ก ๆ บนโทรศัพท์ (Android 9 ขึ้นไป) จะทำให้ค้นหาอีกครั้งนานประมาณ 5 นาที เอเจนต์เริ่มสคริปต์ทุกครั้งที่โทรศัพท์เชื่อมต่อผ่าน USB และสคริปต์จะจบเมื่อโทรศัพท์รีสตาร์ตหรือคุณปิดตัวเลือกนี้ ขณะนี้ทดสอบแล้วกับโทรศัพท์เพียงเครื่องเดียว (Pixel 6)"
  } },
  "uk": { "strings": {
    "s.conn.usbReconnect": "Підключати телефон знову під час увімкнення комп'ютера",
    "s.conn.usbReconnectHint": "Для телефона, який завжди підключений. Комп'ютер, що ще запускається, може виглядати для телефона як мережева зарядка: тоді він лише заряджається, доки кабель не підключать знову. Невеликий скрипт на телефоні (Android 9 або новіша версія) змушує його шукати знову протягом приблизно 5 хвилин. Агент запускає його під час кожного підключення через USB; він завершується після перезапуску телефона або вимкнення цього параметра. Поки що перевірено лише на одному телефоні (Pixel 6)."
  } },
  "hi": { "strings": {
    "s.conn.usbReconnect": "कंप्यूटर चालू होने पर फ़ोन को फिर से जोड़ें",
    "s.conn.usbReconnectHint": "हमेशा प्लग में रहने वाले फ़ोन के लिए। चालू हो रहा कंप्यूटर फ़ोन को दीवार का चार्जर लग सकता है; तब केबल दोबारा लगाने तक फ़ोन सिर्फ़ चार्ज होता है। फ़ोन पर एक छोटी स्क्रिप्ट (Android 9 या नया) उससे लगभग 5 मिनट तक फिर से खोज कराती है। USB से हर बार जुड़ने पर एजेंट इसे शुरू करता है; फ़ोन के रीस्टार्ट होने या इसे बंद करने पर यह समाप्त हो जाती है। अब तक इसे केवल एक फ़ोन (Pixel 6) पर आज़माया गया है।"
  } },
  "cs": { "strings": {
    "s.conn.usbReconnect": "Znovu připojit telefon při spuštění počítače",
    "s.conn.usbReconnectHint": "Pro telefon, který zůstává stále zapojený. Počítač, který se teprve spouští, může telefonu připadat jako nabíječka do zásuvky; telefon se pak jen nabíjí, dokud kabel znovu nezapojíte. Malý skript v telefonu (Android 9 nebo novější) ho nechá asi 5 minut hledat znovu. Agent ho spustí při každém připojení přes USB; skončí, když se telefon restartuje nebo tuto volbu vypnete. Zatím vyzkoušeno jen na jednom telefonu (Pixel 6)."
  } },
  "ar": { "strings": {
    "s.conn.usbReconnect": "إعادة توصيل الهاتف عند تشغيل الكمبيوتر",
    "s.conn.usbReconnectHint": "للهاتف الذي يبقى موصولًا دائمًا. قد يبدو الكمبيوتر الذي ما زال يبدأ تشغيله كشاحن حائط، فيكتفي الهاتف بالشحن إلى أن يُعاد توصيل الكابل. يجعله برنامج نصي صغير على الهاتف (Android 9 أو أحدث) يبحث من جديد لمدة 5 دقائق تقريبًا. يشغّله الوكيل كلما اتصل الهاتف عبر USB، وينتهي عند إعادة تشغيل الهاتف أو إيقاف هذا الخيار. جُرِّب حتى الآن على هاتف واحد فقط (Pixel 6)."
  } },
  "fa": { "strings": {
    "s.conn.usbReconnect": "اتصال دوبارهٔ گوشی هنگام روشن شدن رایانه",
    "s.conn.usbReconnectHint": "برای گوشی‌ای که همیشه به کابل وصل است. رایانه‌ای که هنوز در حال بالا آمدن است ممکن است برای گوشی مثل شارژر دیواری به نظر برسد و گوشی تا وصل کردن دوبارهٔ کابل فقط شارژ شود. یک اسکریپت کوچک روی گوشی (اندروید ۹ یا جدیدتر) حدود ۵ دقیقه آن را وادار به جستجوی دوباره می‌کند. عامل با هر اتصال USB آن را اجرا می‌کند و با راه‌اندازی دوبارهٔ گوشی یا خاموش کردن این گزینه پایان می‌یابد. تاکنون فقط روی یک گوشی (Pixel 6) آزمایش شده است."
  } },
  "zh-Hant": { "strings": {
    "s.conn.usbReconnect": "電腦啟動時重新連接手機",
    "s.conn.usbReconnectHint": "適合一直插著的手機。仍在啟動的電腦可能被手機當成牆上充電器，之後手機只會充電，直到重新插拔傳輸線。手機上的一個小指令碼（Android 9 或更新版本）會讓它在約 5 分鐘內重新尋找。手機每次透過 USB 連接時，代理程式都會啟動它；手機重新啟動或關閉此選項後，指令碼就會結束。目前僅在一支手機上測試過（Pixel 6）。"
  } }
}));
