using DecoyGuard.Domain.Audit;

namespace DecoyGuard.Application.Audit;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record AuditFilter(
    AuditSource? Source = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Page = 1,
    int PageSize = 50);

public sealed record AlertFilter(
    AlertStatus? Status = null,
    AlertSeverity? Severity = null,
    int Page = 1,
    int PageSize = 50);

public sealed record AlertListItem(
    Guid Id,
    Guid AuditEventId,
    AlertSeverity Severity,
    AlertStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AcknowledgedAt,
    Guid? AcknowledgedBy,
    AuditSource Source,
    string EventType,
    string ActorId,
    string DetailsJson);

public interface IAuditRepository
{
    Task<bool> RecordEventAndOptionalAlertAsync(
        AuditEvent auditEvent,
        AlertSeverity? alertSeverity,
        CancellationToken ct);

    Task<PagedResult<AuditEvent>> QueryEventsAsync(AuditFilter filter, CancellationToken ct);
    Task<PagedResult<AlertListItem>> QueryAlertsAsync(AlertFilter filter, CancellationToken ct);
    Task<bool> AcknowledgeAlertAsync(Guid alertId, Guid operatorUserId, DateTimeOffset acknowledgedAt, CancellationToken ct);
    Task<bool> CheckDatabaseReadyAsync(CancellationToken ct);
}

