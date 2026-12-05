# Windows ishga tushirish va sozlash yo‘riqnomasi

## 1. Talablar
- Windows 10 / 11 (x64)
- .NET 10 SDK (`10.0.100` yoki yuqori)
- PostgreSQL 18.x (lokal o‘rnatma yoki Docker Desktop)
- PowerShell 5.1+

## 2. Konfiguratsiya
1. `.env.example` faylini `.env` nomi bilan nusxalang.
2. `POSTGRES_PASSWORD`, `DECOYGUARD_RUNTIME_PASSWORD`, `DECOYGUARD_MONITOR_KEY` va uchta `DECOYGUARD_DEMO_*_PASSWORD` qiymatini o‘rnating.
3. API standart holatda `http://127.0.0.1:5077` manzilida ishlaydi.

## 3. Baza va migratsiyalar
```powershell
docker compose up -d postgres
.\scripts\Initialize-Database.ps1
```

## 4. Paketlash (`win-x64`)
```powershell
.\scripts\Publish-Windows.ps1
```
Natija `publish\win-x64\Api`, `Desktop`, `MonitorService` va `publish\installer\DecoyGuard-Setup-x64.exe` manzillarida hosil bo‘ladi.
`.env` paketga qo‘shilmaydi. Installer administrator huquqida `Program Files\DecoyGuard` papkasiga o‘rnatadi. Xizmatni yoqmaguncha Desktop uchun `.env` faylini `%LOCALAPPDATA%\DecoyGuard\.env` manziliga alohida joylashtiring.

## 5. Uzluksiz Windows xizmati va faqat o‘qishni aniqlash

Installer o‘rnatilgach, administrator PowerShell oynasida:

```powershell
& "C:\Program Files\DecoyGuard\scripts\Install-MonitorService.ps1" -EnvFile "C:\Users\<foydalanuvchi>\Desktop\Xavfsizlik\DecoyGuard\.env"
Get-Service DecoyGuardMonitor
```

Skript xizmat konfiguratsiyasini faqat SYSTEM va Administrators o‘qiydigan `%ProgramData%\DecoyGuard\service.env` fayliga ko‘chiradi. Baseline xeshlarning himoyalangan nusxasi `%ProgramData%\DecoyGuard\state\baseline.json` manziliga yoziladi; xizmat qayta ishga tushganda aynan shu nusxani o‘qiydi. Skript `Audit File System` muvaffaqiyat siyosatini yoqadi, har bir tuzoq faylga `ReadData` SACL qo‘shadi va avtomatik boshlanadigan xizmatni o‘rnatadi. Windows Security **4663** hodisasi bo‘yicha aynan tuzoq faylning o‘qilishi va jarayon nomi auditga yoziladi. Xizmat jurnali `%ProgramData%\DecoyGuard\logs\monitor-service.log` faylida saqlanadi. Desktop yopilganda xizmat kuzatuvni davom ettiradi.

Xizmatni o‘rnatish uchun administrator huquqi zarur. Windows audit siyosati boshqa dasturlar uchun ham tizim darajasida amal qiladi; skript uni o‘chirmaydi. Kompyuter siyosati auditni qayta o‘chirsa yoki Security jurnali to‘lib qolsa, o‘qish hodisalari yo‘qolishi mumkin. Bazaviy fayl o‘zgarishlari har daqiqada qayta tekshiriladi.
Installer orqali o‘chirishda xizmat va uning himoyalangan `service.env` nusxasi o‘chiriladi. Global Windows audit siyosati va tuzoq fayllar saqlanadi.

## 6. Integratsiya sinovi

Lokal `.env` faylida `DECOYGUARD_TEST_DB` asosiy `POSTGRES_DB` dan farqli bo‘lsa, testlar shu alohida bazaga avtomatik ulanadi:

```powershell
dotnet test .\DecoyGuard.sln
```

CI yoki boshqa muhitda `.env` o‘rniga `DECOYGUARD_TEST_CONNECTION` ulanish satrini berish mumkin. Ikkalasi ham bo‘lmasa PostgreSQL sinovi `Skipped` deb ko‘rsatiladi; u muvaffaqiyatli o‘tgan testlar soniga qo‘shilmaydi. Test bazasi alohida bo‘lishi kerak, chunki sinov migratsiya va demo ma’lumotlarni yozadi.

## 7. Ixtiyoriy `pgAudit` 18.x profili
Agar PostgreSQL’ga ilovadan tashqari to‘g‘ridan-to‘g‘ri SQL murojaatlarini ham kuzatish talab qilinsa:
1. PostgreSQL 18 uchun mos `pgaudit` 18.x kutubxonasini o‘rnating.
2. `postgresql.conf` da `shared_preload_libraries = 'pgaudit'` ni yoqing va serverni qayta ishga tushiring.
3. Bazada `CREATE EXTENSION IF NOT EXISTS pgaudit;` va `ALTER SYSTEM SET pgaudit.log = 'read, write';` ni sozlang.
4. Asosiy DecoyGuard API `pgAudit` kengaytmasisiz ham to‘liq ishlaydi.

