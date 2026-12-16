using Dapper;
using EnviroMapper.Contracts;
using Npgsql;

namespace EnviroMapper.Ingest;

public sealed class AiResultStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Writes one ai_results row per finding (db/telemetry/migrations/0002_ai_results.sql). Returns
    /// how many rows were new: 0 means the same model already reported on that reading.
    /// </summary>
    public async Task<int> SaveAsync(ValidatedAiResult result, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(
            """
            INSERT INTO ai_results (time, device_id, mode, sensor, model, kind, score, is_anomaly, predicted, target_time, message_id)
            SELECT @Time, @DeviceId, @Mode, f.sensor, @Model, f.kind, f.score, f.is_anomaly, f.predicted, f.target_time, @MessageId
            FROM unnest(@Sensors, @Kinds, @Scores, @IsAnomaly, @Predicted, @TargetTimes)
                AS f(sensor, kind, score, is_anomaly, predicted, target_time)
            ON CONFLICT DO NOTHING
            """,
            new
            {
                Time = result.Timestamp.UtcDateTime,
                result.DeviceId,
                result.Mode,
                result.Model,
                result.MessageId,
                Sensors = result.Results.Select(f => f.Sensor).ToArray(),
                Kinds = result.Results.Select(f => f.Kind).ToArray(),
                Scores = result.Results.Select(f => f.Score).ToArray(),
                IsAnomaly = result.Results.Select(f => f.IsAnomaly).ToArray(),
                Predicted = result.Results.Select(f => f.Value).ToArray(),
                TargetTimes = result.Results.Select(f => f.TargetTime?.UtcDateTime).ToArray(),
            });
    }
}
