using Dapper;
using EnviroMapper.Contracts;
using Npgsql;

namespace EnviroMapper.Ingest;

public sealed class TelemetryStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Writes one row per reading. Returns how many rows were new: 0 means the message was a
    /// duplicate of one already stored (same device, sensor and timestamp).
    /// </summary>
    public async Task<int> SaveAsync(ValidatedTelemetry message, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(
            """
            INSERT INTO readings (time, device_id, mode, sensor, value, message_id)
            SELECT @Time, @DeviceId, @Mode, sensor, value, @MessageId
            FROM unnest(@Sensors, @Values) AS r(sensor, value)
            ON CONFLICT DO NOTHING
            """,
            new
            {
                Time = message.Timestamp.UtcDateTime,
                message.DeviceId,
                message.Mode,
                message.MessageId,
                Sensors = message.Readings.Keys.ToArray(),
                Values = message.Readings.Values.ToArray(),
            });
    }
}
