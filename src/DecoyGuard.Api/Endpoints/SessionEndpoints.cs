using DecoyGuard.Application.Authentication;

namespace DecoyGuard.Api.Endpoints;

internal static class SessionEndpoints
{
    public static void MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/session/login", async (
            LoginRequest request,
            AuthService authService,
            CancellationToken ct) =>
        {
            var result = await authService.LoginAsync(request, ct);
            return result is null
                ? Results.Json(
                    new { message = "Foydalanuvchi nomi yoki parol noto‘g‘ri." },
                    statusCode: StatusCodes.Status401Unauthorized)
                : Results.Ok(result);
        });

        app.MapPost("/api/session/logout", async (
            HttpContext httpContext,
            AuthService authService,
            CancellationToken ct) =>
        {
            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            await authService.LogoutAsync(session, ct);
            return Results.Ok(new { message = "Sessiya yakunlandi." });
        });

        app.MapGet("/api/session/me", async (
            HttpContext httpContext,
            AuthService authService,
            CancellationToken ct) =>
        {
            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new
            {
                userId = session.UserId,
                username = session.Username,
                role = session.Role,
                expiresAt = session.ExpiresAt
            });
        });
    }
}

