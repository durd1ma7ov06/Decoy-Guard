using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.FileDecoys;
using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed class PostgresFileDecoyRepository : IFileDecoyRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresFileDecoyRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<IReadOnlyList<FileMonitor>> ListMonitorsAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, name, root_path, is_active, created_at
            FROM file_monitors
            ORDER BY created_at ASC;
            """,
            conn);

        var items = new List<FileMonitor>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new FileMonitor(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return items;
    }

    public async Task<IReadOnlyList<FileDecoy>> ListDecoysAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, monitor_id, relative_path, initial_sha256, is_active, created_at
            FROM file_decoys
            ORDER BY created_at ASC;
            """,
            conn);

        var items = new List<FileDecoy>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new FileDecoy(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return items;
    }

    public async Task<bool> MonitorExistsAsync(Guid monitorId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT 1 FROM file_monitors WHERE id = @id;",
            conn);
        cmd.Parameters.AddWithValue("id", monitorId);
        return await cmd.ExecuteScalarAsync(ct) is 1;
    }

    public async Task<FileDecoy> UpsertDecoyAsync(RegisterFileDecoyRequest request, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            Guid monitorId;
            await using (var monitorCmd = new NpgsqlCommand(
                """
                INSERT INTO file_monitors (id, name, root_path, is_active)
                VALUES (@id, @name, @root_path, TRUE)
                ON CONFLICT (root_path) DO UPDATE SET is_active = TRUE
                RETURNING id;
                """,
                conn, tx))
            {
                monitorCmd.Parameters.AddWithValue("id", Guid.NewGuid());
                monitorCmd.Parameters.AddWithValue("name", request.MonitorName);
                monitorCmd.Parameters.AddWithValue("root_path", request.RootPath);
                monitorId = (Guid)(await monitorCmd.ExecuteScalarAsync(ct))!;
            }

            FileDecoy decoy;
            await using (var decoyCmd = new NpgsqlCommand(
                """
                INSERT INTO file_decoys (id, monitor_id, relative_path, initial_sha256, is_active)
                VALUES (@id, @monitor_id, @relative_path, @sha256, TRUE)
                ON CONFLICT (monitor_id, relative_path)
                DO UPDATE SET initial_sha256 = EXCLUDED.initial_sha256, is_active = TRUE
                RETURNING id, monitor_id, relative_path, initial_sha256, is_active, created_at;
                """,
                conn, tx))
            {
                decoyCmd.Parameters.AddWithValue("id", Guid.NewGuid());
                decoyCmd.Parameters.AddWithValue("monitor_id", monitorId);
                decoyCmd.Parameters.AddWithValue("relative_path", request.RelativePath);
                decoyCmd.Parameters.AddWithValue("sha256", request.InitialSha256);

                await using var reader = await decoyCmd.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                decoy = new FileDecoy(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.GetFieldValue<DateTimeOffset>(5));
            }

            await tx.CommitAsync(ct);
            return decoy;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }
}

