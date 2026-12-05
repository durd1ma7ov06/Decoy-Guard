using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Honeytokens;
using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed record DemoUserPasswords(string Employee, string Auditor, string Operator)
{
    public static DemoUserPasswords FromEnvironment()
    {
        var passwords = new DemoUserPasswords(
            Environment.GetEnvironmentVariable("DECOYGUARD_DEMO_EMPLOYEE_PASSWORD") ?? string.Empty,
            Environment.GetEnvironmentVariable("DECOYGUARD_DEMO_AUDITOR_PASSWORD") ?? string.Empty,
            Environment.GetEnvironmentVariable("DECOYGUARD_DEMO_OPERATOR_PASSWORD") ?? string.Empty);

        if (new[] { passwords.Employee, passwords.Auditor, passwords.Operator }
                .Any(password => password.Length < 12 ||
                    password.StartsWith("CHANGE_ME_", StringComparison.OrdinalIgnoreCase)) ||
            new[] { passwords.Employee, passwords.Auditor, passwords.Operator }
                .Distinct(StringComparer.Ordinal).Count() != 3)
        {
            throw new InvalidOperationException(
                "Demo hisoblar uchun uchta alohida, kamida 12 belgili parolni .env da belgilang.");
        }

        return passwords;
    }
}

public static class DemoDataSeeder
{
    public static async Task SeedAsync(
        NpgsqlDataSource dataSource,
        IPasswordHasher passwordHasher,
        DemoUserPasswords passwords,
        CancellationToken ct = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var users = new[]
        {
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111101"), Username: "xodim", Password: passwords.Employee, Role: UserRole.Employee),
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111102"), Username: "auditor", Password: passwords.Auditor, Role: UserRole.Auditor),
            (Id: Guid.Parse("11111111-1111-1111-1111-111111111103"), Username: "operator", Password: passwords.Operator, Role: UserRole.Operator)
        };

        foreach (var u in users)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO app_users (id, username, password_hash, role, is_active)
                VALUES (@id, @username, @hash, @role, TRUE)
                ON CONFLICT (username) DO UPDATE
                SET password_hash = EXCLUDED.password_hash,
                    role = EXCLUDED.role,
                    is_active = TRUE
                WHERE app_users.id = EXCLUDED.id;
                """,
                conn, tx);
            cmd.Parameters.AddWithValue("id", u.Id);
            cmd.Parameters.AddWithValue("username", u.Username);
            cmd.Parameters.AddWithValue("hash", passwordHasher.HashPassword(u.Password));
            cmd.Parameters.AddWithValue("role", u.Role.ToString());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var revokeCmd = new NpgsqlCommand(
            """
            UPDATE user_sessions
            SET revoked_at = NOW()
            WHERE user_id = ANY(@user_ids) AND revoked_at IS NULL;
            """, conn, tx))
        {
            revokeCmd.Parameters.AddWithValue("user_ids", users.Select(u => u.Id).ToArray());
            await revokeCmd.ExecuteNonQueryAsync(ct);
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

