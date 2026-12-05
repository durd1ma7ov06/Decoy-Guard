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
}

