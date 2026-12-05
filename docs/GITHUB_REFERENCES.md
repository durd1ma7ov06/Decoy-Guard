# GitHub loyihalaridan olingan dizayn qarorlari

DecoyGuard Windows uchun lokal demo va kuzatuv tizimi. Quyidagi ochiq loyihalar arxitektura va xavfsizlik qarorlarini solishtirish uchun ko‘rib chiqildi; ularning kodi DecoyGuard’ga ko‘chirilmadi.

| Manba | Foydali yondashuv | DecoyGuard qarori |
|---|---|---|
| [SpyScan](https://github.com/NAJEMWEHBE/spyscan) | Ishonchli baseline bir marta olinadi, keyingi skanlar shu holatga solishtiriladi. Faylni faqat o‘qish odatda xeshni o‘zgartirmaydi. | Demo baseline bir marta yaratiladi; o‘qish uchun Windows Security 4663 va `ReadData` SACL ishlatiladi. |
| [HORUS](https://github.com/coldman07/HORUS) | Fayl xabarnomalari yo‘qolishi, jarayonni aniqlash cheklovi va monitoring sog‘lig‘i ochiq ko‘rsatiladi. | Qayta skan va xato hodisalari saqlanadi; o‘rnatiladigan Windows xizmati WPF dan mustaqil ishlaydi. |
| [OpenCanary](https://github.com/thinkst/opencanary) | Aldov signallari audit va ogohlantirish manbalariga ajratiladi; uzoq ishlaydigan daemon qo‘llanadi. | Audit va signal tranzaksiyasi saqlanadi; alohida Windows xizmati qo‘shildi. |
| [Canarytokens](https://github.com/thinkst/canarytokens) | Tokenlar bo‘yicha aniq signal va testlar; har bir token turi uchun hodisa modeli. | Honeytoken hujjatga murojaat alohida hodisa sifatida yoziladi. Boshqa token turlarini qo‘shishdan oldin ularning signal va test shartlari aniqlanadi. |

## Hozirgi qamrov chegarasi

- `FileSystemWatcher` fayl o‘zgarishi, qayta nomlash va o‘chirishni ko‘radi. Windows xizmati o‘rnatilib, audit sozlangach, Security 4663 faqat o‘qish va jarayon nomini qayd qiladi.
- Xizmat o‘rnatilmagan bo‘lsa, WPF ichidagi eski kuzatuv ishlaydi va faqat o‘qishni ko‘rmaydi.
- Baseline lokal foydalanuvchi profilida saqlanadi. Shu profilga yozish huquqi bor hujumchiga qarshi yaxlitlik kafolati uchun himoyalangan saqlash yoki serverda tasdiqlangan baseline kerak.

## Keyingi bosqichlar

1. Baseline va navbatni foydalanuvchi profilidan himoyalangan xizmat holatiga ko‘chirish.
2. Watcher xatosi, navbat o‘sishi va oxirgi muvaffaqiyatli yetkazilgan hodisani health holatiga chiqarish.
3. Windows Security jurnalidan qayta ishga tushish oralig‘idagi hodisalarni bookmark bilan tiklash.
