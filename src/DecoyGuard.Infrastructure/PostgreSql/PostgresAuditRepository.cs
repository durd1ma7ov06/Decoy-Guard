using DecoyGuard.Application.Audit;
using DecoyGuard.Domain.Audit;
using Npgsql;
using NpgsqlTypes;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed class PostgresAuditRepository : IAuditRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresAuditRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<bool> CheckDatabaseReadyAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT 1;", conn);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is 1;
    }

    public async Task<bool> RecordEventAndOptionalAlertAsync(
        AuditEvent auditEvent,
        AlertSeverity? alertSeverity,
        CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            var inserted = await InsertEventInternalAsync(conn, tx, auditEvent, ct);
            if (!inserted)
            {
                await tx.RollbackAsync(ct);
                return false;
            }

            if (alertSeverity is not null)
            {
                await InsertAlertInternalAsync(conn, tx, auditEvent.Id, alertSeverity.Value, auditEvent.ReceivedAt, ct);
            }

            await tx.CommitAsync(ct);
            return true;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    internal static async Task<bool> InsertEventInternalAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        AuditEvent auditEvent,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO audit_events
                (id, source_event_id, source, event_type, outcome, actor_id, target_id, observed_at, received_at, details)
            VALUES
                (@id, @source_event_id, @source, @event_type, @outcome, @actor_id, @target_id, @observed_at, @received_at, @details)
            ON CONFLICT (source, source_event_id) DO NOTHING
            RETURNING id;
            """,
            conn, tx);

        cmd.Parameters.AddWithValue("id", auditEvent.Id);
        cmd.Parameters.AddWithValue("source_event_id", auditEvent.SourceEventId);
        cmd.Parameters.AddWithValue("source", auditEvent.Source.ToString());
        cmd.Parameters.AddWithValue("event_type", auditEvent.EventType);
        cmd.Parameters.AddWithValue("outcome", auditEvent.Outcome.ToString());
        cmd.Parameters.AddWithValue("actor_id", auditEvent.ActorId);
        cmd.Parameters.AddWithValue("target_id", (object?)auditEvent.TargetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("observed_at", auditEvent.ObservedAt.UtcDateTime);
        cmd.Parameters.AddWithValue("received_at", auditEvent.ReceivedAt.UtcDateTime);
        cmd.Parameters.Add(new NpgsqlParameter("details", NpgsqlDbType.Jsonb) { Value = auditEvent.DetailsJson });

        var result = await cmd.ExecuteScalarAsync(ct);
        return result is Guid;
    }

    internal static async Task InsertAlertInternalAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid auditEventId,
        AlertSeverity severity,
        DateTimeOffset createdAt,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO alerts (id, audit_event_id, severity, status, created_at)
            VALUES (@id, @audit_event_id, @severity, 'New', @created_at)
            ON CONFLICT (audit_event_id) DO NOTHING;
            """,
            conn, tx);

        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("audit_event_id", auditEventId);
        cmd.Parameters.AddWithValue("severity", severity.ToString());
        cmd.Parameters.AddWithValue("created_at", createdAt.UtcDateTime);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<PagedResult<AuditEvent>> QueryEventsAsync(AuditFilter filter, CancellationToken ct)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var offset = (page - 1) * pageSize;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);

        const string whereClause = """
            WHERE (@source IS NULL OR source = @source)
              AND (@from_utc IS NULL OR received_at >= @from_utc)
              AND (@to_utc IS NULL OR received_at <= @to_utc)
            """;

        int totalCount;
        await using (var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM audit_events {whereClause};", conn))
        {
            countCmd.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text)
            {
                Value = filter.Source?.ToString() ?? (object)DBNull.Value
            });
            countCmd.Parameters.Add(new NpgsqlParameter("from_utc", NpgsqlDbType.TimestampTz)
            {
                Value = filter.FromUtc?.UtcDateTime ?? (object)DBNull.Value
            });
            countCmd.Parameters.Add(new NpgsqlParameter("to_utc", NpgsqlDbType.TimestampTz)
            {
                Value = filter.ToUtc?.UtcDateTime ?? (object)DBNull.Value
            });

            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));
        }

        var items = new List<AuditEvent>();
        await using (var cmd = new NpgsqlCommand(
            $"""
            SELECT id, source_event_id, source, event_type, outcome, actor_id, target_id, observed_at, received_at, details::text
            FROM audit_events
            {whereClause}
            ORDER BY received_at DESC
            LIMIT @limit OFFSET @offset;
            """,
            conn))
        {
            cmd.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text)
            {
                Value = filter.Source?.ToString() ?? (object)DBNull.Value
            });
            cmd.Parameters.Add(new NpgsqlParameter("from_utc", NpgsqlDbType.TimestampTz)
            {
                Value = filter.FromUtc?.UtcDateTime ?? (object)DBNull.Value
            });
            cmd.Parameters.Add(new NpgsqlParameter("to_utc", NpgsqlDbType.TimestampTz)
            {
                Value = filter.ToUtc?.UtcDateTime ?? (object)DBNull.Value
            });
            cmd.Parameters.AddWithValue("limit", pageSize);
            cmd.Parameters.AddWithValue("offset", offset);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                items.Add(new AuditEvent(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    Enum.Parse<AuditSource>(reader.GetString(2), ignoreCase: true),
                    reader.GetString(3),
                    Enum.Parse<AuditOutcome>(reader.GetString(4), ignoreCase: true),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetGuid(6),
                    reader.GetFieldValue<DateTimeOffset>(7),
                    reader.GetFieldValue<DateTimeOffset>(8),
                    reader.GetString(9)));
            }
        }

        return new PagedResult<AuditEvent>(items, totalCount, page, pageSize);
    }

    public async Task<PagedResult<AlertListItem>> QueryAlertsAsync(AlertFilter filter, CancellationToken ct)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var offset = (page - 1) * pageSize;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);

        const string whereClause = """
            WHERE (@status IS NULL OR a.status = @status)
              AND (@severity IS NULL OR a.severity = @severity)
            """;

        int totalCount;
        await using (var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM alerts a {whereClause};", conn))
        {
            countCmd.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text)
            {
                Value = filter.Status?.ToString() ?? (object)DBNull.Value
            });
            countCmd.Parameters.Add(new NpgsqlParameter("severity", NpgsqlDbType.Text)
            {
                Value = filter.Severity?.ToString() ?? (object)DBNull.Value
            });

            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));
        }

        var items = new List<AlertListItem>();
        await using (var cmd = new NpgsqlCommand(
            $"""
            SELECT a.id, a.audit_event_id, a.severity, a.status, a.created_at, a.acknowledged_at, a.acknowledged_by,
                   e.source, e.event_type, e.actor_id, e.details::text
            FROM alerts a
            JOIN audit_events e ON e.id = a.audit_event_id
            {whereClause}
            ORDER BY a.created_at DESC
            LIMIT @limit OFFSET @offset;
            """,
            conn))
        {
            cmd.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text)
            {
                Value = filter.Status?.ToString() ?? (object)DBNull.Value
            });
            cmd.Parameters.Add(new NpgsqlParameter("severity", NpgsqlDbType.Text)
            {
                Value = filter.Severity?.ToString() ?? (object)DBNull.Value
            });
            cmd.Parameters.AddWithValue("limit", pageSize);
            cmd.Parameters.AddWithValue("offset", offset);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                items.Add(new AlertListItem(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    Enum.Parse<AlertSeverity>(reader.GetString(2), ignoreCase: true),
                    Enum.Parse<AlertStatus>(reader.GetString(3), ignoreCase: true),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetGuid(6),
                    Enum.Parse<AuditSource>(reader.GetString(7), ignoreCase: true),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.GetString(10)));
            }
        }

        return new PagedResult<AlertListItem>(items, totalCount, page, pageSize);
    }

    public async Task<bool> AcknowledgeAlertAsync(
        Guid alertId,
        Guid operatorUserId,
        DateTimeOffset acknowledgedAt,
        CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE alerts
            SET status = 'Acknowledged',
                acknowledged_at = COALESCE(acknowledged_at, @acknowledged_at),
                acknowledged_by = COALESCE(acknowledged_by, @acknowledged_by)
            WHERE id = @id;
            """,
            conn);

        cmd.Parameters.AddWithValue("id", alertId);
        cmd.Parameters.AddWithValue("acknowledged_at", acknowledgedAt.UtcDateTime);
        cmd.Parameters.AddWithValue("acknowledged_by", operatorUserId);

        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows > 0;
    }
}

