# AGENTS.md — DecoyGuard loyihasi qoidalari

- **Platforma:** C# / .NET 10 LTS, WPF (Windows x64), ASP.NET Core, PostgreSQL 18.
- **Arxitektura:** `Domain` -> `Application` -> `Infrastructure` -> `Api` / `WindowsMonitor` / `Desktop`. `Domain` UI va DB kutubxonalariga bog‘lanmaydi.
- **Xavfsizlik:**
  - Haqiqiy parollar va kalitlar Git’ga kiritilmaydi (`.env` ishlatiladi).
  - SQL so‘rovlar faqat parametrli yoziladi (`NpgsqlDataSource`).
  - `app_runtime` roli `audit_events` ni tahrirlash yoki o‘chirish huquqiga ega emas.
  - Honeytoken audit + signal bitta PostgreSQL tranzaksiyasida yoziladi.
- **Til:** Desktop UI matnlari va hujjatlar o‘zbek lotin yozuvida bo‘ladi.

