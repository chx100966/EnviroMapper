namespace EnviroMapper.Contracts;

/// <summary>
/// One device message after the ingest service validated it against schemas/telemetry/v1.schema.json
/// and stored it. Ingest publishes it to <see cref="Messaging.ValidatedTelemetryExchange"/>, so
/// consumers (the API's live feed and alerting, later the AI service) only ever see valid data.
/// </summary>
public sealed record ValidatedTelemetry(
    Guid MessageId,
    string DeviceId,
    string Mode,
    DateTimeOffset Timestamp,
    IReadOnlyDictionary<string, double> Readings);

public static class Messaging
{
    /// <summary>Topic exchange with the validated readings; routing key <c>&lt;mode&gt;.&lt;deviceId&gt;</c>.</summary>
    public const string ValidatedTelemetryExchange = "telemetry.validated";

    /// <summary>Queue the broker fills with the raw device messages (broker/definitions.template.json).</summary>
    public const string IngestQueue = "ingest.telemetry";

    /// <summary>Topic exchange the AI service publishes its results to; routing key <c>&lt;mode&gt;.&lt;deviceId&gt;</c>.</summary>
    public const string AiResultsExchange = "ai.results";

    /// <summary>Queue of <see cref="AiResultsExchange"/> the ingest service consumes.</summary>
    public const string AiIngestQueue = "ingest.ai-results";

    /// <summary>Topic exchange with the validated, stored AI results; routing key <c>&lt;mode&gt;.&lt;deviceId&gt;</c>.</summary>
    public const string ValidatedAiResultsExchange = "ai.validated";

    /// <summary>Exchange (and queue) of the messages the services reject (broker/definitions.template.json).</summary>
    public const string DeadLetterExchange = "dead-letter";
}
