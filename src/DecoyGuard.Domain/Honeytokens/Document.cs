namespace DecoyGuard.Domain.Honeytokens;

public enum DocumentClassification
{
    Public,
    Internal,
    Confidential,
    Honeytoken
}

public sealed record DocumentSummary(
    Guid Id,
    string Title,
    DocumentClassification Classification,
    DateTimeOffset CreatedAt);

public sealed record DocumentRecord(
    Guid Id,
    string Title,
    string Body,
    DocumentClassification Classification,
    bool IsHoneytoken,
    DateTimeOffset CreatedAt);

public sealed record DocumentAccessDecision(
    bool IsAllowed,
    bool ShouldCreateAlert,
    string ReasonCode);

public static class DocumentAccessPolicy
{
    public static DocumentAccessDecision Evaluate(UserRole role, DocumentRecord document)
    {
        if (document.IsHoneytoken || document.Classification == DocumentClassification.Honeytoken)
        {
            return role is UserRole.Auditor or UserRole.Operator
                ? new DocumentAccessDecision(true, false, "HONEYTOKEN_AUTHORIZED_AUDIT")
                : new DocumentAccessDecision(false, true, "HONEYTOKEN_UNAUTHORIZED_ACCESS");
        }

        if (document.Classification == DocumentClassification.Confidential && role == UserRole.Employee)
        {
            return new DocumentAccessDecision(false, false, "CONFIDENTIAL_DENIED");
        }

        return new DocumentAccessDecision(true, false, "DOCUMENT_ALLOWED");
    }
}

