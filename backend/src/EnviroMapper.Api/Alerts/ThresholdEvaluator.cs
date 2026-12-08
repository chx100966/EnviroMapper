using System.Globalization;
using EnviroMapper.Api.Data;
using EnviroMapper.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Alerts;

/// <summary>
/// Threshold-based alerting (the baseline the AI anomaly detection is compared against): checks
/// every reading of a validated message against the device's thresholds, opens an alert on the first
/// reading out of range, updates it while readings stay out of range, and resolves it on the first
/// reading back in range.
/// </summary>
public sealed class ThresholdEvaluator(AppDbContext db)
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public sealed record Change(Alert Alert, bool Opened, bool Resolved);

    /// <summary>Pure check of one value against one threshold: (kind, limit) when out of range.</summary>
    public static (string Kind, double Limit)? Violation(Threshold threshold, double value)
    {
        if (!threshold.Enabled)
        {
            return null;
        }
        if (threshold.Max is { } max && value > max)
        {
            return ("above", max);
        }
        if (threshold.Min is { } min && value < min)
        {
            return ("below", min);
        }
        return null;
    }

    public async Task<IReadOnlyList<Change>> EvaluateAsync(ValidatedTelemetry message, CancellationToken cancellationToken)
    {
        var thresholds = await db.Thresholds
            .Where(t => t.DeviceId == message.DeviceId && t.Enabled)
            .ToListAsync(cancellationToken);
        if (thresholds.Count == 0)
        {
            return [];
        }

        var sensors = thresholds.Select(t => t.Sensor).ToList();
        var active = await db.Alerts
            .Where(a => a.DeviceId == message.DeviceId && a.Source == AlertSource.Threshold
                && a.Status != AlertStatus.Resolved && sensors.Contains(a.Sensor))
            .ToListAsync(cancellationToken);

        var changes = new List<Change>();
        foreach (var threshold in thresholds)
        {
            if (!message.Readings.TryGetValue(threshold.Sensor, out var value))
            {
                continue;
            }

            var current = active.FirstOrDefault(a => a.Sensor == threshold.Sensor);
            var violation = Violation(threshold, value);

            if (violation is { } v)
            {
                if (current is null)
                {
                    var unit = SensorCatalog.FindSensor(message.Mode, threshold.Sensor)?.Unit ?? "";
                    var label = SensorCatalog.FindSensor(message.Mode, threshold.Sensor)?.Label ?? threshold.Sensor;
                    var alert = new Alert
                    {
                        DeviceId = message.DeviceId,
                        Sensor = threshold.Sensor,
                        Source = AlertSource.Threshold,
                        Kind = v.Kind,
                        Limit = v.Limit,
                        PeakValue = value,
                        LastValue = value,
                        StartedAt = message.Timestamp,
                        LastSeenAt = message.Timestamp,
                        Message = string.Format(Polish, "{0}: {1:0.##} {2} {3} progu {4:0.##} {2}",
                            label, value, unit, v.Kind == "above" ? "powyżej" : "poniżej", v.Limit).Replace("  ", " "),
                    };
                    db.Alerts.Add(alert);
                    changes.Add(new Change(alert, Opened: true, Resolved: false));
                }
                else if (message.Timestamp > current.LastSeenAt)
                {
                    current.LastValue = value;
                    current.LastSeenAt = message.Timestamp;
                    current.PeakValue = current.Kind == "below" ? Math.Min(current.PeakValue, value) : Math.Max(current.PeakValue, value);
                    changes.Add(new Change(current, Opened: false, Resolved: false));
                }
            }
            else if (current is not null && message.Timestamp > current.LastSeenAt)
            {
                current.Status = AlertStatus.Resolved;
                current.ResolvedAt = message.Timestamp;
                current.LastValue = value;
                changes.Add(new Change(current, Opened: false, Resolved: true));
            }
        }

        if (changes.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return changes;
    }
}
