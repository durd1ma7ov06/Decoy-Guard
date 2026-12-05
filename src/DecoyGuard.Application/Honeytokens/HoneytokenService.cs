using System.Text.Json;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Application.Honeytokens;

public sealed record OpenDocumentResult(
    bool Found,
    bool Allowed,
    string Message,
    string? Title,
    string? Body,
    DocumentClassification? Classification);

public interface IDocumentRepository
{
    Task<IReadOnlyList<DocumentSummary>> ListCatalogAsync(CancellationToken ct);

    Task<OpenDocumentResult> OpenDocumentWithAuditTransactionAsync(
        UserSession session,
        Guid documentId,
        CancellationToken ct);
}

public sealed class HoneytokenService
{
    private readonly IDocumentRepository _documents;

    public HoneytokenService(IDocumentRepository documents)
    {
        _documents = documents;
    }

    public Task<IReadOnlyList<DocumentSummary>> ListCatalogAsync(CancellationToken ct)
        => _documents.ListCatalogAsync(ct);

    public Task<OpenDocumentResult> OpenDocumentAsync(UserSession session, Guid documentId, CancellationToken ct)
        => _documents.OpenDocumentWithAuditTransactionAsync(session, documentId, ct);

    public static (AuditEvent Audit, AlertSeverity? AlertSeverity) BuildOpenAudit(
        UserSession session,
        DocumentRecord document,
        DocumentAccessDecision decision,
        DateTimeOffset now)
    {
        var outcome = decision.IsAllowed
            ? AuditOutcome.Allowed
            : (decision.ShouldCreateAlert ? AuditOutcome.Alert : AuditOutcome.Denied);

        var eventType = decision.ShouldCreateAlert
            ? "HoneytokenUnauthorizedAccess"
            : (document.IsHoneytoken ? "HoneytokenAuditorAccess" : "DocumentOpened");

        var details = JsonSerializer.Serialize(new
        {
            documentTitle = document.Title,
            classification = document.Classification.ToString(),
            reasonCode = decision.ReasonCode,
            role = session.Role.ToString()
        });

        var audit = new AuditEvent(
            Guid.NewGuid(),
            $"doc-open-{session.Id:N}-{document.Id:N}-{now.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}",
            AuditSource.Honeytoken,
            eventType,
            outcome,
            session.Username,
            document.Id,
            now,
            now,
            details);

        AlertSeverity? severity = decision.ShouldCreateAlert ? AlertSeverity.Critical : null;
        return (audit, severity);
    }
}

