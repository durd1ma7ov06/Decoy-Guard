using DecoyGuard.Application.Audit;
using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.Honeytokens;

namespace DecoyGuard.Api.Endpoints;

internal static class AuditEndpoints
{
    public static void MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/audit/events", async (
            AuditSource? source,
            DateTimeOffset? fromUtc,
            DateTimeOffset? toUtc,
            int page,
            int pageSize,
            HttpContext httpContext,
            AuthService authService,
            IAuditRepository auditRepository,
            CancellationToken ct) =>
        {
            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            if (session.Role is not (UserRole.Operator or UserRole.Auditor))
            {
                return Results.Forbid();
            }

            var filter = new AuditFilter(
                source,
                fromUtc,
                toUtc,
                page <= 0 ? 1 : page,
                pageSize <= 0 ? 50 : pageSize);

            var result = await auditRepository.QueryEventsAsync(filter, ct);
            return Results.Ok(result);
        });

        app.MapGet("/api/alerts", async (
            AlertStatus? status,
            AlertSeverity? severity,
            int page,
            int pageSize,
            HttpContext httpContext,
            AuthService authService,
            IAuditRepository auditRepository,
            CancellationToken ct) =>
        {
            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            if (session.Role is not (UserRole.Operator or UserRole.Auditor))
            {
                return Results.Forbid();
            }

            var filter = new AlertFilter(
                status,
                severity,
                page <= 0 ? 1 : page,
                pageSize <= 0 ? 50 : pageSize);

            var result = await auditRepository.QueryAlertsAsync(filter, ct);
            return Results.Ok(result);
        });

        app.MapPost("/api/alerts/{id:guid}/acknowledge", async (
            Guid id,
            HttpContext httpContext,
            AuthService authService,
            IAuditRepository auditRepository,
            CancellationToken ct) =>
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

            var now = DateTimeOffset.UtcNow;
            var updated = await auditRepository.AcknowledgeAlertAsync(id, session.UserId, now, ct);
            if (!updated)
            {
                return Results.NotFound(new { message = "Ogohlantirish topilmadi." });
            }

            return Results.Ok(new
            {
                id,
                status = AlertStatus.Acknowledged,
                acknowledgedAt = now,
                acknowledgedBy = session.UserId
            });
        });
    }
}

