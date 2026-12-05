using DecoyGuard.Application.Authentication;
using Microsoft.AspNetCore.Identity;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed class DotNetPasswordHasher : IPasswordHasher
{
    private static readonly object Marker = new();
    private readonly PasswordHasher<object> _hasher = new();

    public string HashPassword(string password)
        => _hasher.HashPassword(Marker, password);

    public bool VerifyPassword(string passwordHash, string providedPassword)
    {
        var result = _hasher.VerifyHashedPassword(Marker, passwordHash, providedPassword);
        return result is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
    }
}

