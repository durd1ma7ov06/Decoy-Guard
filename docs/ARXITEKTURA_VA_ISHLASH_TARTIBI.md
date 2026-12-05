# DecoyGuard — Ishlash tartibi va loyiha tuzilmasi

## 1. Tizim nima qiladi?

**DecoyGuard** — Windows operatsion tizimi uchun ishlab chiqilgan, ikkita mustaqil himoya modulini bitta markaziy audit jurnali va grafik interfeysda birlashtiruvchi xavfsizlik tizimi:

1. **Tovlamachi dasturlarni (ransomware) tuzoq fayllar orqali erta aniqlash (`FileDecoys`):**
   - Kuzatuv papkasining alifbo boshiga (`!_00_Moliya_Parollar_Tuzoq.txt`, `!_01_Mijozlar_Hisoboti_Tuzoq.csv`) va oxiriga (`zzz_Maxfiy_Zaxira_Tuzoq.txt`) maxsus sintetik tuzoq fayllar joylashtiriladi.
   - Bu fayllar **o‘qilganda, tahrirlanganda, atomik almashtirilganda, qayta nomlanganda, ko‘chirilganda yoki o‘chirilganda** tizim real vaqtda hodisani ushlaydi va signal chiqaradi.
2. **Axborot tizimlarida soxta maxfiy yozuvlar (honeytoken) orqali ruxsatsiz kirishni aniqlash (`Honeytokens`):**
   - PostgreSQL 18 bazasida haqiqiyga o‘xshash soxta maxfiy hujjat (`Ichki audit hisoboti — 2026`, `is_honeytoken = true`) va soxta login hisoblari (`admin_backup`, `finance_root`) saqlanadi.
   - Ruxsatsiz foydalanuvchi (`Xodim`) honeytokenga murojaat qilsa, kirish bloklanadi (`403`) va bitta PostgreSQL tranzaksiyasida audit hamda `Critical` ogohlantirish yoziladi.
3. **Real vaqtda tizim resurslari nazorati:**
   - Windows `kernel32.dll` (`GlobalMemoryStatusEx`, `GetSystemTimes`) va `DriveInfo` orqali **RAM, CPU va Disk** holati hamda har 2 soniyalik o‘zgarishlar kuzatiladi.

---

## 2. Tizim arxitekturasi va ishlash oqimi

```mermaid
flowchart LR
    U[DecoyGuard Desktop WPF] -->|REST API + Bearer| A[DecoyGuard.Api 127.0.0.1:5077]
    S[DecoyGuardMonitor SYSTEM xizmati] -->|X-Monitor-Key + Navbat| A
    W[FileSystemWatcher + Security 4663] --> S
    A -->|Npgsql Tranzaksiya| P[(PostgreSQL 18)]
    P --> J[audit_events + alerts]
    J --> U
```

### 2.1. Tuzoq fayllar moduli qanday ishlaydi?
1. **Ikki darajali kuzatuv:**
   - **Windows xizmati (`DecoyGuardMonitor`):** `SYSTEM` huquqida doimiy ishlaydi — hattoki WPF oynasi yopiq bo‘lganda ham fayllarni kuzatadi va `C:\ProgramData\DecoyGuard\state\baseline.json` dagi himoyalangan xeshlar bilan solishtiradi.
   - **`FileSystemWatcher` + `Channel<RawWatchEvent>`:** Callback ichida og‘ir amal bajarilmaydi (`64 KB` bufer); hodisalar fon oqimiga uzatiladi.
   - **Windows Security `4663` (`SecurityReadAuditMonitor`):** Tuzoq faylga o‘qish uchun murojaat qilinganda (`ReadAccess`) Windows Security jurnalidan ushlanadi.
2. **Kriptografik va statistik tahlil (`FileHasher`):**
   - Har bir o‘zgarishda bir o‘tishda **SHA-256** xeshi va **Shannon entropiyasi (`0.0 – 8.0` bit/bayt)** hisoblanadi.
   - Agar entropiya **`≥ 7.2`** bo‘lsa (shifrlangan baytlar) yoki fayl `.locked`, `.enc`, `.crypt` kabi ransomware kengaytmasiga o‘zgartirilsa, signal darajasi avtomatik **`Critical`** ga ko‘tariladi.
   - 5 soniyada 2 va undan ortiq tuzoq hodisasi yuz bersa, ommaviy hujum (`Burst`) sifatida belgilanadi.
3. **Oflayn chidamlilik (`PendingEventQueue`):**
   - Agar API vaqtincha o‘chiq bo‘lsa, hodisalar diskdagi navbatda saqlanadi va API tiklanganda `source_event_id` bo‘yicha takrorlanmasdan yetkaziladi.

### 2.2. Honeytoken moduli qanday ishlaydi?
1. **Katalog va ruxsat siyosati (`DocumentAccessPolicy`):**
   - `GET /api/documents` faqat sarlavha va umumiy tasnifni qaytaradi (`body` va `is_honeytoken` maydonlari oshkor qilinmaydi).
   - `POST /api/documents/{id}/open` chaqirilganda server foydalanuvchi rolini tekshiradi:
     - **`Xodim` (`Employee`)** oddiy hujjatni ochadi (`200 OK`), honeytokenni ochishga urinsa **rad etiladi (`403`)** va umumiy xabar oladi.
     - **`Admin / Operator` (`Operator` / `Auditor`)** honeytokenni ruxsatli tekshiruv sifatida ochishi (`200 OK`) va barcha signallarni boshqarishi mumkin.
