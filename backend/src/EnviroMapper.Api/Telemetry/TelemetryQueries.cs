using Dapper;
using Npgsql;

namespace EnviroMapper.Api.Telemetry;

public sealed record LatestReading(string DeviceId, string Mode, string Sensor, double Value, DateTimeOffset Time);

public sealed record SeenDevice(string DeviceId, string Mode, DateTimeOffset LastSeen);

public sealed record SeriesPoint(DateTimeOffset Time, double Avg, double Min, double Max);

public sealed record SensorSeries(string Sensor, IReadOnlyList<SeriesPoint> Points);

public sealed record SensorStats(string DeviceId, string Sensor, long Count, double Avg, double Min, double Max);

public sealed record ReadingsResult(DateTimeOffset From, DateTimeOffset To, int BucketSeconds, IReadOnlyList<SensorSeries> Series);

/// <summary>Read-only queries on enviromapper_telemetry (readings hypertable, db/telemetry/migrations).</summary>
public sealed class TelemetryQueries(TelemetryDataSource source)
{
    /// <summary>Most points one series returns; the bucket grows with the time range to stay under it.</summary>
    public const int MaxPoints = 500;

    private static readonly int[] NiceBuckets = [15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400];

    public static int BucketSecondsFor(TimeSpan range)
    {
        var wanted = range.TotalSeconds / MaxPoints;
        foreach (var bucket in NiceBuckets)
        {
            if (bucket >= wanted)
            {
                return bucket;
            }
        }
        return NiceBuckets[^1];
    }

    /// <summary>Last value of every sensor of every device that reported within <paramref name="window"/>.</summary>
    public async Task<IReadOnlyList<LatestReading>> LatestAsync(TimeSpan window, string? deviceId = null)
    {
        await using var connection = await source.DataSource.OpenConnectionAsync();
        var rows = await connection.QueryAsync<LatestRow>(
            """
            SELECT DISTINCT ON (device_id, sensor) device_id, mode, sensor, value, time
            FROM readings
            WHERE time > now() - @Window AND (@DeviceId::text IS NULL OR device_id = @DeviceId)
            ORDER BY device_id, sensor, time DESC
            """,
            new { Window = window, DeviceId = deviceId });
        return rows.Select(r => new LatestReading(r.device_id, r.mode, r.sensor, r.value, ToUtc(r.time))).ToList();
    }

    /// <summary>Devices that sent readings within <paramref name="window"/>, registered or not.</summary>
    public async Task<IReadOnlyList<SeenDevice>> SeenDevicesAsync(TimeSpan window)
    {
        await using var connection = await source.DataSource.OpenConnectionAsync();
        var rows = await connection.QueryAsync<SeenRow>(
            """
            SELECT device_id, max(mode) AS mode, max(time) AS last_seen
            FROM readings
            WHERE time > now() - @Window
            GROUP BY device_id
            ORDER BY device_id
            """,
            new { Window = window });
        return rows.Select(r => new SeenDevice(r.device_id, r.mode, ToUtc(r.last_seen))).ToList();
    }

    /// <summary>Readings of one device, averaged (with min/max) into buckets sized to the range.</summary>
    public async Task<ReadingsResult> SeriesAsync(string deviceId, DateTimeOffset from, DateTimeOffset to, string? sensor)
    {
        var bucket = BucketSecondsFor(to - from);
        await using var connection = await source.DataSource.OpenConnectionAsync();
        var rows = await connection.QueryAsync<SeriesRow>(
            """
            SELECT sensor, time_bucket(make_interval(secs => @Bucket), time) AS bucket,
                   avg(value) AS avg, min(value) AS min, max(value) AS max
            FROM readings
            WHERE device_id = @DeviceId AND time >= @From AND time < @To
              AND (@Sensor::text IS NULL OR sensor = @Sensor)
            GROUP BY sensor, bucket
            ORDER BY sensor, bucket
            """,
            new { Bucket = (double)bucket, DeviceId = deviceId, From = from.UtcDateTime, To = to.UtcDateTime, Sensor = sensor });

        var series = rows
            .GroupBy(r => r.sensor)
            .Select(g => new SensorSeries(g.Key, g.Select(r => new SeriesPoint(ToUtc(r.bucket), r.avg, r.min, r.max)).ToList()))
            .ToList();
        return new ReadingsResult(from, to, bucket, series);
    }

    /// <summary>Count, mean, min and max of every sensor of every device of one mode within the range.</summary>
    public async Task<IReadOnlyList<SensorStats>> StatsAsync(string mode, DateTimeOffset from, DateTimeOffset to)
    {
        await using var connection = await source.DataSource.OpenConnectionAsync();
        var rows = await connection.QueryAsync<SensorStats>(
            """
            SELECT device_id AS DeviceId, sensor AS Sensor, count(*) AS Count,
                   avg(value) AS Avg, min(value) AS Min, max(value) AS Max
            FROM readings
            WHERE mode = @Mode AND time >= @From AND time < @To
            GROUP BY device_id, sensor
            """,
            new { Mode = mode, From = from.UtcDateTime, To = to.UtcDateTime });
        return rows.ToList();
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await source.DataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>("SELECT 1") == 1;
    }

    private static DateTimeOffset ToUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    // Dapper maps by column name; snake_case to match SQL.
#pragma warning disable IDE1006
    private sealed record LatestRow(string device_id, string mode, string sensor, double value, DateTime time);
    private sealed record SeenRow(string device_id, string mode, DateTime last_seen);
    private sealed record SeriesRow(string sensor, DateTime bucket, double avg, double min, double max);
#pragma warning restore IDE1006
}

/// <summary>Wrapper so the telemetry data source is not confused with any other NpgsqlDataSource.</summary>
public sealed class TelemetryDataSource(NpgsqlDataSource dataSource) : IAsyncDisposable
{
    public NpgsqlDataSource DataSource { get; } = dataSource;
    public ValueTask DisposeAsync() => DataSource.DisposeAsync();
}
