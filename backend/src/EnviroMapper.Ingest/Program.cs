using EnviroMapper.Contracts;
using EnviroMapper.Ingest;
using Npgsql;

// Telemetry ingest: ingest.telemetry and ingest.ai-results queues -> validation -> TimescaleDB (see IngestWorker).
// Configuration (environment, infra/terraform/services.tf): TELEMETRY_DB_URL, BROKER_URL.
var builder = Host.CreateApplicationBuilder(args);

var telemetryDb = builder.Configuration["TELEMETRY_DB_URL"]
    ?? throw new InvalidOperationException("TELEMETRY_DB_URL is not set");
builder.Services.AddSingleton(NpgsqlDataSource.Create(ConnectionUrls.ToNpgsqlConnectionString(telemetryDb)));
builder.Services.AddSingleton<TelemetryMigrator>();
builder.Services.AddSingleton<TelemetryValidator>();
builder.Services.AddSingleton<TelemetryStore>();
builder.Services.AddSingleton<AiResultValidator>();
builder.Services.AddSingleton<AiResultStore>();
builder.Services.AddHostedService<IngestWorker>();

builder.Build().Run();
