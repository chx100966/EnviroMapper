using System.Text;
using EnviroMapper.Ingest;

namespace EnviroMapper.Tests;

public class TelemetryValidatorTests
{
    private static readonly TelemetryValidator Validator = new();

    private static string ExamplePath(string name) =>
        Path.Combine(RepoRoot.Path, "schemas", "telemetry", "examples", name);

    [Theory]
    [InlineData("agriculture.json", "enviromapper.telemetry.agriculture.sim-agriculture-01")]
    [InlineData("industry.json", "enviromapper.telemetry.industry.sim-industry-01")]
    [InlineData("weather.json", "enviromapper.telemetry.weather.sim-weather-01")]
    public void Accepts_the_schema_examples(string file, string routingKey)
    {
        var outcome = Validator.Validate(File.ReadAllBytes(ExamplePath(file)), routingKey);

        Assert.True(outcome.IsValid, outcome.Error);
        Assert.NotEmpty(outcome.Message!.Readings);
    }

    [Fact]
    public void Parses_the_fields()
    {
        var outcome = Validator.Validate(File.ReadAllBytes(ExamplePath("industry.json")), "enviromapper.telemetry.industry.sim-industry-01");

        var message = outcome.Message!;
        Assert.Equal("sim-industry-01", message.DeviceId);
        Assert.Equal("industry", message.Mode);
        Assert.Equal(new DateTimeOffset(2026, 11, 6, 20, 15, 30, 456, TimeSpan.Zero), message.Timestamp);
        Assert.Equal(3.82, message.Readings["vibration"]);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1}""", "schema")]
    [InlineData("not json", "not JSON")]
    [InlineData("""{"schemaVersion":1,"messageId":"6f1c2a8e-3b4d-4e5f-9a7b-1c2d3e4f5a6b","deviceId":"d1","mode":"weather","timestamp":"2026-11-06T20:15:30Z","readings":{"soil_moisture":10}}""", "schema")]
    [InlineData("""{"schemaVersion":1,"messageId":"6f1c2a8e-3b4d-4e5f-9a7b-1c2d3e4f5a6b","deviceId":"d1","mode":"weather","timestamp":"2026-11-06T20:15:30Z","readings":{"pressure":200}}""", "schema")]
    [InlineData("""{"schemaVersion":1,"messageId":"6f1c2a8e-3b4d-4e5f-9a7b-1c2d3e4f5a6b","deviceId":"d1","mode":"weather","timestamp":"2026-11-06T20:15:30+01:00","readings":{"pressure":1000}}""", "schema")]
    public void Rejects_invalid_messages(string body, string expectedError)
    {
        var outcome = Validator.Validate(Encoding.UTF8.GetBytes(body), "enviromapper.telemetry.weather.d1");

        Assert.False(outcome.IsValid);
        Assert.StartsWith(expectedError, outcome.Error);
    }

    [Fact]
    public void Rejects_a_message_whose_device_does_not_match_the_topic()
    {
        var outcome = Validator.Validate(File.ReadAllBytes(ExamplePath("weather.json")), "enviromapper.telemetry.weather.someone-else");

        Assert.False(outcome.IsValid);
        Assert.Contains("does not match", outcome.Error);
    }

    [Theory]
    [InlineData("enviromapper.telemetry.weather.sim-weather-01", "weather", "sim-weather-01")]
    [InlineData("enviromapper.telemetry.industry.plant/line-1", "industry", "plant.line-1")]
    public void Parses_routing_keys(string routingKey, string mode, string deviceId)
    {
        Assert.Equal((mode, deviceId), TelemetryValidator.ParseRoutingKey(routingKey));
    }

    [Theory]
    [InlineData("other.topic.weather.d1")]
    [InlineData("enviromapper.telemetry.weather")]
    [InlineData("enviromapper.telemetry.weather.d1.extra")]
    public void Refuses_unexpected_routing_keys(string routingKey)
    {
        Assert.Null(TelemetryValidator.ParseRoutingKey(routingKey));
    }
}
