// PhoneBox interface translations for Settings › Display › When a notification arrives (#1835) and the swapped volume keys (#2521). See docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.display.notifyWith": "When a notification arrives",
      "s.display.notifyWith.both": "Message and vibration",
      "s.display.notifyWith.show": "Message only",
      "s.display.notifyWith.vibrate": "Vibration only",
      "s.display.notifyWith.hint": "It is in the Notifications widget either way. The message still shows when the phone can't vibrate, such as with vibration off. A webhook that asks for a vibration gets it.",
      "s.display.volumeKeysSwap": "Reverse the volume keys: they turn the pages the other way round"
    }
  },
  "tr": {
    "strings": {
      "s.display.notifyWith": "Bir bildirim geldiğinde",
      "s.display.notifyWith.both": "Mesaj ve titreşim",
      "s.display.notifyWith.show": "Yalnızca mesaj",
      "s.display.notifyWith.vibrate": "Yalnızca titreşim",
      "s.display.notifyWith.hint": "Her durumda Bildirimler widget'ında yer alır. Telefon titreyemiyorsa, örneğin titreşim kapalıyken, mesaj yine görünür. Titreşim isteyen bir webhook titreştirir.",
      "s.display.volumeKeysSwap": "Ses tuşlarını ters çevir: sayfaları öbür yöne değiştirsinler"
    }
  },
  "de": {
    "strings": {
      "s.display.notifyWith": "Wenn eine Benachrichtigung eintrifft",
      "s.display.notifyWith.both": "Meldung und Vibration",
      "s.display.notifyWith.show": "Nur Meldung",
      "s.display.notifyWith.vibrate": "Nur Vibration",
      "s.display.notifyWith.hint": "Sie steht in jedem Fall im Widget „Benachrichtigungen“. Kann das Telefon nicht vibrieren, etwa bei ausgeschalteter Vibration, erscheint die Meldung trotzdem. Ein Webhook, der eine Vibration verlangt, bekommt sie.",
      "s.display.volumeKeysSwap": "Lautstärketasten umkehren: Sie blättern in die andere Richtung"
    }
  },
  "fr": {
    "strings": {
      "s.display.notifyWith": "Quand une notification arrive",
      "s.display.notifyWith.both": "Message et vibration",
      "s.display.notifyWith.show": "Message seulement",
      "s.display.notifyWith.vibrate": "Vibration seulement",
      "s.display.notifyWith.hint": "Elle figure toujours dans le widget Notifications. Le message s'affiche quand même si le téléphone ne peut pas vibrer, par exemple avec la vibration désactivée. Un webhook qui demande une vibration l'obtient.",
      "s.display.volumeKeysSwap": "Inverser les touches de volume : elles changent de page dans l'autre sens"
    }
  },
  "es": {
    "strings": {
      "s.display.notifyWith": "Cuando llega una notificación",
      "s.display.notifyWith.both": "Mensaje y vibración",
      "s.display.notifyWith.show": "Solo mensaje",
      "s.display.notifyWith.vibrate": "Solo vibración",
      "s.display.notifyWith.hint": "En todos los casos aparece en el widget Notificaciones. El mensaje se muestra igualmente si el teléfono no puede vibrar, por ejemplo con la vibración desactivada. Un webhook que pide vibración la obtiene.",
      "s.display.volumeKeysSwap": "Invertir las teclas de volumen: cambian de página en el otro sentido"
    }
  },
  "it": {
    "strings": {
      "s.display.notifyWith": "Quando arriva una notifica",
      "s.display.notifyWith.both": "Messaggio e vibrazione",
      "s.display.notifyWith.show": "Solo messaggio",
      "s.display.notifyWith.vibrate": "Solo vibrazione",
      "s.display.notifyWith.hint": "È comunque nel widget Notifiche. Il messaggio appare lo stesso se il telefono non può vibrare, per esempio con la vibrazione disattivata. Un webhook che chiede una vibrazione la ottiene.",
      "s.display.volumeKeysSwap": "Inverti i tasti volume: cambiano pagina nell'altro senso"
    }
  },
  "pt": {
    "strings": {
      "s.display.notifyWith": "Quando chega uma notificação",
      "s.display.notifyWith.both": "Mensagem e vibração",
      "s.display.notifyWith.show": "Só mensagem",
      "s.display.notifyWith.vibrate": "Só vibração",
      "s.display.notifyWith.hint": "Fica sempre no widget Notificações. A mensagem aparece na mesma se o telemóvel não puder vibrar, por exemplo com a vibração desligada. Um webhook que pede vibração obtém-na.",
      "s.display.volumeKeysSwap": "Inverter as teclas de volume: mudam de página no outro sentido"
    }
  },
  "pt-BR": {
    "strings": {
      "s.display.notifyWith": "Quando chegar uma notificação",
      "s.display.notifyWith.both": "Mensagem e vibração",
      "s.display.notifyWith.show": "Só mensagem",
      "s.display.notifyWith.vibrate": "Só vibração",
      "s.display.notifyWith.hint": "Ela fica sempre no widget Notificações. A mensagem aparece mesmo assim se o celular não puder vibrar, por exemplo com a vibração desativada. Um webhook que pede vibração a recebe.",
      "s.display.volumeKeysSwap": "Inverter as teclas de volume: mudam de página no outro sentido"
    }
  },
  "ro": {
    "strings": {
      "s.display.notifyWith": "Când sosește o notificare",
      "s.display.notifyWith.both": "Mesaj și vibrație",
      "s.display.notifyWith.show": "Doar mesaj",
      "s.display.notifyWith.vibrate": "Doar vibrație",
      "s.display.notifyWith.hint": "Rămâne oricum în widgetul Notificări. Mesajul apare totuși dacă telefonul nu poate vibra, de exemplu cu vibrația oprită. Un webhook care cere vibrație o primește.",
      "s.display.volumeKeysSwap": "Inversează tastele de volum: schimbă paginile în celălalt sens"
    }
  },
  "nl": {
    "strings": {
      "s.display.notifyWith": "Als er een melding binnenkomt",
      "s.display.notifyWith.both": "Bericht en trilling",
      "s.display.notifyWith.show": "Alleen bericht",
      "s.display.notifyWith.vibrate": "Alleen trilling",
      "s.display.notifyWith.hint": "Hij staat hoe dan ook in de widget Meldingen. Het bericht verschijnt toch als de telefoon niet kan trillen, bijvoorbeeld met trillen uit. Een webhook die om een trilling vraagt, krijgt die.",
      "s.display.volumeKeysSwap": "Volumeknoppen omkeren: ze bladeren de andere kant op"
    }
  },
  "pl": {
    "strings": {
      "s.display.notifyWith": "Gdy nadejdzie powiadomienie",
      "s.display.notifyWith.both": "Komunikat i wibracja",
      "s.display.notifyWith.show": "Tylko komunikat",
      "s.display.notifyWith.vibrate": "Tylko wibracja",
      "s.display.notifyWith.hint": "I tak trafia do widżetu Powiadomienia. Komunikat pojawi się mimo to, jeśli telefon nie może wibrować, na przykład przy wyłączonych wibracjach. Webhook, który prosi o wibrację, ją otrzyma.",
      "s.display.volumeKeysSwap": "Odwróć klawisze głośności: zmieniają strony w drugą stronę"
    }
  },
  "ru": {
    "strings": {
      "s.display.notifyWith": "Когда приходит уведомление",
      "s.display.notifyWith.both": "Сообщение и вибрация",
      "s.display.notifyWith.show": "Только сообщение",
      "s.display.notifyWith.vibrate": "Только вибрация",
      "s.display.notifyWith.hint": "В виджете «Уведомления» оно появится в любом случае. Если телефон не может вибрировать, например вибрация выключена, сообщение всё равно показывается. Вебхук, который просит вибрацию, её получает.",
      "s.display.volumeKeysSwap": "Развернуть кнопки громкости: страницы листаются в другую сторону"
    }
  },
  "el": {
    "strings": {
      "s.display.notifyWith": "Όταν φτάνει μια ειδοποίηση",
      "s.display.notifyWith.both": "Μήνυμα και δόνηση",
      "s.display.notifyWith.show": "Μόνο μήνυμα",
      "s.display.notifyWith.vibrate": "Μόνο δόνηση",
      "s.display.notifyWith.hint": "Υπάρχει έτσι κι αλλιώς στο widget Ειδοποιήσεις. Το μήνυμα εμφανίζεται και πάλι αν το τηλέφωνο δεν μπορεί να δονηθεί, π.χ. με τη δόνηση κλειστή. Ένα webhook που ζητά δόνηση την παίρνει.",
      "s.display.volumeKeysSwap": "Αντιστροφή των πλήκτρων έντασης: αλλάζουν σελίδα προς την άλλη κατεύθυνση"
    }
  },
  "vi": {
    "strings": {
      "s.display.notifyWith": "Khi có thông báo đến",
      "s.display.notifyWith.both": "Thông điệp và rung",
      "s.display.notifyWith.show": "Chỉ thông điệp",
      "s.display.notifyWith.vibrate": "Chỉ rung",
      "s.display.notifyWith.hint": "Thông báo luôn có trong widget Thông báo. Thông điệp vẫn hiện nếu điện thoại không rung được, chẳng hạn khi tắt rung. Webhook yêu cầu rung thì vẫn rung.",
      "s.display.volumeKeysSwap": "Đảo chiều phím âm lượng: chuyển trang theo hướng ngược lại"
    }
  },
  "zh": {
    "strings": {
      "s.display.notifyWith": "收到通知时",
      "s.display.notifyWith.both": "消息和振动",
      "s.display.notifyWith.show": "仅消息",
      "s.display.notifyWith.vibrate": "仅振动",
      "s.display.notifyWith.hint": "无论如何，通知都会出现在“通知”小组件中。如果手机无法振动（例如已关闭振动），仍会显示消息。要求振动的 webhook 会触发振动。",
      "s.display.volumeKeysSwap": "反转音量键：按相反方向翻页"
    }
  },
  "ja": {
    "strings": {
      "s.display.notifyWith": "通知が届いたとき",
      "s.display.notifyWith.both": "メッセージとバイブレーション",
      "s.display.notifyWith.show": "メッセージのみ",
      "s.display.notifyWith.vibrate": "バイブレーションのみ",
      "s.display.notifyWith.hint": "どの場合も「通知」ウィジェットに残ります。バイブレーションがオフのときなど、端末が振動できない場合はメッセージが表示されます。振動を指定した Webhook では振動します。",
      "s.display.volumeKeysSwap": "音量キーを逆にする：ページを逆方向に切り替えます"
    }
  },
  "ko": {
    "strings": {
      "s.display.notifyWith": "알림이 도착하면",
      "s.display.notifyWith.both": "메시지와 진동",
      "s.display.notifyWith.show": "메시지만",
      "s.display.notifyWith.vibrate": "진동만",
      "s.display.notifyWith.hint": "어느 경우든 알림 위젯에 남습니다. 진동이 꺼져 있는 등 휴대폰이 진동할 수 없으면 메시지가 표시됩니다. 진동을 요청한 웹훅은 진동합니다.",
      "s.display.volumeKeysSwap": "볼륨 키 반대로: 페이지를 반대 방향으로 넘깁니다"
    }
  },
  "id": {
    "strings": {
      "s.display.notifyWith": "Saat notifikasi masuk",
      "s.display.notifyWith.both": "Pesan dan getaran",
      "s.display.notifyWith.show": "Hanya pesan",
      "s.display.notifyWith.vibrate": "Hanya getaran",
      "s.display.notifyWith.hint": "Notifikasi tetap ada di widget Notifikasi. Pesan tetap tampil jika ponsel tidak dapat bergetar, misalnya saat getaran dimatikan. Webhook yang meminta getaran akan mendapatkannya.",
      "s.display.volumeKeysSwap": "Balikkan tombol volume: halaman berganti ke arah sebaliknya"
    }
  },
  "th": {
    "strings": {
      "s.display.notifyWith": "เมื่อมีการแจ้งเตือนเข้ามา",
      "s.display.notifyWith.both": "ข้อความและการสั่น",
      "s.display.notifyWith.show": "เฉพาะข้อความ",
      "s.display.notifyWith.vibrate": "เฉพาะการสั่น",
      "s.display.notifyWith.hint": "การแจ้งเตือนจะอยู่ในวิดเจ็ตการแจ้งเตือนเสมอ หากโทรศัพท์สั่นไม่ได้ เช่น ปิดการสั่นไว้ ข้อความจะยังแสดง webhook ที่ขอให้สั่นจะทำให้สั่น",
      "s.display.volumeKeysSwap": "กลับทิศปุ่มปรับระดับเสียง: เปลี่ยนหน้าไปทิศตรงข้าม"
    }
  },
  "uk": {
    "strings": {
      "s.display.notifyWith": "Коли надходить сповіщення",
      "s.display.notifyWith.both": "Повідомлення і вібрація",
      "s.display.notifyWith.show": "Лише повідомлення",
      "s.display.notifyWith.vibrate": "Лише вібрація",
      "s.display.notifyWith.hint": "У віджеті «Сповіщення» воно буде в будь-якому разі. Якщо телефон не може вібрувати, наприклад вібрацію вимкнено, повідомлення все одно показується. Вебхук, який просить вібрацію, її отримує.",
      "s.display.volumeKeysSwap": "Розвернути клавіші гучності: сторінки гортаються в інший бік"
    }
  },
  "hi": {
    "strings": {
      "s.display.notifyWith": "सूचना आने पर",
      "s.display.notifyWith.both": "संदेश और कंपन",
      "s.display.notifyWith.show": "केवल संदेश",
      "s.display.notifyWith.vibrate": "केवल कंपन",
      "s.display.notifyWith.hint": "सूचना हर हाल में सूचनाएँ विजेट में रहती है। यदि फ़ोन कंपन नहीं कर सकता, जैसे कंपन बंद होने पर, तो संदेश फिर भी दिखता है। कंपन माँगने वाले वेबहुक पर कंपन होता है।",
      "s.display.volumeKeysSwap": "वॉल्यूम कुंजियाँ उलटें: पृष्ठ दूसरी दिशा में बदलते हैं"
    }
  },
  "cs": {
    "strings": {
      "s.display.notifyWith": "Když přijde oznámení",
      "s.display.notifyWith.both": "Zpráva a vibrace",
      "s.display.notifyWith.show": "Jen zpráva",
      "s.display.notifyWith.vibrate": "Jen vibrace",
      "s.display.notifyWith.hint": "Ve widgetu Oznámení je tak či tak. Zpráva se přesto zobrazí, když telefon nemůže vibrovat, třeba s vypnutými vibracemi. Webhook, který žádá o vibraci, ji dostane.",
      "s.display.volumeKeysSwap": "Obrátit klávesy hlasitosti: stránky se přepínají opačným směrem"
    }
  },
  "ar": {
    "strings": {
      "s.display.notifyWith": "عند وصول إشعار",
      "s.display.notifyWith.both": "رسالة واهتزاز",
      "s.display.notifyWith.show": "رسالة فقط",
      "s.display.notifyWith.vibrate": "اهتزاز فقط",
      "s.display.notifyWith.hint": "يبقى الإشعار في أداة الإشعارات في كل الأحوال. تظهر الرسالة مع ذلك إذا تعذّر على الهاتف الاهتزاز، كأن يكون الاهتزاز متوقفًا. الويب هوك الذي يطلب اهتزازًا يحصل عليه.",
      "s.display.volumeKeysSwap": "عكس مفتاحي الصوت: تتبدّل الصفحات في الاتجاه الآخر"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.display.notifyWith": "收到通知時",
      "s.display.notifyWith.both": "訊息和震動",
      "s.display.notifyWith.show": "僅訊息",
      "s.display.notifyWith.vibrate": "僅震動",
      "s.display.notifyWith.hint": "無論如何，通知都會出現在「通知」小工具中。如果手機無法震動（例如已關閉震動），仍會顯示訊息。要求震動的 webhook 會觸發震動。",
      "s.display.volumeKeysSwap": "反轉音量鍵：以相反方向翻頁"
    }
  },
  "fa": {
    "strings": {
      "s.display.notifyWith": "هنگام رسیدن اعلان",
      "s.display.notifyWith.both": "پیام و لرزش",
      "s.display.notifyWith.show": "فقط پیام",
      "s.display.notifyWith.vibrate": "فقط لرزش",
      "s.display.notifyWith.hint": "اعلان در هر حال در ویجت اعلان‌ها می‌ماند. اگر تلفن نتواند بلرزد، مثلاً وقتی لرزش خاموش است، پیام باز هم نشان داده می‌شود. وب‌هوکی که لرزش بخواهد آن را می‌گیرد.",
      "s.display.volumeKeysSwap": "وارونه کردن کلیدهای صدا: صفحه‌ها در جهت دیگر ورق می‌خورند"
    }
  }
}));
