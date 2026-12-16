namespace EnviroMapper.Contracts;

/// <summary>One sensor finding of an AI result (schemas/ai/v1.schema.json).</summary>
/// <param name="Kind">"anomaly" (Score, IsAnomaly set) or "prediction" (Value, TargetTime set).</param>
public sealed record AiFinding(
    string Sensor, string Kind, double? Score, bool? IsAnomaly, double? Value, DateTimeOffset? TargetTime)
{
    public const string Anomaly = "anomaly";
    public const string Prediction = "prediction";
}

/// <summary>
/// An AI result message after the ingest service validated it against schemas/ai/v1.schema.json and
/// stored it. Ingest publishes it to <see cref="Messaging.ValidatedAiResultsExchange"/>.
/// </summary>
public sealed record ValidatedAiResult(
    Guid MessageId,
    string DeviceId,
    string Mode,
    DateTimeOffset Timestamp,
    string Model,
    IReadOnlyList<AiFinding> Results);
