using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public static class MigrationRunner
{
    public static async Task ApplyMigrationsAsync(
        NpgsqlDataSource dataSource,
        string migrationsDirectory,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(migrationsDirectory))
        {
            throw new DirectoryNotFoundException($"Migratsiya papkasi topilmadi: {migrationsDirectory}");
        }

        await using var conn = await dataSource.OpenConnectionAsync(ct);

        await using (var ensureCmd = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version    TEXT PRIMARY KEY,
                applied_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );
            """, conn))
        {
            await ensureCmd.ExecuteNonQueryAsync(ct);
        }

        var files = Directory.GetFiles(migrationsDirectory, "*.sql")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToArray();

        foreach (var file in files)
        {
            var version = Path.GetFileName(file);

            await using (var checkCmd = new NpgsqlCommand(
                "SELECT 1 FROM schema_migrations WHERE version = @version;", conn))
            {
                checkCmd.Parameters.AddWithValue("version", version);
                var exists = await checkCmd.ExecuteScalarAsync(ct);
                if (exists is not null)
                {
                    continue;
                }
            }

            var sql = await File.ReadAllTextAsync(file, ct);

            await using var tx = await conn.BeginTransactionAsync(ct);
            try
            {
                await using (var execCmd = new NpgsqlCommand(sql, conn, tx))
                {
                    await execCmd.ExecuteNonQueryAsync(ct);
                }

                await using (var recordCmd = new NpgsqlCommand(
                    "INSERT INTO schema_migrations (version) VALUES (@version) ON CONFLICT (version) DO NOTHING;",
                    conn, tx))
                {
                    recordCmd.Parameters.AddWithValue("version", version);
                    await recordCmd.ExecuteNonQueryAsync(ct);
                }

                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }
    }
}

