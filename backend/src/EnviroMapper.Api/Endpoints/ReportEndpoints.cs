using EnviroMapper.Api.Data;
using EnviroMapper.Api.Reports;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public static class ReportEndpoints
{
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(366);

    public static void MapReportEndpoints(this IEndpointRouteBuilder api)
    {
        // Report of one mode (agriculture, industry, weather) for a period, default the last 7 days.
        api.MapGet("/reports/{mode}", async (string mode, DateTimeOffset? from, DateTimeOffset? to, AppDbContext db, TelemetryQueries telemetry) =>
        {
            if (SensorCatalog.FindMode(mode) is null)
            {
                return Results.NotFound();
            }
            var end = to ?? DateTimeOffset.UtcNow;
            var start = from ?? end.AddDays(-7);
            if (start >= end || end - start > MaxRange)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["from"] = [$"Zakres musi być dodatni i nie dłuższy niż {MaxRange.TotalDays:0} dni."],
                });
            }

            var devices = await db.Devices.Where(d => d.Mode == mode).ToListAsync();
            var ids = devices.Select(d => d.Id).ToList();
            var alerts = await db.Alerts
                .Where(a => ids.Contains(a.DeviceId) && a.StartedAt >= start && a.StartedAt < end)
                .ToListAsync();
            var stats = await telemetry.StatsAsync(mode, start, end);
            return Results.Ok(ReportBuilder.Build(mode, start, end, devices, stats, alerts));
        }).WithTags("Reports");
    }
}
