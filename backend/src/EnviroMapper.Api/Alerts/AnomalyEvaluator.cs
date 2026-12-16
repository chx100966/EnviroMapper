using System.Globalization;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Alerts;

/// <summary>
/// AI alerts (source "ai"), the counterpart of the threshold alerts the thesis compares them with:
/// the first anomaly verdict for a sensor of a registered device opens an alert, later anomalies
/// update it, the first normal verdict resolves it. PeakValue is the reading with the highest
/// anomaly score of the episode and Limit that score (0-1); LastValue is the latest reading.
/// </summary>
public sealed class AnomalyEvaluator(AppDbContext db, TelemetryQueries telemetry, ILogger<AnomalyEvaluator> logger)
{
    public const string Kind = "anomaly";

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    /// <summary>Pure episode step for one finding; changes <paramref name="current"/> in place. Null: nothing to do.</summary>
    public static ThresholdEvaluator.Change? Step(Alert? current, ValidatedAiResult result, AiFinding finding, double reading)
    {
        if (current is not null && result.Timestamp <= current.LastSeenAt)
        {
            return null;
        }

        if (finding.IsAnomaly == true)
        {
            var score = finding.Score ?? 0;
            if (current is null)
            {
                var sensor = SensorCatalog.FindSensor(result.Mode, finding.Sensor);
                var alert = new Alert
                {
                    DeviceId = result.DeviceId,
                    Sensor = finding.Sensor,
                    Source = AlertSource.Ai,
                    Kind = Kind,
                    Limit = score,
                    PeakValue = reading,
                    LastValue = reading,
                    StartedAt = result.Timestamp,
                    LastSeenAt = result.Timestamp,
                    Message = string.Format(Polish, "{0}: anomalia przy {1:0.##} {2} (model {3}, wynik {4:0.00})",
                        sensor?.Label ?? finding.Sensor, reading, sensor?.Unit ?? "", result.Model, score).Replace("  ", " "),
                };
                return new ThresholdEvaluator.Change(alert, Opened: true, Resolved: false);
            }

            if (score > (current.Limit ?? 0))
            {
                current.Limit = score;
                current.PeakValue = reading;
            }
            current.LastValue = reading;
            current.LastSeenAt = result.Timestamp;
            return new ThresholdEvaluator.Change(current, Opened: false, Resolved: false);
        }

        if (current is null)
        {
            return null;
        }
        current.Status = AlertStatus.Resolved;
        current.ResolvedAt = result.Timestamp;
        current.LastSeenAt = result.Timestamp;
        current.LastValue = reading;
        return new ThresholdEvaluator.Change(current, Opened: false, Resolved: true);
    }

    public async Task<IReadOnlyList<ThresholdEvaluator.Change>> EvaluateAsync(ValidatedAiResult result, CancellationToken cancellationToken)
    {
        var findings = result.Results.Where(f => f.Kind == AiFinding.Anomaly).ToList();
        if (findings.Count == 0 || !await db.Devices.AnyAsync(d => d.Id == result.DeviceId, cancellationToken))
        {
            return [];
        }

        var readings = await telemetry.ValuesAtAsync(result.DeviceId, result.Timestamp);
        var sensors = findings.Select(f => f.Sensor).ToList();
        var active = await db.Alerts
            .Where(a => a.DeviceId == result.DeviceId && a.Source == AlertSource.Ai
                && a.Status != AlertStatus.Resolved && sensors.Contains(a.Sensor))
            .ToListAsync(cancellationToken);

        var changes = new List<ThresholdEvaluator.Change>();
        foreach (var finding in findings)
        {
            if (!readings.TryGetValue(finding.Sensor, out var reading))
            {
                logger.LogWarning("No reading of {Device}/{Sensor} at {Time} for an AI result", result.DeviceId, finding.Sensor, result.Timestamp);
                continue;
            }
            var change = Step(active.FirstOrDefault(a => a.Sensor == finding.Sensor), result, finding, reading);
            if (change is null)
            {
                continue;
            }
            if (change.Opened)
            {
                db.Alerts.Add(change.Alert);
            }
            changes.Add(change);
        }

        if (changes.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        return changes;
    }
}
