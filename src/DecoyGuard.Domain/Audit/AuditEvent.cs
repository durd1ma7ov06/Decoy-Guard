namespace DecoyGuard.Domain.Audit;

public sealed record AuditEvent(
    Guid Id,
    string SourceEventId,
    AuditSource Source,
    string EventType,
    AuditOutcome Outcome,
    string ActorId,
    Guid? TargetId,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAt,
    string DetailsJson);

public sealed record AlertRecord(
    Guid Id,
    Guid AuditEventId,
    AlertSeverity Severity,
    AlertStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AcknowledgedAt,
    Guid? AcknowledgedBy);