2. **Yagona PostgreSQL tranzaksiyasi (`PostgresDocumentRepository`):**
   - Hujjatga murojaat auditi (`audit_events`) va `Critical` signal (`alerts`) **bitta DB tranzaksiyasida** yoziladi. Agar audit yozilmasa, hujjat mazmuni chiqarilmaydi.
3. **Soxta login tuzog‘i (`AuthService`):**
   - `admin_backup` yoki `finance_root` hisoblariga kirishga urinish har doim rad etiladi va `HoneytokenAccountLoginAttempt` (`Critical`) sifatida qayd etiladi.

### 2.3. Ma’lumotlar bazasi xavfsizligi (PostgreSQL 18)
- `decoyguard_owner` — migratsiya va sxema egasi.
- `app_runtime` — ilova ishlaydigan cheklangan rol: `audit_events` jadvaliga faqat `SELECT` va `INSERT` huquqiga ega (`UPDATE` va `DELETE` taqiqlangan).
- Barcha vaqtlar bazada `UTC` (`TIMESTAMPTZ`), interfeysda esa Windows lokal vaqt zonasida ko‘rsatiladi.

---

## 3. Loyiha tuzilmasi (`DecoyGuard/`)

```text
DecoyGuard/
├── DecoyGuard.sln                        # .NET 10 solution
├── global.json                           # .NET 10 SDK versiyasi
├── compose.yaml                          # PostgreSQL 18 Docker konfiguratsiyasi
├── .env.example                          # Muhit o'zgaruvchilari namunasi
├── db/
│   └── migrations/
│       ├── 001_schema.sql                # Jadvallar (app_users, documents, audit_events, alerts...)
│       ├── 002_roles_and_permissions.sql # app_runtime cheklangan roli huquqlari
│       └── 003_indexes.sql               # Sahifalash va qidiruv indekslari
├── src/
│   ├── DecoyGuard.Domain/                # Sof domen modellari va ruxsat qoidalari
│   │   ├── Audit/
│   │   ├── FileDecoys/
│   │   └── Honeytokens/
│   ├── DecoyGuard.Application/           # Biznes mantiq (Auth, Audit, FileDecoys, Honeytokens)
│   ├── DecoyGuard.Infrastructure/        # Npgsql, tranzaksiyalar, migratsiyalar, DemoDataSeeder
│   ├── DecoyGuard.Api/                   # ASP.NET Core Minimal API (127.0.0.1:5077)
│   │   └── Endpoints/                    # Health, Session, Document, FileDecoy, Audit
│   ├── DecoyGuard.WindowsMonitor/        # FileSystemWatcher, SHA-256 + Entropiya, Security 4663, Navbat
│   ├── DecoyGuard.MonitorService/        # Windows SYSTEM Background Worker Service
│   └── DecoyGuard.Desktop/               # O'zbekcha WPF MVVM desktop ilovasi
│       ├── Assets/DecoyGuard.ico         # Ilova va installer belgisi
│       ├── Services/                     # ApiClient, EmbeddedApiLauncher, CsvExporter, SystemTelemetry, ExperimentRunner
│       └── ViewModels/                   # MainViewModel, AsyncRelayCommand
├── tests/
│   ├── DecoyGuard.UnitTests/             # Domen, SHA-256, entropiya, navbat va watcher testlari (19 ta)
│   └── DecoyGuard.IntegrationTests/      # Haqiqiy PostgreSQL 18 migratsiya va tranzaksiya testlari (3 ta)
├── scripts/
│   ├── Initialize-Database.ps1           # Bazani yaratish, migratsiya va demo seed
│   ├── Start-Development.ps1             # API + Desktop ishga tushirish
│   ├── Install-MonitorService.ps1        # SYSTEM xizmati va Windows 4663 auditini yoqish
│   ├── Uninstall-MonitorService.ps1      # Xizmatni o'chirish
│   ├── Reset-Demo.ps1                    # Demo papka va navbatni tozalash
│   ├── Run-Experiment.ps1                # A va B variantli 10 martalik kechikish o'lchovi
│   ├── Publish-Windows.ps1               # Self-contained win-x64 + Inno Setup installer
│   └── DecoyGuard.iss                    # Windows o'rnatuvchi (DecoyGuard-Setup-x64.exe) skripti
└── docs/
    ├── ARXITEKTURA_VA_ISHLASH_TARTIBI.md # Ushbu hujjat
    ├── WINDOWS_SETUP.md                  # Windows sozlash va pgAudit profili
    ├── DEMO.md                           # Demo va himoya ketma-ketligi
    ├── GITHUB_REFERENCES.md              # GitHub namunalari bilan taqqoslash
    └── TEST_REPORT.md                    # Test va A/B tajriba natijalari
```

---

## 4. Qisqa ishga tushirish va tekshirish

```powershell
# 1. Bazani tayyorlash
.\scripts\Initialize-Database.ps1

# 2. Build va testlar
dotnet test DecoyGuard.sln

# 3. Windows o'rnatuvchini yig'ish (DecoyGuard-Setup-x64.exe)
.\scripts\Publish-Windows.ps1

# 4. Administrator PowerShell'da fon xizmatini yoqish (ixtiyoriy, o'rnatilgandan keyin)
.\scripts\Install-MonitorService.ps1 -PackageRoot "C:\Program Files\DecoyGuard"
```
