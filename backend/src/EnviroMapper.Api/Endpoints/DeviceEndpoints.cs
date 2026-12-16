using System.Text.RegularExpressions;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public static partial class DeviceEndpoints
{
    /// <summary>Readings older than this do not count as "latest" (device shown as offline).</summary>
    private static readonly TimeSpan LatestWindow = TimeSpan.FromDays(1);

    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(90);

    // Same rule as deviceId in schemas/telemetry/v1.schema.json.
    [GeneratedRegex("^[a-z0-9][a-z0-9._:-]{0,127}$")]
    private static partial Regex DeviceIdPattern();

    public static void MapDeviceEndpoints(this IEndpointRouteBuilder api)
    {
        var devices = api.MapGroup("/devices").WithTags("Devices");

        devices.MapGet("/", async (AppDbContext db, TelemetryQueries telemetry) =>
        {
            var list = await db.Devices.OrderBy(d => d.Mode).ThenBy(d => d.Name).ToListAsync();
            var latest = (await telemetry.LatestAsync(LatestWindow)).ToLookup(r => r.DeviceId);
            var alerts = await ActiveAlertCountsAsync(db);
            return list.Select(d => ToDto(d, latest[d.Id].ToList(), alerts.GetValueOrDefault(d.Id)));
        });

        // Devices that send telemetry but are not registered yet - for the admin's "add device" list.
        devices.MapGet("/discovered", async (AppDbContext db, TelemetryQueries telemetry) =>
        {
            var known = (await db.Devices.Select(d => d.Id).ToListAsync()).ToHashSet();
            return (await telemetry.SeenDevicesAsync(TimeSpan.FromDays(7))).Where(s => !known.Contains(s.DeviceId));
        }).RequireAuthorization(Policies.Admin);

        devices.MapGet("/{id}", async (string id, AppDbContext db, TelemetryQueries telemetry) =>
        {
            var device = await db.Devices.FindAsync(id);
            if (device is null)
            {
                return Results.NotFound();
            }
            var latest = await telemetry.LatestAsync(LatestWindow, id);
            var alerts = await ActiveAlertCountsAsync(db, id);
            return Results.Ok(ToDto(device, latest, alerts.GetValueOrDefault(id)));
        });

        devices.MapPost("/", async (DeviceRequest request, AppDbContext db) =>
        {
            var errors = Validate(request, isNew: true);
            if (errors.Count == 0 && await db.Devices.AnyAsync(d => d.Id == request.Id))
            {
                errors["id"] = ["Urządzenie o tym ID już istnieje."];
            }
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var device = new Device { Id = request.Id, Name = request.Name.Trim(), Mode = request.Mode };
            Apply(device, request);
            db.Devices.Add(device);
            await db.SaveChangesAsync();
            return Results.Created($"/api/devices/{device.Id}", ToDto(device, [], 0));
        }).RequireAuthorization(Policies.Admin);

        devices.MapPut("/{id}", async (string id, DeviceRequest request, AppDbContext db) =>
        {
            var device = await db.Devices.FindAsync(id);
            if (device is null)
            {
                return Results.NotFound();
            }
            var errors = Validate(request with { Id = id, Mode = device.Mode }, isNew: false);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }
            Apply(device, request);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization(Policies.Admin);

        devices.MapDelete("/{id}", DeleteAsync).RequireAuthorization(Policies.Admin);

        devices.MapGet("/{id}/readings", async (string id, DateTimeOffset? from, DateTimeOffset? to, string? sensor, TelemetryQueries telemetry) =>
        {
            var (start, end, error) = Range(from, to);
            return error ?? Results.Ok(await telemetry.SeriesAsync(id, start, end, sensor));
        });

        // AI results: readings a model flagged as anomalies and forecasts for the range (schemas/ai).
        devices.MapGet("/{id}/ai", async (string id, DateTimeOffset? from, DateTimeOffset? to, string? sensor, TelemetryQueries telemetry) =>
        {
            var (start, end, error) = Range(from, to);
            return error ?? Results.Ok(await telemetry.AiResultsAsync(id, start, end, sensor));
        });

        devices.MapGet("/{id}/thresholds", async (string id, AppDbContext db) =>
            await db.Devices.AnyAsync(d => d.Id == id)
                ? Results.Ok((await db.Thresholds.Where(t => t.DeviceId == id).OrderBy(t => t.Sensor).ToListAsync()).Select(ThresholdDto.From))
                : Results.NotFound());

        // Replaces the device's thresholds with the given list. Active alerts of sensors whose
        // threshold is removed or disabled are resolved, since nothing would resolve them otherwise.
        devices.MapPut("/{id}/thresholds", async (string id, List<ThresholdDto> request, AppDbContext db, TimeProvider time) =>
        {
            var device = await db.Devices.Include(d => d.Thresholds).SingleOrDefaultAsync(d => d.Id == id);
            if (device is null)
            {
                return Results.NotFound();
            }

            var errors = new Dictionary<string, string[]>();
            foreach (var (t, i) in request.Select((t, i) => (t, i)))
            {
                var info = SensorCatalog.FindSensor(device.Mode, t.Sensor);
                if (info is null)
                {
                    errors[$"[{i}].sensor"] = [$"Tryb {device.Mode} nie ma czujnika '{t.Sensor}'."];
                }
                else if (t.Min is null && t.Max is null)
                {
                    errors[$"[{i}]"] = ["Podaj wartość minimalną, maksymalną lub obie."];
                }
                else if (t.Min is { } min && t.Max is { } max && min >= max)
                {
                    errors[$"[{i}]"] = ["Minimum musi być mniejsze od maksimum."];
                }
            }
            if (request.Select(t => t.Sensor).Distinct().Count() != request.Count)
            {
                errors["sensor"] = ["Każdy czujnik może mieć tylko jeden próg."];
            }
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            // Added explicitly: entities with a key already set, attached through the navigation,
            // would be taken for existing rows and updated instead of inserted.
            var replacement = request
                .Select(t => new Threshold { DeviceId = id, Sensor = t.Sensor, Min = t.Min, Max = t.Max, Enabled = t.Enabled })
                .ToList();
            var stillChecked = request.Where(t => t.Enabled).Select(t => t.Sensor).ToList();
            var now = time.GetUtcNow();

            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Thresholds.RemoveRange(device.Thresholds);
            await db.SaveChangesAsync();
            db.Thresholds.AddRange(replacement);
            await db.SaveChangesAsync();
            await db.Alerts
                .Where(a => a.DeviceId == id && a.Source == AlertSource.Threshold && a.Status != AlertStatus.Resolved
                    && !stillChecked.Contains(a.Sensor))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AlertStatus.Resolved).SetProperty(a => a.ResolvedAt, now));
            await transaction.CommitAsync();

            return Results.Ok(replacement.OrderBy(t => t.Sensor).Select(ThresholdDto.From));
        }).RequireAuthorization(Policies.Admin);
    }

    /// <summary>
    /// Deletes a device with its thresholds. Its active alerts are resolved: with the device gone
    /// nothing would ever resolve them, and they would come back as active if it is registered again.
    /// The alerts themselves stay, as history.
    /// </summary>
    public static async Task<IResult> DeleteAsync(string id, AppDbContext db, TimeProvider time)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var deleted = await db.Devices.Where(d => d.Id == id).ExecuteDeleteAsync();
        if (deleted == 0)
        {
            return Results.NotFound();
        }
        await db.Alerts
            .Where(a => a.DeviceId == id && a.Status != AlertStatus.Resolved)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AlertStatus.Resolved).SetProperty(a => a.ResolvedAt, now));
        await transaction.CommitAsync();
        return Results.NoContent();
    }

    /// <summary>The time range of a query: the last 6 hours by default, positive and at most <see cref="MaxRange"/>.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End, IResult? Error) Range(DateTimeOffset? from, DateTimeOffset? to)
    {
        var end = to ?? DateTimeOffset.UtcNow;
        var start = from ?? end.AddHours(-6);
        IResult? error = start >= end || end - start > MaxRange
            ? Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["from"] = [$"Zakres musi być dodatni i nie dłuższy niż {MaxRange.TotalDays:0} dni."],
            })
            : null;
        return (start, end, error);
    }

    private static Dictionary<string, string[]> Validate(DeviceRequest request, bool isNew)
    {
        var errors = new Dictionary<string, string[]>();
        if (isNew && !DeviceIdPattern().IsMatch(request.Id ?? ""))
        {
            errors["id"] = ["ID: małe litery, cyfry i . _ : - (do 128 znaków), jak deviceId w telemetrii."];
        }
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 128)
        {
            errors["name"] = ["Podaj nazwę (do 128 znaków)."];
        }
        if (SensorCatalog.FindMode(request.Mode ?? "") is null)
        {
            errors["mode"] = ["Tryb: agriculture, industry lub weather."];
        }
        if (request.Latitude is < -90 or > 90)
        {
            errors["latitude"] = ["Szerokość geograficzna: od -90 do 90."];
        }
        if (request.Longitude is < -180 or > 180)
        {
            errors["longitude"] = ["Długość geograficzna: od -180 do 180."];
        }
        if (request.Location is { Length: > 256 })
        {
            errors["location"] = ["Lokalizacja: do 256 znaków."];
        }
        return errors;
    }

    private static void Apply(Device device, DeviceRequest request)
    {
        device.Name = request.Name.Trim();
        device.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
        device.Latitude = request.Latitude;
        device.Longitude = request.Longitude;
        device.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
    }

    private static async Task<Dictionary<string, int>> ActiveAlertCountsAsync(AppDbContext db, string? deviceId = null) =>
        await db.Alerts
            .Where(a => a.Status != AlertStatus.Resolved && (deviceId == null || a.DeviceId == deviceId))
            .GroupBy(a => a.DeviceId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

    private static DeviceDto ToDto(Device d, IReadOnlyList<LatestReading> latest, int activeAlerts) => new(
        d.Id, d.Name, d.Mode, d.Location, d.Latitude, d.Longitude, d.Description, d.CreatedAt,
        latest.Count > 0 ? latest.Max(r => r.Time) : null, latest, activeAlerts);
}
