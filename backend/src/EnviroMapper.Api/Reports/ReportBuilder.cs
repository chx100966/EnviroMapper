using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;

namespace EnviroMapper.Api.Reports;

public sealed record SensorSummary(string Sensor, string Label, string Unit, long Count, double Avg, double Min, double Max);

/// <summary>Alerts that started in the period: all, by source, and how many of them are still not resolved.</summary>
public sealed record AlertCounts(int Total, int Threshold, int Ai, int Open);

public sealed record DeviceReport(string Id, string Name, string? Location, IReadOnlyList<SensorSummary> Sensors, AlertCounts Alerts);

/// <summary>Report of one mode for a period: per device and per sensor statistics and alert counts.</summary>
public sealed record ModeReport(
    string Mode,
    string Label,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<DeviceReport> Devices,
    IReadOnlyList<SensorSummary> Sensors,
    AlertCounts Alerts);

public static class ReportBuilder
{
    /// <summary>
    /// Puts the report together from the registered devices of the mode, the reading statistics per
    /// device and sensor, and the alerts that started in the period. Pure, so it is tested directly.
    /// </summary>
    public static ModeReport Build(
        string mode, DateTimeOffset from, DateTimeOffset to,
        IReadOnlyList<Device> devices, IReadOnlyList<SensorStats> stats, IReadOnlyList<Alert> alerts)
    {
        var known = devices.Select(d => d.Id).ToHashSet();
        var ownStats = stats.Where(s => known.Contains(s.DeviceId)).ToList();
        var ownAlerts = alerts.Where(a => known.Contains(a.DeviceId)).ToList();

        var deviceReports = devices
            .OrderBy(d => d.Name, StringComparer.CurrentCulture)
            .Select(d => new DeviceReport(
                d.Id,
                d.Name,
                d.Location,
                Summarise(mode, ownStats.Where(s => s.DeviceId == d.Id)),
                Count(ownAlerts.Where(a => a.DeviceId == d.Id))))
            .ToList();

        return new ModeReport(
            mode, SensorCatalog.FindMode(mode)?.Label ?? mode, from, to,
            deviceReports, Summarise(mode, ownStats), Count(ownAlerts));
    }

    /// <summary>One summary per sensor; the mean is weighted by the number of readings.</summary>
    private static List<SensorSummary> Summarise(string mode, IEnumerable<SensorStats> stats) =>
        stats
            .GroupBy(s => s.Sensor)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var info = SensorCatalog.FindSensor(mode, g.Key);
                var count = g.Sum(s => s.Count);
                return new SensorSummary(
                    g.Key, info?.Label ?? g.Key, info?.Unit ?? "", count,
                    g.Sum(s => s.Avg * s.Count) / count, g.Min(s => s.Min), g.Max(s => s.Max));
            })
            .ToList();

    private static AlertCounts Count(IEnumerable<Alert> alerts)
    {
        var list = alerts.ToList();
        return new AlertCounts(
            list.Count,
            list.Count(a => a.Source == AlertSource.Threshold),
            list.Count(a => a.Source == AlertSource.Ai),
            list.Count(a => a.Status != AlertStatus.Resolved));
    }
}
