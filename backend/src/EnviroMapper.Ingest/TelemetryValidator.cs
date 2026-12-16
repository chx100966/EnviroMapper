using System.Globalization;
using System.Reflection;
using System.Text.Json;
using EnviroMapper.Contracts;
using Json.Schema;

namespace EnviroMapper.Ingest;

public sealed record ValidationOutcome<T>(T? Message, string? Error) where T : class
{
    public bool IsValid => Message is not null;
    public static ValidationOutcome<T> Invalid(string error) => new(null, error);
}

/// <summary>JSON schemas built into the assembly (see the .csproj) and their error messages.</summary>
public static class EmbeddedSchemas
{
    public static readonly EvaluationOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        RequireFormatValidation = true,
    };

    public static JsonSchema Load(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"{resourceName} is not embedded in the assembly");
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    }

    public static string DescribeErrors(EvaluationResults result)
    {
        var errors = (result.Details ?? [])
            .Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))
            .Distinct()
            .Take(5)
            .ToList();
        return errors.Count > 0 ? string.Join("; ", errors) : "invalid";
    }
}

/// <summary>
/// Checks one raw device message against schemas/telemetry/v1.schema.json (built into the assembly)
/// and against the routing key it arrived with: deviceId and mode must match the MQTT topic.
/// </summary>
public sealed class TelemetryValidator
{
    private const string TopicPrefix = "enviromapper.telemetry.";

    private readonly JsonSchema _schema = EmbeddedSchemas.Load("telemetry.v1.schema.json");

    public ValidationOutcome<ValidatedTelemetry> Validate(ReadOnlySpan<byte> body, string routingKey)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body.ToArray());
        }
        catch (JsonException e)
        {
            return ValidationOutcome<ValidatedTelemetry>.Invalid($"not JSON: {e.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            var result = _schema.Evaluate(root, EmbeddedSchemas.Options);
            if (!result.IsValid)
            {
                return ValidationOutcome<ValidatedTelemetry>.Invalid("schema: " + EmbeddedSchemas.DescribeErrors(result));
            }

            var deviceId = root.GetProperty("deviceId").GetString()!;
            var mode = root.GetProperty("mode").GetString()!;
            var topic = ParseRoutingKey(routingKey);
            if (topic is null)
            {
                return ValidationOutcome<ValidatedTelemetry>.Invalid($"unexpected routing key '{routingKey}'");
            }
            if (topic.Value.Mode != mode || topic.Value.DeviceId != deviceId)
            {
                return ValidationOutcome<ValidatedTelemetry>.Invalid(
                    $"topic {topic.Value.Mode}/{topic.Value.DeviceId} does not match the message ({mode}/{deviceId})");
            }

            var readings = new Dictionary<string, double>();
            foreach (var reading in root.GetProperty("readings").EnumerateObject())
            {
                readings[reading.Name] = reading.Value.GetDouble();
            }

            var timestamp = DateTimeOffset.Parse(
                root.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

            return new ValidationOutcome<ValidatedTelemetry>(
                new ValidatedTelemetry(root.GetProperty("messageId").GetGuid(), deviceId, mode, timestamp, readings),
                null);
        }
    }

    /// <summary>
    /// <c>enviromapper.telemetry.&lt;mode&gt;.&lt;deviceId&gt;</c>. RabbitMQ's MQTT plugin swaps "/" and "."
    /// between topic and routing key, so a "." inside the device ID arrives as "/".
    /// </summary>
    public static (string Mode, string DeviceId)? ParseRoutingKey(string routingKey)
    {
        if (!routingKey.StartsWith(TopicPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var rest = routingKey[TopicPrefix.Length..];
        var dot = rest.IndexOf('.');
        if (dot <= 0 || dot == rest.Length - 1 || rest.IndexOf('.', dot + 1) >= 0)
        {
            return null;
        }
        return (rest[..dot], rest[(dot + 1)..].Replace('/', '.'));
    }
}
