namespace DecoyGuard.Domain.Honeytokens;

public enum UserRole
{
    Employee,
    Auditor,
    Operator
}

public sealed record AppUser(
    Guid Id,
    string Username,
    string PasswordHash,
    UserRole Role,
    bool IsActive);

public sealed record UserSession(
    Guid Id,
    Guid UserId,
    string Username,
    UserRole Role,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);

