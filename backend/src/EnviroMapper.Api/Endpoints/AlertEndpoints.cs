using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public static class AlertEndpoints
{
    public static void MapAlertEndpoints(this IEndpointRouteBuilder api)
    {
        var alerts = api.MapGroup("/alerts").WithTags("Alerts");

        // status: "active" (open + acknowledged, default), "open", "acknowledged", "resolved" or "all".
        alerts.MapGet("/", async (string? status, string? deviceId, int? limit, AppDbContext db) =>
        {
            var query = db.Alerts.AsQueryable();
            query = (status ?? "active") switch
            {
                "active" => query.Where(a => a.Status != AlertStatus.Resolved),
                "all" => query,
                var s => query.Where(a => a.Status == s),
            };
            if (!string.IsNullOrEmpty(deviceId))
            {
                query = query.Where(a => a.DeviceId == deviceId);
            }
            var rows = await query.OrderByDescending(a => a.StartedAt).Take(Math.Clamp(limit ?? 200, 1, 1000)).ToListAsync();
            return rows.Select(AlertDto.From);
        });

        alerts.MapPost("/{id:guid}/acknowledge", async (Guid id, HttpContext http, AppDbContext db, TimeProvider time, IHubContext<Telemetry.TelemetryHub> hub) =>
        {
            var alert = await db.Alerts.FindAsync(id);
            if (alert is null)
            {
                return Results.NotFound();
            }
            if (alert.Status == AlertStatus.Open)
            {
                alert.Status = AlertStatus.Acknowledged;
                alert.AcknowledgedAt = time.GetUtcNow();
                alert.AcknowledgedBy = http.User.UserId();
                await db.SaveChangesAsync();
                await hub.Clients.All.SendAsync("alert", AlertDto.From(alert));
            }
            return Results.Ok(AlertDto.From(alert));
        });
    }
}
