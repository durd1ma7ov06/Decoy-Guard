using DecoyGuard.Application.Honeytokens;
using DecoyGuard.Domain.Honeytokens;
using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed class PostgresDocumentRepository : IDocumentRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresDocumentRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<IReadOnlyList<DocumentSummary>> ListCatalogAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, title, classification, created_at
            FROM documents
            ORDER BY created_at ASC;
            """,
            conn);

        var list = new List<DocumentSummary>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var rawClassification = Enum.Parse<DocumentClassification>(reader.GetString(2), ignoreCase: true);
            // Do not expose honeytoken classification in general catalog listing
            var publicClassification = rawClassification == DocumentClassification.Honeytoken
                ? DocumentClassification.Confidential
                : rawClassification;

            list.Add(new DocumentSummary(
                reader.GetGuid(0),
                reader.GetString(1),
                publicClassification,
                reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return list;
    }

    public async Task<OpenDocumentResult> OpenDocumentWithAuditTransactionAsync(
        UserSession session,
        Guid documentId,
        CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            DocumentRecord? document = null;
            await using (var metaCmd = new NpgsqlCommand(
                """
                SELECT id, title, classification, is_honeytoken, created_at
                FROM documents
                WHERE id = @id;
                """,
                conn, tx))
            {
                metaCmd.Parameters.AddWithValue("id", documentId);
                await using var reader = await metaCmd.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    document = new DocumentRecord(
                        reader.GetGuid(0),
                        reader.GetString(1),
                        string.Empty,
                        Enum.Parse<DocumentClassification>(reader.GetString(2), ignoreCase: true),
                        reader.GetBoolean(3),
                        reader.GetFieldValue<DateTimeOffset>(4));
                }
            }

            if (document is null)
            {
                await tx.RollbackAsync(ct);
                return new OpenDocumentResult(false, false, "Hujjat topilmadi.", null, null, null);
            }

            var decision = DocumentAccessPolicy.Evaluate(session.Role, document);
            var (auditEvent, alertSeverity) = HoneytokenService.BuildOpenAudit(
                session,
                document,
                decision,
                DateTimeOffset.UtcNow);

            await PostgresAuditRepository.InsertEventInternalAsync(conn, tx, auditEvent, ct);
            if (alertSeverity is not null)
            {
                await PostgresAuditRepository.InsertAlertInternalAsync(
                    conn, tx, auditEvent.Id, alertSeverity.Value, auditEvent.ReceivedAt, ct);
            }

            string? body = null;
            if (decision.IsAllowed)
            {
                await using var bodyCmd = new NpgsqlCommand(
                    "SELECT body FROM documents WHERE id = @id;",
                    conn, tx);
                bodyCmd.Parameters.AddWithValue("id", documentId);
                body = (string?)await bodyCmd.ExecuteScalarAsync(ct);
            }

            await tx.CommitAsync(ct);

            if (!decision.IsAllowed)
            {
                // Generic denial message so employees do not learn about honeytoken status
                return new OpenDocumentResult(
                    true,
                    false,
                    "Sizda ushbu hujjatni ochish uchun ruxsat yo‘q.",
                    document.Title,
                    null,
                    null);
            }

            return new OpenDocumentResult(
                true,
                true,
                "Hujjat muvaffaqiyatli ochildi.",
                document.Title,
                body,
                document.Classification);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }
}

