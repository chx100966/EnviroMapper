using System.Text.Json;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;
using EnviroMapper.Ingest;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace EnviroMapper.Tests;

/// <summary>
/// A test that needs a TimescaleDB database, given as TEST_TELEMETRY_DB_URL (postgresql://...);
/// skipped when it is not set. CI runs one as a service container (.github/workflows/ci.yml).
/// </summary>
public sealed class TelemetryDbFactAttribute : FactAttribute
{
    public static string? Url => Environment.GetEnvironmentVariable("TEST_TELEMETRY_DB_URL");

    public TelemetryDbFactAttribute()
    {
        if (string.IsNullOrEmpty(Url))
        {
            Skip = "TEST_TELEMETRY_DB_URL is not set";
        }
    }
}

/// <summary>The contracts between the modules: schema, broker message, and both databases.</summary>
public class ContractTests
{
    [Fact]
    public void App_db_model_matches_the_migrations()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=unused")
            .UseSnakeCaseNamingConvention()
            .Options);

        Assert.False(db.Database.HasPendingModelChanges(), "The EF model changed: add a migration (backend/README.md).");
    }

    [Fact]
    public void Validated_message_uses_the_field_names_of_the_telemetry_schema()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "schemas", "telemetry", "v1.schema.json")));
        var schemaFields = schema.RootElement.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
        var message = new ValidatedTelemetry(Guid.NewGuid(), "d1", "weather", DateTimeOffset.UtcNow, new Dictionary<string, double> { ["temperature"] = 1 });

        // Serialized the way the ingest service publishes it to telemetry.validated.
        var json = JsonSerializer.SerializeToElement(message, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.All(json.EnumerateObject(), field => Assert.Contains(field.Name, schemaFields));
    }

    [TelemetryDbFact]
    public async Task Api_reads_what_ingest_writes()
    {
        await using var dataSource = await MigratedTelemetryDbAsync();
        var deviceId = "test-" + Guid.NewGuid().ToString("N")[..12];
        // Whole milliseconds: what the schema's date-time carries and timestamptz keeps exactly.
        var time = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds());
        var message = new ValidatedTelemetry(Guid.NewGuid(), deviceId, "weather", time,
            new Dictionary<string, double> { ["temperature"] = 21.5, ["pressure"] = 1013.2 });
        var store = new TelemetryStore(dataSource);

        Assert.Equal(2, await store.SaveAsync(message, CancellationToken.None));
        Assert.Equal(0, await store.SaveAsync(message with { MessageId = Guid.NewGuid() }, CancellationToken.None));

        var queries = new TelemetryQueries(new TelemetryDataSource(dataSource));
        var latest = await queries.LatestAsync(TimeSpan.FromHours(1), deviceId);
        Assert.Equal(
            [("pressure", 1013.2, time), ("temperature", 21.5, time)],
            latest.Select(r => (r.Sensor, r.Value, r.Time)).OrderBy(r => r.Sensor));
        Assert.All(latest, r => Assert.Equal("weather", r.Mode));

        Assert.Contains(await queries.SeenDevicesAsync(TimeSpan.FromHours(1)), d => d.DeviceId == deviceId && d.Mode == "weather");

        var readings = await queries.SeriesAsync(deviceId, time.AddMinutes(-1), time.AddMinutes(1), "temperature");
        var point = Assert.Single(Assert.Single(readings.Series).Points);
        Assert.Equal((21.5, 21.5, 21.5), (point.Avg, point.Min, point.Max));

        Assert.True(await queries.PingAsync(CancellationToken.None));
    }

    [TelemetryDbFact]
    public async Task Ingest_stores_ai_results_once()
    {
        await using var dataSource = await MigratedTelemetryDbAsync();
        var time = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds());
        var result = new ValidatedAiResult(Guid.NewGuid(), "test-" + Guid.NewGuid().ToString("N")[..12], "weather", time, "test@1",
        [
            new AiFinding("temperature", "anomaly", 0.9, true, null, null),
            new AiFinding("temperature", "prediction", null, null, 12.5, time.AddHours(1)),
        ]);
        var store = new AiResultStore(dataSource);

        Assert.Equal(2, await store.SaveAsync(result, CancellationToken.None));
        Assert.Equal(0, await store.SaveAsync(result with { MessageId = Guid.NewGuid() }, CancellationToken.None));
    }

    [TelemetryDbFact]
    public async Task Telemetry_migrations_can_run_again()
    {
        await using var dataSource = await MigratedTelemetryDbAsync();

        await new TelemetryMigrator(dataSource, NullLogger<TelemetryMigrator>.Instance).MigrateAsync(CancellationToken.None);
    }

    internal static async Task<NpgsqlDataSource> MigratedTelemetryDbAsync()
    {
        var dataSource = NpgsqlDataSource.Create(ConnectionUrls.ToNpgsqlConnectionString(TelemetryDbFactAttribute.Url!));
        await new TelemetryMigrator(dataSource, NullLogger<TelemetryMigrator>.Instance).MigrateAsync(CancellationToken.None);
        return dataSource;
    }
}
