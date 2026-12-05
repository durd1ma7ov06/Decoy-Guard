# DecoyGuard — Loyiha rejasi

Ushbu loyiha [../plan.md](../plan.md) spetsifikatsiyasi asosida amalga oshirildi.

Asosiy bosqichlar:
- **Bosqich A:** Solution, `.csproj` lar, PostgreSQL 18 migratsiyalari (`001_schema.sql`, `002_roles_and_permissions.sql`, `003_indexes.sql`).
- **Bosqich B:** Autentifikatsiya, sessiyalar, RBAC va tranzaksion audit.
- **Bosqich C:** Honeytoken katalogi va ruxsat siyosati.
- **Bosqich D:** `FileSystemWatcher` + SHA-256 + offline navbat (`WindowsMonitor`).
- **Bosqich E:** O‘zbekcha WPF MVVM interfeysi va CSV eksport (formula-injection himoyasi bilan).

