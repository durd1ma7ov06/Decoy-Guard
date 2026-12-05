# DecoyGuard — Windows uchun tuzoq fayllar va honeytoken tizimi

DecoyGuard — bitta o‘zbekcha Windows WPF desktop ilovasida ikkita mustaqil himoya modulini birlashtiruvchi tizim:

1. **Tuzoq fayllar (`FileDecoys`):** Nazorat papkasidagi maxsus sintetik fayllar tahrirlanganda, qayta nomlanganda, ko‘chirilganda yoki o‘chirilganda `FileSystemWatcher` + SHA-256 orqali ogohlantiradi. API o‘chib qolsa, hodisalar `%LOCALAPPDATA%\DecoyGuard\state\pending-events\` da saqlanadi va qayta yetkaziladi.
2. **Honeytoken (`Honeytokens`):** PostgreSQL 18 bazasidagi soxta maxfiy yozuvga murojaatni API darajasida tekshiradi, ruxsatsiz urinishni bloklaydi va audit + signalni bitta tranzaksiyada yozadi.

## Tezkor ishga tushirish

1. `.env.example` dan `.env` yarating va parollarni kiriting.
2. PostgreSQL 18 konteynerini ishga tushiring:
   ```powershell
   docker compose up -d postgres
   .\scripts\Initialize-Database.ps1
   ```
3. Solution’ni build va test qiling:
   ```powershell
   dotnet restore DecoyGuard.sln
   dotnet build DecoyGuard.sln
   dotnet test DecoyGuard.sln
   ```
4. Ilovani ishga tushiring:
   ```powershell
   .\scripts\Start-Development.ps1
   ```

Batafsil ma’lumot: [WINDOWS_SETUP.md](docs/WINDOWS_SETUP.md), [DEMO.md](docs/DEMO.md), [TEST_REPORT.md](docs/TEST_REPORT.md).

