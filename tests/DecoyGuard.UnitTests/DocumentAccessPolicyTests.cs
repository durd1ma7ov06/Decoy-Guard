using DecoyGuard.Application.Audit;
using DecoyGuard.Application.Authentication;
using DecoyGuard.Application.Honeytokens;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;
using Xunit;

namespace DecoyGuard.UnitTests;

public sealed class DocumentAccessPolicyTests
{
    private static readonly DocumentRecord NormalDoc = new(
        Guid.NewGuid(),
        "Umumiy yo‘riqnoma",
        "Matn",
        DocumentClassification.Internal,
        IsHoneytoken: false,
        DateTimeOffset.UtcNow);

    private static readonly DocumentRecord HoneytokenDoc = new(
        Guid.NewGuid(),
        "Ichki audit hisoboti — 2026",
        "Soxta maxfiy matn",
        DocumentClassification.Honeytoken,
        IsHoneytoken: true,
        DateTimeOffset.UtcNow);

    [Fact]
    public void Employee_OpeningNormalDocument_IsAllowedWithoutAlert()
    {
        var decision = DocumentAccessPolicy.Evaluate(UserRole.Employee, NormalDoc);

        Assert.True(decision.IsAllowed);
        Assert.False(decision.ShouldCreateAlert);
    }

    [Fact]
    public void Employee_OpeningHoneytoken_IsDeniedAndCreatesAlert()
    {
        var decision = DocumentAccessPolicy.Evaluate(UserRole.Employee, HoneytokenDoc);

        Assert.False(decision.IsAllowed);
        Assert.True(decision.ShouldCreateAlert);
    }

    [Fact]
    public void Auditor_OpeningHoneytoken_IsAllowedWithoutAlert()
    {
        var decision = DocumentAccessPolicy.Evaluate(UserRole.Auditor, HoneytokenDoc);

        Assert.True(decision.IsAllowed);
        Assert.False(decision.ShouldCreateAlert);
    }

    [Fact]
    public void Operator_OpeningHoneytoken_IsAllowedWithoutAlert()
    {
        var decision = DocumentAccessPolicy.Evaluate(UserRole.Operator, HoneytokenDoc);

        Assert.True(decision.IsAllowed);
        Assert.False(decision.ShouldCreateAlert);
    }

    [Fact]
    public void BuildOpenAudit_ForUnauthorizedHoneytoken_ProducesCriticalAlert()
    {
        var session = new UserSession(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "xodim",
            UserRole.Employee,
            DateTimeOffset.UtcNow.AddHours(1),
            null);

        var decision = DocumentAccessPolicy.Evaluate(session.Role, HoneytokenDoc);
        var (audit, severity) = HoneytokenService.BuildOpenAudit(
            session, HoneytokenDoc, decision, DateTimeOffset.UtcNow);

        Assert.Equal(AuditSource.Honeytoken, audit.Source);
        Assert.Equal(AuditOutcome.Alert, audit.Outcome);
        Assert.Equal(AlertSeverity.Critical, severity);
    }

    [Fact]
    public async Task AuthService_HoneytokenAccountLogin_IsDeniedAndRaisesCriticalHoneytokenAlert()
    {
        var auditRepo = new InMemoryAuditSpy();
        var auth = new AuthService(
            new EmptyUserRepo(),
            new NoopSessionRepo(),
            new DummyHasher(),
            auditRepo);

        var result = await auth.LoginAsync(new LoginRequest("admin_backup", "Anything123!"), CancellationToken.None);

        Assert.Null(result);
        Assert.Single(auditRepo.Recorded);
        Assert.Equal(AuditSource.Honeytoken, auditRepo.Recorded[0].Event.Source);
        Assert.Equal("HoneytokenAccountLoginAttempt", auditRepo.Recorded[0].Event.EventType);
        Assert.Equal(AlertSeverity.Critical, auditRepo.Recorded[0].Severity);
    }

    private sealed class InMemoryAuditSpy : IAuditRepository
    {
        public List<(AuditEvent Event, AlertSeverity? Severity)> Recorded { get; } = new();
        public Task<bool> RecordEventAndOptionalAlertAsync(AuditEvent auditEvent, AlertSeverity? alertSeverity, CancellationToken ct)
        {
            Recorded.Add((auditEvent, alertSeverity));
            return Task.FromResult(true);
        }
        public Task<PagedResult<AuditEvent>> QueryEventsAsync(AuditFilter filter, CancellationToken ct) => throw new NotImplementedException();
        public Task<PagedResult<AlertListItem>> QueryAlertsAsync(AlertFilter filter, CancellationToken ct) => throw new NotImplementedException();
        public Task<bool> AcknowledgeAlertAsync(Guid alertId, Guid operatorUserId, DateTimeOffset acknowledgedAt, CancellationToken ct) => throw new NotImplementedException();
        public Task<bool> CheckDatabaseReadyAsync(CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class EmptyUserRepo : IUserRepository
    {
        public Task<AppUser?> GetByUsernameAsync(string username, CancellationToken ct) => Task.FromResult<AppUser?>(null);
        public Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct) => Task.FromResult<AppUser?>(null);
    }

    private sealed class NoopSessionRepo : ISessionRepository
    {
        public Task CreateSessionAsync(Guid sessionId, Guid userId, string tokenHash, DateTimeOffset expiresAt, CancellationToken ct) => Task.CompletedTask;
        public Task<UserSession?> GetActiveByTokenHashAsync(string tokenHash, CancellationToken ct) => Task.FromResult<UserSession?>(null);
        public Task RevokeAsync(Guid sessionId, DateTimeOffset revokedAt, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class DummyHasher : IPasswordHasher
    {
        public string HashPassword(string password) => password;
        public bool VerifyPassword(string passwordHash, string providedPassword) => false;
    }
}

