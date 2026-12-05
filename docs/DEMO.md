# Demo va himoya ketma-ketligi

## Demo hisoblar (lokal sinov uchun)
- **Xodim (`Employee`):** `xodim` / `.env` dagi `DECOYGUARD_DEMO_EMPLOYEE_PASSWORD`
- **Auditor (`Auditor`):** `auditor` / `.env` dagi `DECOYGUARD_DEMO_AUDITOR_PASSWORD`
- **Operator (`Operator`):** `operator` / `.env` dagi `DECOYGUARD_DEMO_OPERATOR_PASSWORD`

`.\scripts\Initialize-Database.ps1` demo hisoblarni ushbu parollar bilan yangilaydi va eski sessiyalarni bekor qiladi.

## Himoya ko‘rsatish tartibi
1. **Oddiy fayl tahriri:** `%LOCALAPPDATA%\DecoyGuard\demo\files\oddiy_eslatma.txt` ni tahrirlang — tuzoq signali chiqmaydi.
2. **Tuzoq fayl nomi/mazmuni:** `!_00_Moliya_Parollar_Tuzoq.txt` nomini o‘zgartiring yoki tahrirlang — *Hodisalar jurnali* va *Ogohlantirishlar* da signal paydo bo‘ladi.
3. **Xodim bilan oddiy hujjat:** `xodim` sifatida kirib `Umumiy xavfsizlik yo‘riqnomasi — 2026` ni oching — mazmun ko‘rinadi.
4. **Xodim bilan honeytoken:** `Ichki audit hisoboti — 2026` ni ochishga urining — rad etiladi va *Ogohlantirishlar* da `Critical` signal yoziladi.
5. **Auditor bilan tekshiruv:** `auditor` sifatida kirib shu honeytokenni oching — ruxsatli tekshiruv auditga yoziladi.
6. **Tajriba (A va B variant):** `.\scripts\Run-Experiment.ps1 -Variant A -Iterations 10` va `-Variant B` ni ishga tushiring.

