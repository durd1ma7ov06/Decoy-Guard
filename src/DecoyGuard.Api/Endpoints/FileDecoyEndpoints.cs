using DecoyGuard.Application.Authentication;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Api.Endpoints;

internal static class FileDecoyEndpoints
{
    public static void MapFileDecoyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/file-decoys", async (
            HttpContext httpContext,
            AuthService authService,
            FileDecoyService fileDecoyService,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!SessionContextHelper.IsModuleEnabled(
                    configuration, "FileDecoysEnabled", "DECOYGUARD_FILE_DECOYS_ENABLED"))
            {
                return Results.Json(
                    new { message = "Tuzoq fayllar moduli hozir o‘chirilgan." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var hasMonitorKey = SessionContextHelper.HasValidMonitorKey(httpContext, configuration);
            var session = hasMonitorKey ? null : await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);

            if (!hasMonitorKey && session is null)
            {
                return Results.Unauthorized();
            }

            if (session is not null && session.Role == UserRole.Employee)
            {
                return Results.Forbid();
            }

            var monitors = await fileDecoyService.ListMonitorsAsync(ct);
            var decoys = await fileDecoyService.ListDecoysAsync(ct);
            return Results.Ok(new { monitors, decoys });
        });

        app.MapPost("/api/file-decoys", async (
            RegisterFileDecoyRequest request,
            HttpContext httpContext,
            AuthService authService,
            FileDecoyService fileDecoyService,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!SessionContextHelper.IsModuleEnabled(
                    configuration, "FileDecoysEnabled", "DECOYGUARD_FILE_DECOYS_ENABLED"))
            {
                return Results.Json(
                    new { message = "Tuzoq fayllar moduli hozir o‘chirilgan." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            if (session.Role != UserRole.Operator)
            {
                return Results.Forbid();
            }

            if (string.IsNullOrWhiteSpace(request.RootPath) ||
                string.IsNullOrWhiteSpace(request.RelativePath) ||
                string.IsNullOrWhiteSpace(request.InitialSha256))
            {
                return Results.BadRequest(new { message = "Tuzoq fayl ma’lumotlari to‘liq emas." });
            }

            var decoy = await fileDecoyService.RegisterDecoyAsync(request, ct);
            return Results.Ok(decoy);
        });

        app.MapPost("/api/file-decoys/events", async (
            IngestFileDecoyEventRequest request,
            HttpContext httpContext,
            AuthService authService,
            FileDecoyService fileDecoyService,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!SessionContextHelper.IsModuleEnabled(
                    configuration, "FileDecoysEnabled", "DECOYGUARD_FILE_DECOYS_ENABLED"))
            {
                return Results.Json(
                    new { message = "Tuzoq fayllar moduli hozir o‘chirilgan." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            string actorId;
            if (SessionContextHelper.HasValidMonitorKey(httpContext, configuration))
            {
                actorId = $"monitor:{request.MonitorId:D}";
            }
            else
            {
                var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
                if (session is null)
                {
                    return Results.Unauthorized();
                }

                if (session.Role != UserRole.Operator)
                {
                    return Results.Forbid();
                }

                actorId = session.Username;
            }

            if (string.IsNullOrWhiteSpace(request.SourceEventId) || string.IsNullOrWhiteSpace(request.RelativePath))
            {
                return Results.BadRequest(new { message = "Hodisa identifikatori yoki yo‘li bo‘sh." });
            }

            var result = await fileDecoyService.IngestEventAsync(request, actorId, ct);
            return Results.Ok(result);
        });
    }
}

