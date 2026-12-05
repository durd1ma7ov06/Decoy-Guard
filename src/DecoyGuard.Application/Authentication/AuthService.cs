using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DecoyGuard.Application.Audit;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Application.Authentication;

public interface IPasswordHasher
{
    string HashPassword(string password);
    bool VerifyPassword(string passwordHash, string providedPassword);
}

public interface IUserRepository
{
    Task<AppUser?> GetByUsernameAsync(string username, CancellationToken ct);
    Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct);
}

public interface ISessionRepository
{
    Task CreateSessionAsync(Guid sessionId, Guid userId, string tokenHash, DateTimeOffset expiresAt, CancellationToken ct);
    Task<UserSession?> GetActiveByTokenHashAsync(string tokenHash, CancellationToken ct);
    Task RevokeAsync(Guid sessionId, DateTimeOffset revokedAt, CancellationToken ct);
}

public sealed record LoginRequest(string Username, string Password);

public sealed record LoginResponse(
    string Token,
    Guid UserId,
    string Username,
    UserRole Role,
    DateTimeOffset ExpiresAt);

public sealed class AuthService
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private static readonly HashSet<string> HoneytokenUsernames = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin_backup",
        "finance_root"
    };

    private readonly IUserRepository _users;
    private readonly ISessionRepository _sessions;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAuditRepository _audit;

    public AuthService(
        IUserRepository users,
        ISessionRepository sessions,
        IPasswordHasher passwordHasher,
        IAuditRepository audit)
    {
        _users = users;
        _sessions = sessions;
        _passwordHasher = passwordHasher;
        _audit = audit;
    }

    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return null;
        }

        var trimmedUsername = request.Username.Trim();
        if (HoneytokenUsernames.Contains(trimmedUsername))
        {
            var nowTrap = DateTimeOffset.UtcNow;
            await _audit.RecordEventAndOptionalAlertAsync(
                new AuditEvent(
                    Guid.NewGuid(),
                    $"ht-login-{Guid.NewGuid():N}",
                    AuditSource.Honeytoken,
                    "HoneytokenAccountLoginAttempt",
                    AuditOutcome.Alert,
                    trimmedUsername,
                    null,
                    nowTrap,
                    nowTrap,
                    JsonSerializer.Serialize(new
                    {
                        username = trimmedUsername,
                        reasonCode = "HONEYTOKEN_ACCOUNT_LOGIN"
                    })),
                AlertSeverity.Critical,
                ct);

            return null;
        }

        var user = await _users.GetByUsernameAsync(trimmedUsername, ct);
        if (user is null || !user.IsActive || !_passwordHasher.VerifyPassword(user.PasswordHash, request.Password))
        {
            await _audit.RecordEventAndOptionalAlertAsync(
                new AuditEvent(
                    Guid.NewGuid(),
                    $"auth-fail-{Guid.NewGuid():N}",
                    AuditSource.Auth,
                    "LoginFailed",
                    AuditOutcome.Denied,
                    request.Username.Trim(),
                    user?.Id,
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    JsonSerializer.Serialize(new { username = request.Username.Trim() })),
                null,
                ct);

            return null;
        }

        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var tokenHash = HashToken(rawToken);
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(SessionLifetime);
        var sessionId = Guid.NewGuid();

        await _sessions.CreateSessionAsync(sessionId, user.Id, tokenHash, expiresAt, ct);

        await _audit.RecordEventAndOptionalAlertAsync(
            new AuditEvent(
                Guid.NewGuid(),
                $"auth-ok-{sessionId:N}",
                AuditSource.Auth,
                "LoginSucceeded",
                AuditOutcome.Allowed,
                user.Username,
                user.Id,
                now,
                now,
                JsonSerializer.Serialize(new { role = user.Role.ToString() })),
            null,
            ct);

        return new LoginResponse(rawToken, user.Id, user.Username, user.Role, expiresAt);
    }

    public Task<UserSession?> ValidateTokenAsync(string rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return Task.FromResult<UserSession?>(null);
        }

        return _sessions.GetActiveByTokenHashAsync(HashToken(rawToken), ct);
    }

    public async Task LogoutAsync(UserSession session, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await _sessions.RevokeAsync(session.Id, now, ct);

        await _audit.RecordEventAndOptionalAlertAsync(
            new AuditEvent(
                Guid.NewGuid(),
                $"auth-logout-{session.Id:N}-{now.ToUnixTimeMilliseconds()}",
                AuditSource.Auth,
                "Logout",
                AuditOutcome.Info,
                session.Username,
                session.UserId,
                now,
                now,
                "{}"),
            null,
            ct);
    }

    public static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes);
    }
}

