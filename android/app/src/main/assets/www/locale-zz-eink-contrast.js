'use strict';
// PhoneBox interface translations for E-ink's High contrast choice (#2273).
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "tr": {"strings": {"s.display.eInkContrast": "Yüksek kontrast (Beyaz tema)"}},
  "de": {"strings": {"s.display.eInkContrast": "Hoher Kontrast (Design „Weiß“)"}},
  "fr": {"strings": {"s.display.eInkContrast": "Contraste élevé (thème Blanc)"}},
  "es": {"strings": {"s.display.eInkContrast": "Alto contraste (tema Blanco)"}},
  "it": {"strings": {"s.display.eInkContrast": "Contrasto elevato (tema Bianco)"}},
  "pt": {"strings": {"s.display.eInkContrast": "Alto contraste (tema Branco)"}},
  "pt-BR": {"strings": {"s.display.eInkContrast": "Alto contraste (tema Branco)"}},
  "ro": {"strings": {"s.display.eInkContrast": "Contrast ridicat (tema Alb)"}},
  "nl": {"strings": {"s.display.eInkContrast": "Hoog contrast (thema Wit)"}},
  "pl": {"strings": {"s.display.eInkContrast": "Wysoki kontrast (motyw Biały)"}},
  "ru": {"strings": {"s.display.eInkContrast": "Высокая контрастность (тема «Белая»)"}},
  "el": {"strings": {"s.display.eInkContrast": "Υψηλή αντίθεση (θέμα Λευκό)"}},
  "vi": {"strings": {"s.display.eInkContrast": "Độ tương phản cao (chủ đề Trắng)"}},
  "zh": {"strings": {"s.display.eInkContrast": "高对比度（白色主题）"}},
  "ja": {"strings": {"s.display.eInkContrast": "高コントラスト（白テーマ）"}},
  "ko": {"strings": {"s.display.eInkContrast": "고대비(흰색 테마)"}},
  "id": {"strings": {"s.display.eInkContrast": "Kontras tinggi (tema Putih)"}},
  "th": {"strings": {"s.display.eInkContrast": "คอนทราสต์สูง (ชุดตกแต่งสีขาว)"}},
  "uk": {"strings": {"s.display.eInkContrast": "Висока контрастність (тема «Біла»)"}},
  "hi": {"strings": {"s.display.eInkContrast": "उच्च कंट्रास्ट (सफ़ेद प्रसंग)"}},
  "cs": {"strings": {"s.display.eInkContrast": "Vysoký kontrast (téma Bílý)"}},
  "ar": {"strings": {"s.display.eInkContrast": "تباين عالٍ (المظهر الأبيض)"}},
  "fa": {"strings": {"s.display.eInkContrast": "کنتراست بالا (پوستهٔ سفید)"}},
  "zh-Hant": {"strings": {"s.display.eInkContrast": "高對比（白色主題）"}}
}));
