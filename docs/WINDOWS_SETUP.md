# Windows ishga tushirish va sozlash yo‘riqnomasi

## 1. Talablar
- Windows 10 / 11 (x64)
- .NET 10 SDK (`10.0.100` yoki yuqori)
- PostgreSQL 18.x (lokal o‘rnatma yoki Docker Desktop)
- PowerShell 5.1+

## 2. Konfiguratsiya
1. `.env.example` faylini `.env` nomi bilan nusxalang.
2. `POSTGRES_PASSWORD`, `DECOYGUARD_RUNTIME_PASSWORD` va `DECOYGUARD_MONITOR_KEY` qiymatlarini o‘rnating.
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
Natija `publish\win-x64\Api` va `publish\win-x64\Desktop` papkalarida hosil bo‘ladi.

## 5. Ixtiyoriy `pgAudit` 18.x profili
Agar PostgreSQL’ga ilovadan tashqari to‘g‘ridan-to‘g‘ri SQL murojaatlarini ham kuzatish talab qilinsa:
1. PostgreSQL 18 uchun mos `pgaudit` 18.x kutubxonasini o‘rnating.
2. `postgresql.conf` da `shared_preload_libraries = 'pgaudit'` ni yoqing va serverni qayta ishga tushiring.
3. Bazada `CREATE EXTENSION IF NOT EXISTS pgaudit;` va `ALTER SYSTEM SET pgaudit.log = 'read, write';` ni sozlang.
4. Asosiy DecoyGuard API `pgAudit` kengaytmasisiz ham to‘liq ishlaydi.

