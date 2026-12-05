namespace DecoyGuard.Domain.Audit;

public enum AuditSource
{
    Honeytoken,
    FileDecoy,
    Auth,
    System
}

public enum AuditOutcome
{
    Allowed,
    Denied,
    Alert,
    Error,
    Info
}

public enum AlertSeverity
{
    Low,
    Medium,
    High,
    Critical
}

public enum AlertStatus
{
    New,
    Acknowledged
}

