using System.Globalization;
using System.Text.Json;
using EnviroMapper.Contracts;
using Json.Schema;

namespace EnviroMapper.Ingest;

/// <summary>
/// Checks one AI result message against schemas/ai/v1.schema.json (built into the assembly) and that
/// every sensor belongs to the message's mode.
/// </summary>
public sealed class AiResultValidator
{
    private readonly JsonSchema _schema = EmbeddedSchemas.Load("ai.v1.schema.json");

    public ValidationOutcome<ValidatedAiResult> Validate(ReadOnlySpan<byte> body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body.ToArray());
        }
        catch (JsonException e)
        {
            return ValidationOutcome<ValidatedAiResult>.Invalid($"not JSON: {e.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            var result = _schema.Evaluate(root, EmbeddedSchemas.Options);
            if (!result.IsValid)
            {
                return ValidationOutcome<ValidatedAiResult>.Invalid("schema: " + EmbeddedSchemas.DescribeErrors(result));
            }

            var mode = root.GetProperty("mode").GetString()!;
            var findings = new List<AiFinding>();
            foreach (var item in root.GetProperty("results").EnumerateArray())
            {
                var sensor = item.GetProperty("sensor").GetString()!;
                if (SensorCatalog.FindSensor(mode, sensor) is null)
                {
                    return ValidationOutcome<ValidatedAiResult>.Invalid($"sensor '{sensor}' is not a sensor of mode {mode}");
                }
                var kind = item.GetProperty("kind").GetString()!;
                findings.Add(kind == AiFinding.Anomaly
                    ? new AiFinding(sensor, kind, item.GetProperty("score").GetDouble(), item.GetProperty("isAnomaly").GetBoolean(), null, null)
                    : new AiFinding(sensor, kind, null, null, item.GetProperty("value").GetDouble(), ParseTime(item.GetProperty("targetTime"))));
            }

            return new ValidationOutcome<ValidatedAiResult>(
                new ValidatedAiResult(
                    root.GetProperty("messageId").GetGuid(),
                    root.GetProperty("deviceId").GetString()!,
                    mode,
                    ParseTime(root.GetProperty("timestamp")),
                    root.GetProperty("model").GetString()!,
                    findings),
                null);
        }
    }

    private static DateTimeOffset ParseTime(JsonElement value) =>
        DateTimeOffset.Parse(value.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
