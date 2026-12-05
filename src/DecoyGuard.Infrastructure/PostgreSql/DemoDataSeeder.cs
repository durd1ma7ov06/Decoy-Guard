using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Honeytokens;
using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public static class DemoDataSeeder
{
    public static async Task SeedAsync(
        NpgsqlDataSource dataSource,
        IPasswordHasher passwordHasher,
        CancellationToken ct = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var users = new[]
        {
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111101"), Username: "xodim", Password: "XodimDemo!2026", Role: UserRole.Employee),
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111102"), Username: "auditor", Password: "AuditorDemo!2026", Role: UserRole.Auditor),
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111103"), Username: "operator", Password: "OperatorDemo!2026", Role: UserRole.Operator)
        };

        foreach (var u in users)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO app_users (id, username, password_hash, role, is_active)
                VALUES (@id, @username, @hash, @role, TRUE)
                ON CONFLICT (username) DO NOTHING;
                """,
                conn, tx);
            cmd.Parameters.AddWithValue("id", u.Id);
            cmd.Parameters.AddWithValue("username", u.Username);
            cmd.Parameters.AddWithValue("hash", passwordHasher.HashPassword(u.Password));
            cmd.Parameters.AddWithValue("role", u.Role.ToString());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var docs = new[]
        {
            (
                Id: Guid.Parse("22222222-2222-2222-2222-222222222201"),
                Title: "Umumiy xavfsizlik yo‘riqnomasi — 2026",
                Body: "Bu oddiy ichki o‘quv hujjati. Parollarni umumiy chatda yubormang va ish stantsiyasini qulflab yuring.",
                Classification: DocumentClassification.Internal,
                IsHoneytoken: false
            ),
            (
                Id: Guid.Parse("22222222-2222-2222-2222-222222222202"),
                Title: "Ichki audit hisoboti — 2026",
                Body: "[SINTETIK HONEYTOKEN YOZUVI] Maxfiy kalit namunasi: DG-TEST-TOKEN-0000-SYNTHETIC. Ushbu yozuv faqat ruxsatli auditor tekshiruvi uchun mo‘ljallangan.",
                Classification: DocumentClassification.Honeytoken,
                IsHoneytoken: true
            )
        };

        foreach (var d in docs)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO documents (id, title, body, classification, is_honeytoken)
                VALUES (@id, @title, @body, @classification, @is_honeytoken)
                ON CONFLICT (id) DO NOTHING;
                """,
                conn, tx);
            cmd.Parameters.AddWithValue("id", d.Id);
            cmd.Parameters.AddWithValue("title", d.Title);
            cmd.Parameters.AddWithValue("body", d.Body);
            cmd.Parameters.AddWithValue("classification", d.Classification.ToString());
            cmd.Parameters.AddWithValue("is_honeytoken", d.IsHoneytoken);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }
}

