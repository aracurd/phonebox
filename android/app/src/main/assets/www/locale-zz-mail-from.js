'use strict';
// The "there is unread mail from" rule (#981). Loaded after locale-zz-night.js.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {"strings": {"s.r.sn.c.mail-from": "there is unread mail from a sender", "s.r.mailFromMatch": "senders (e.g. ana@example.com|@example.org|Ana)"}},
  "tr": {"strings": {"s.r.sn.c.mail-from": "bir gönderenden okunmamış e-posta var", "s.r.mailFromMatch": "gönderenler (ör. ana@example.com|@example.org|Ana)"}},
  "de": {"strings": {"s.r.sn.c.mail-from": "ungelesene E-Mails von einem Absender vorhanden sind", "s.r.mailFromMatch": "Absender (z. B. ana@example.com|@example.org|Ana)"}},
  "fr": {"strings": {"s.r.sn.c.mail-from": "il y a des courriels non lus d'un expéditeur", "s.r.mailFromMatch": "expéditeurs (ex. ana@example.com|@example.org|Ana)"}},
  "es": {"strings": {"s.r.sn.c.mail-from": "hay correo sin leer de un remitente", "s.r.mailFromMatch": "remitentes (p. ej. ana@example.com|@example.org|Ana)"}},
  "it": {"strings": {"s.r.sn.c.mail-from": "ci sono email non lette di un mittente", "s.r.mailFromMatch": "mittenti (es. ana@example.com|@example.org|Ana)"}},
  "pt": {"strings": {"s.r.sn.c.mail-from": "há e-mails não lidos de um remetente", "s.r.mailFromMatch": "remetentes (ex.: ana@example.com|@example.org|Ana)"}},
  "pt-BR": {"strings": {"s.r.sn.c.mail-from": "há e-mails não lidos de um remetente", "s.r.mailFromMatch": "remetentes (ex.: ana@example.com|@example.org|Ana)"}},
  "ro": {"strings": {"s.r.sn.c.mail-from": "există e-mailuri necitite de la un expeditor", "s.r.mailFromMatch": "expeditori (ex. ana@example.com|@example.org|Ana)"}},
  "nl": {"strings": {"s.r.sn.c.mail-from": "er is ongelezen e-mail van een afzender", "s.r.mailFromMatch": "afzenders (bijv. ana@example.com|@example.org|Ana)"}},
  "pl": {"strings": {"s.r.sn.c.mail-from": "są nieprzeczytane wiadomości od nadawcy", "s.r.mailFromMatch": "nadawcy (np. ana@example.com|@example.org|Ana)"}},
  "ru": {"strings": {"s.r.sn.c.mail-from": "есть непрочитанная почта от отправителя", "s.r.mailFromMatch": "отправители (напр. ana@example.com|@example.org|Ana)"}},
  "el": {"strings": {"s.r.sn.c.mail-from": "υπάρχει μη αναγνωσμένη αλληλογραφία από αποστολέα", "s.r.mailFromMatch": "αποστολείς (π.χ. ana@example.com|@example.org|Ana)"}},
  "vi": {"strings": {"s.r.sn.c.mail-from": "có thư chưa đọc từ một người gửi", "s.r.mailFromMatch": "người gửi (vd. ana@example.com|@example.org|Ana)"}},
  "zh": {"strings": {"s.r.sn.c.mail-from": "有来自某发件人的未读邮件", "s.r.mailFromMatch": "发件人（如 ana@example.com|@example.org|Ana）"}},
  "zh-Hant": {"strings": {"s.r.sn.c.mail-from": "有來自某寄件者的未讀郵件", "s.r.mailFromMatch": "寄件者（如 ana@example.com|@example.org|Ana）"}},
  "ja": {"strings": {"s.r.sn.c.mail-from": "特定の差出人からの未読メールがある", "s.r.mailFromMatch": "差出人（例: ana@example.com|@example.org|Ana）"}},
  "ko": {"strings": {"s.r.sn.c.mail-from": "특정 발신자의 읽지 않은 메일이 있는", "s.r.mailFromMatch": "발신자(예: ana@example.com|@example.org|Ana)"}},
  "id": {"strings": {"s.r.sn.c.mail-from": "ada email yang belum dibaca dari seorang pengirim", "s.r.mailFromMatch": "pengirim (mis. ana@example.com|@example.org|Ana)"}},
  "th": {"strings": {"s.r.sn.c.mail-from": "มีอีเมลที่ยังไม่ได้อ่านจากผู้ส่ง", "s.r.mailFromMatch": "ผู้ส่ง (เช่น ana@example.com|@example.org|Ana)"}},
  "uk": {"strings": {"s.r.sn.c.mail-from": "є непрочитана пошта від відправника", "s.r.mailFromMatch": "відправники (напр. ana@example.com|@example.org|Ana)"}},
  "hi": {"strings": {"s.r.sn.c.mail-from": "किसी प्रेषक का अपठित मेल है", "s.r.mailFromMatch": "प्रेषक (जैसे ana@example.com|@example.org|Ana)"}},
  "ar": {"strings": {"s.r.sn.c.mail-from": "توجد رسائل بريد غير مقروءة من مرسِل", "s.r.mailFromMatch": "المرسلون (مثل ana@example.com|@example.org|Ana)"}},
  "fa": {"strings": {"s.r.sn.c.mail-from": "نامه خوانده‌نشده از یک فرستنده وجود دارد", "s.r.mailFromMatch": "فرستنده‌ها (مانند ana@example.com|@example.org|Ana)"}},
  "cs": {"strings": {"s.r.sn.c.mail-from": "máte nepřečtenou poštu od odesílatele", "s.r.mailFromMatch": "odesílatelé (např. ana@example.com|@example.org|Ana)"}}
}));
