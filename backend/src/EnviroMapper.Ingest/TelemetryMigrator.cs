using System.Reflection;
using Dapper;
using Npgsql;

namespace EnviroMapper.Ingest;

/// <summary>
/// Applies db/telemetry/migrations/*.sql (embedded resources) in name order, each once and in its
/// own transaction, recorded in schema_migrations. An advisory lock keeps two instances from
/// migrating at the same time.
/// </summary>
public sealed class TelemetryMigrator(NpgsqlDataSource dataSource, ILogger<TelemetryMigrator> logger)
{
    private const long LockId = 0x456e7669726f; // arbitrary, fixed

    public static IReadOnlyList<(string Name, string Sql)> LoadMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith("migrations.", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
                return (n["migrations.".Length..], reader.ReadToEnd());
            })
            .ToList();
    }

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync("SELECT pg_advisory_lock(@LockId)", new { LockId });
        try
        {
            await connection.ExecuteAsync(
                """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    name       text PRIMARY KEY,
                    applied_at timestamptz NOT NULL DEFAULT now()
                )
                """);
            var applied = (await connection.QueryAsync<string>("SELECT name FROM schema_migrations")).ToHashSet();

            foreach (var (name, sql) in LoadMigrations().Where(m => !applied.Contains(m.Name)))
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await connection.ExecuteAsync(sql, transaction: transaction);
                await connection.ExecuteAsync(
                    "INSERT INTO schema_migrations (name) VALUES (@name)", new { name }, transaction);
                await transaction.CommitAsync(cancellationToken);
                logger.LogInformation("Applied telemetry migration {Name}", name);
            }
        }
        finally
        {
            await connection.ExecuteAsync("SELECT pg_advisory_unlock(@LockId)", new { LockId });
        }
    }
}
