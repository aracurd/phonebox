'use strict';
// Strings for the fit and position options of a page's photo background (Settings › Pages, #815).
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.js.photoBgFit": "Fit",
      "s.js.photoBgFitCover": "Fill the page (crop)",
      "s.js.photoBgFitContain": "Show the whole photo",
      "s.js.photoBgPosition": "Position",
      "s.js.photoBgPosTop": "Top",
      "s.js.photoBgPosCenter": "Center",
      "s.js.photoBgPosBottom": "Bottom"
    }
  },
  "tr": {
    "strings": {
      "s.js.photoBgFit": "Sığdırma",
      "s.js.photoBgFitCover": "Sayfayı doldur (kırp)",
      "s.js.photoBgFitContain": "Tüm fotoğrafı göster",
      "s.js.photoBgPosition": "Konum",
      "s.js.photoBgPosTop": "Üst",
      "s.js.photoBgPosCenter": "Orta",
      "s.js.photoBgPosBottom": "Alt"
    }
  },
  "de": {
    "strings": {
      "s.js.photoBgFit": "Einpassen",
      "s.js.photoBgFitCover": "Seite füllen (zuschneiden)",
      "s.js.photoBgFitContain": "Ganzes Foto zeigen",
      "s.js.photoBgPosition": "Position",
      "s.js.photoBgPosTop": "Oben",
      "s.js.photoBgPosCenter": "Mitte",
      "s.js.photoBgPosBottom": "Unten"
    }
  },
  "fr": {
    "strings": {
      "s.js.photoBgFit": "Ajustement",
      "s.js.photoBgFitCover": "Remplir la page (rogner)",
      "s.js.photoBgFitContain": "Afficher toute la photo",
      "s.js.photoBgPosition": "Position",
      "s.js.photoBgPosTop": "Haut",
      "s.js.photoBgPosCenter": "Centre",
      "s.js.photoBgPosBottom": "Bas"
    }
  },
  "es": {
    "strings": {
      "s.js.photoBgFit": "Ajuste",
      "s.js.photoBgFitCover": "Llenar la página (recortar)",
      "s.js.photoBgFitContain": "Mostrar la foto completa",
      "s.js.photoBgPosition": "Posición",
      "s.js.photoBgPosTop": "Arriba",
      "s.js.photoBgPosCenter": "Centro",
      "s.js.photoBgPosBottom": "Abajo"
    }
  },
  "it": {
    "strings": {
      "s.js.photoBgFit": "Adattamento",
      "s.js.photoBgFitCover": "Riempi la pagina (ritaglia)",
      "s.js.photoBgFitContain": "Mostra l'intera foto",
      "s.js.photoBgPosition": "Posizione",
      "s.js.photoBgPosTop": "Alto",
      "s.js.photoBgPosCenter": "Centro",
      "s.js.photoBgPosBottom": "Basso"
    }
  },
  "pt": {
    "strings": {
      "s.js.photoBgFit": "Ajuste",
      "s.js.photoBgFitCover": "Preencher a página (cortar)",
      "s.js.photoBgFitContain": "Mostrar a foto inteira",
      "s.js.photoBgPosition": "Posição",
      "s.js.photoBgPosTop": "Topo",
      "s.js.photoBgPosCenter": "Centro",
      "s.js.photoBgPosBottom": "Base"
    }
  },
  "pt-BR": {
    "strings": {
      "s.js.photoBgFit": "Ajuste",
      "s.js.photoBgFitCover": "Preencher a página (cortar)",
      "s.js.photoBgFitContain": "Mostrar a foto inteira",
      "s.js.photoBgPosition": "Posição",
      "s.js.photoBgPosTop": "Topo",
      "s.js.photoBgPosCenter": "Centro",
      "s.js.photoBgPosBottom": "Base"
    }
  },
  "ro": {
    "strings": {
      "s.js.photoBgFit": "Potrivire",
      "s.js.photoBgFitCover": "Umple pagina (decupează)",
      "s.js.photoBgFitContain": "Arată toată fotografia",
      "s.js.photoBgPosition": "Poziție",
      "s.js.photoBgPosTop": "Sus",
      "s.js.photoBgPosCenter": "Centru",
      "s.js.photoBgPosBottom": "Jos"
    }
  },
  "nl": {
    "strings": {
      "s.js.photoBgFit": "Passend maken",
      "s.js.photoBgFitCover": "Pagina vullen (bijsnijden)",
      "s.js.photoBgFitContain": "Hele foto tonen",
      "s.js.photoBgPosition": "Positie",
      "s.js.photoBgPosTop": "Boven",
      "s.js.photoBgPosCenter": "Midden",
      "s.js.photoBgPosBottom": "Onder"
    }
  },
  "pl": {
    "strings": {
      "s.js.photoBgFit": "Dopasowanie",
      "s.js.photoBgFitCover": "Wypełnij stronę (przytnij)",
      "s.js.photoBgFitContain": "Pokaż całe zdjęcie",
      "s.js.photoBgPosition": "Położenie",
      "s.js.photoBgPosTop": "Góra",
      "s.js.photoBgPosCenter": "Środek",
      "s.js.photoBgPosBottom": "Dół"
    }
  },
  "ru": {
    "strings": {
      "s.js.photoBgFit": "Масштаб",
      "s.js.photoBgFitCover": "Заполнить страницу (обрезка)",
      "s.js.photoBgFitContain": "Показать фото целиком",
      "s.js.photoBgPosition": "Позиция",
      "s.js.photoBgPosTop": "Сверху",
      "s.js.photoBgPosCenter": "По центру",
      "s.js.photoBgPosBottom": "Снизу"
    }
  },
  "el": {
    "strings": {
      "s.js.photoBgFit": "Προσαρμογή",
      "s.js.photoBgFitCover": "Να γεμίζει τη σελίδα (με περικοπή)",
      "s.js.photoBgFitContain": "Εμφάνιση ολόκληρης της φωτογραφίας",
      "s.js.photoBgPosition": "Θέση",
      "s.js.photoBgPosTop": "Επάνω",
      "s.js.photoBgPosCenter": "Κέντρο",
      "s.js.photoBgPosBottom": "Κάτω"
    }
  },
  "vi": {
    "strings": {
      "s.js.photoBgFit": "Vừa khung",
      "s.js.photoBgFitCover": "Lấp đầy trang (cắt bớt)",
      "s.js.photoBgFitContain": "Hiện toàn bộ ảnh",
      "s.js.photoBgPosition": "Vị trí",
      "s.js.photoBgPosTop": "Trên",
      "s.js.photoBgPosCenter": "Giữa",
      "s.js.photoBgPosBottom": "Dưới"
    }
  },
  "zh": {
    "strings": {
      "s.js.photoBgFit": "缩放方式",
      "s.js.photoBgFitCover": "铺满页面（裁剪）",
      "s.js.photoBgFitContain": "显示完整照片",
      "s.js.photoBgPosition": "位置",
      "s.js.photoBgPosTop": "顶部",
      "s.js.photoBgPosCenter": "居中",
      "s.js.photoBgPosBottom": "底部"
    }
  },
  "ja": {
    "strings": {
      "s.js.photoBgFit": "フィット",
      "s.js.photoBgFitCover": "ページ全体に合わせる（切り抜き）",
      "s.js.photoBgFitContain": "写真全体を表示",
      "s.js.photoBgPosition": "位置",
      "s.js.photoBgPosTop": "上",
      "s.js.photoBgPosCenter": "中央",
      "s.js.photoBgPosBottom": "下"
    }
  },
  "ko": {
    "strings": {
      "s.js.photoBgFit": "맞춤",
      "s.js.photoBgFitCover": "페이지 채우기 (자르기)",
      "s.js.photoBgFitContain": "전체 사진 표시",
      "s.js.photoBgPosition": "위치",
      "s.js.photoBgPosTop": "위",
      "s.js.photoBgPosCenter": "가운데",
      "s.js.photoBgPosBottom": "아래"
    }
  },
  "id": {
    "strings": {
      "s.js.photoBgFit": "Penyesuaian",
      "s.js.photoBgFitCover": "Penuhi halaman (potong)",
      "s.js.photoBgFitContain": "Tampilkan seluruh foto",
      "s.js.photoBgPosition": "Posisi",
      "s.js.photoBgPosTop": "Atas",
      "s.js.photoBgPosCenter": "Tengah",
      "s.js.photoBgPosBottom": "Bawah"
    }
  },
  "th": {
    "strings": {
      "s.js.photoBgFit": "การปรับขนาด",
      "s.js.photoBgFitCover": "เต็มหน้า (ครอบตัด)",
      "s.js.photoBgFitContain": "แสดงทั้งภาพ",
      "s.js.photoBgPosition": "ตำแหน่ง",
      "s.js.photoBgPosTop": "ด้านบน",
      "s.js.photoBgPosCenter": "กึ่งกลาง",
      "s.js.photoBgPosBottom": "ด้านล่าง"
    }
  },
  "uk": {
    "strings": {
      "s.js.photoBgFit": "Масштаб",
      "s.js.photoBgFitCover": "Заповнити сторінку (обрізати)",
      "s.js.photoBgFitContain": "Показати все фото",
      "s.js.photoBgPosition": "Позиція",
      "s.js.photoBgPosTop": "Зверху",
      "s.js.photoBgPosCenter": "По центру",
      "s.js.photoBgPosBottom": "Знизу"
    }
  },
  "hi": {
    "strings": {
      "s.js.photoBgFit": "फ़िट",
      "s.js.photoBgFitCover": "पेज भरें (क्रॉप करें)",
      "s.js.photoBgFitContain": "पूरी फ़ोटो दिखाएँ",
      "s.js.photoBgPosition": "स्थिति",
      "s.js.photoBgPosTop": "ऊपर",
      "s.js.photoBgPosCenter": "बीच में",
      "s.js.photoBgPosBottom": "नीचे"
    }
  },
  "cs": {
    "strings": {
      "s.js.photoBgFit": "Přizpůsobení",
      "s.js.photoBgFitCover": "Vyplnit stránku (oříznout)",
      "s.js.photoBgFitContain": "Zobrazit celou fotku",
      "s.js.photoBgPosition": "Poloha",
      "s.js.photoBgPosTop": "Nahoře",
      "s.js.photoBgPosCenter": "Uprostřed",
      "s.js.photoBgPosBottom": "Dole"
    }
  },
  "ar": {
    "strings": {
      "s.js.photoBgFit": "الملاءمة",
      "s.js.photoBgFitCover": "ملء الصفحة (قص)",
      "s.js.photoBgFitContain": "عرض الصورة كاملة",
      "s.js.photoBgPosition": "الموضع",
      "s.js.photoBgPosTop": "أعلى",
      "s.js.photoBgPosCenter": "وسط",
      "s.js.photoBgPosBottom": "أسفل"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.js.photoBgFit": "縮放方式",
      "s.js.photoBgFitCover": "填滿頁面（裁切）",
      "s.js.photoBgFitContain": "顯示完整照片",
      "s.js.photoBgPosition": "位置",
      "s.js.photoBgPosTop": "頂部",
      "s.js.photoBgPosCenter": "置中",
      "s.js.photoBgPosBottom": "底部"
    }
  },
  "fa": {
    "strings": {
      "s.js.photoBgFit": "اندازه‌بندی",
      "s.js.photoBgFitCover": "پر کردن صفحه (برش)",
      "s.js.photoBgFitContain": "نمایش کل عکس",
      "s.js.photoBgPosition": "موقعیت",
      "s.js.photoBgPosTop": "بالا",
      "s.js.photoBgPosCenter": "وسط",
      "s.js.photoBgPosBottom": "پایین"
    }
  }
}));
