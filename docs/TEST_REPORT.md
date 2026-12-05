# DecoyGuard — Sinov va tajriba hisoboti

## 1. Muhit va versiyalar
- **OS:** Windows (x64)
- **.NET SDK:** `10.0.404`
- **PostgreSQL:** `18.7` (`127.0.0.1:5432`)

## 2. Avtomatik va himoya ketma-ketligi tekshiruvlari

| Tekshiruv | Natija | Izoh |
|---|---|---|
| `.\scripts\Initialize-Database.ps1` | O‘tdi | `001_schema.sql`, `002_roles_and_permissions.sql`, `003_indexes.sql`, `app_runtime` va demo ma’lumotlar kiritildi. |
| `dotnet build DecoyGuard.sln --no-restore` | O‘tdi | 0 ta xato; NuGet zaifliklar indeksiga ulanish cheklangani uchun bitta `NU1900` ogohlantirishi chiqdi. |
| `DecoyGuard.UnitTests` | 18 / 18 o‘tdi | `DocumentAccessPolicyTests`, baseline qayta yuklanishi, baseline yo‘lidan tashqariga chiqishni rad etish va Security 4663 `ReadData` parseri. |
| `DecoyGuard.IntegrationTests` | 3 / 3 o‘tdi | `decoyguard_test` PostgreSQL 18 bazasida migratsiya, demo parol rotatsiyasi, honeytoken tranzaksiyasi, dedup va monitor kaliti bilan API murojaati tekshirildi. Baza sozlanmasa PostgreSQL sinovi `Skipped` deb ko‘rsatiladi; kalitga oid 2 ta test ishlaydi. |
| Sessiyasiz murojaat (`GET /api/documents`) | `401 Unauthorized` | Mazmun qaytmadi. |
| Xodim oddiy hujjatni ochishi (`xodim`) | `200 OK` | Mazmun qaytdi, honeytoken signali chiqmadi. |
| Xodim honeytokenga urinishi (`xodim`) | `403 Forbidden` | Mazmun qaytmadi, audit va `Critical` signal bitta tranzaksiyada yozildi. |
| Auditor honeytokenni ochishi (`auditor`) | `200 OK` | Ruxsatli tekshiruv auditga yozildi. |
| Operator signalni ko‘rilgan qilishi (`operator`) | `Acknowledged` | Yangi signal ko‘rilgan holatga o‘tkazildi. |
| `.\scripts\Publish-Windows.ps1` | O‘tdi | API, Desktop, MonitorService self-contained `win-x64` paketlari va `DecoyGuard-Setup-x64.exe` yig‘ildi. Paket ichida `.env` yo‘q. |
| MonitorService `--prepare` | O‘tdi | Bo‘sh ishchi papkada ikkita tuzoq fayl va baseline yaratildi. |
| Windows xizmatini o‘rnatish, himoyalangan baseline va haqiqiy Security 4663 hodisasi | Tekshirilmadi | Muhit faqat loyiha papkasiga yozish huquqini beradi; administrator o‘rnatishi va audit siyosatini yoqishi kerak. Symlink yo‘llarni rad etish ham shu muhitda amalda sinalmadi. |

## 3. Tajriba natijalari (A va B variantlar, 10 martadan)

O‘lchovlar real `DecoyFileWatcherService` + `FileSystemWatcher` + SHA-256 + mahalliy API zanjirida `Run-Experiment.ps1` orqali bajarildi:

| Variant | Qamrov | Aniqlangan | Yolg‘on signal (nazorat) | Birinchi signalgacha oddiy fayllar | Median kechikish | Maksimal kechikish |
|---|---|---|---|---|---|---|
| **A variant** | 1 ta papka, 10 ta sinov | **10 / 10 (100%)** | **0** | **0** | **157.98 ms** | **199.37 ms** |
| **B variant** | 3 ta papka, 10 ta sinov | **10 / 10 (100%)** | **0** | **0** | **157.47 ms** | **188.23 ms** |

**Xulosa:** Ikkala variantda ham median kechikish **~0.16 soniya** bo‘lib, `plan.md` da belgilangan **1 soniyagacha (1000 ms)** bo‘lgan maqsaddan ancha tez natija qayd etildi.
