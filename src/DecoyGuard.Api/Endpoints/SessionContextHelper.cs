using System.Security.Cryptography;
using System.Text;
using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Api.Endpoints;

internal static class SessionContextHelper
{
    public static async Task<UserSession?> GetSessionAsync(
        HttpContext httpContext,
        AuthService authService,
        CancellationToken ct)
    {
        if (!httpContext.Request.Headers.TryGetValue("Authorization", out var headerValues))
        {
            return null;
        }

        var header = headerValues.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header["Bearer ".Length..].Trim();
        return await authService.ValidateTokenAsync(token, ct);
    }

    public static bool HasValidMonitorKey(HttpContext httpContext, IConfiguration configuration)
    {
        var configuredKey = configuration["Monitor:ApiKey"];
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            configuredKey = configuration["DECOYGUARD_MONITOR_KEY"];
        }

        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            return false;
        }

        if (!httpContext.Request.Headers.TryGetValue("X-Monitor-Key", out var providedValues))
        {
            return false;
        }

        var provided = providedValues.ToString();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(configuredKey),
            Encoding.UTF8.GetBytes(provided));
    }

    public static bool IsModuleEnabled(IConfiguration configuration, string moduleKey, string envFallback)
    {
        var envVal = Environment.GetEnvironmentVariable(envFallback);
        if (!string.IsNullOrWhiteSpace(envVal) && bool.TryParse(envVal, out var envBool))
        {
            return envBool;
        }

        return configuration.GetValue($"Modules:{moduleKey}", true);
    }
}

