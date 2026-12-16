using System.Text;
using EnviroMapper.Contracts;
using EnviroMapper.Ingest;

namespace EnviroMapper.Tests;

public class AiResultValidatorTests
{
    private static readonly AiResultValidator Validator = new();

    private static byte[] Example(string name) =>
        File.ReadAllBytes(Path.Combine(RepoRoot.Path, "schemas", "ai", "examples", name));

    [Theory]
    [InlineData("industry.json")]
    [InlineData("weather.json")]
    public void Accepts_the_schema_examples(string file)
    {
        var outcome = Validator.Validate(Example(file));

        Assert.True(outcome.IsValid, outcome.Error);
    }

    [Fact]
    public void Parses_anomalies_and_predictions()
    {
        var anomaly = Validator.Validate(Example("industry.json")).Message!;
        var prediction = Validator.Validate(Example("weather.json")).Message!;

        Assert.Equal(("sim-industry-01", "industry", "industry-anomaly@1"), (anomaly.DeviceId, anomaly.Mode, anomaly.Model));
        Assert.Equal(new DateTimeOffset(2026, 11, 6, 20, 15, 30, 456, TimeSpan.Zero), anomaly.Timestamp);
        Assert.Equal(new AiFinding("vibration", "anomaly", 0.93, true, null, null), anomaly.Results[0]);
        Assert.Equal(
            new AiFinding("temperature", "prediction", null, null, 11.8, new DateTimeOffset(2026, 11, 6, 21, 15, 30, 789, TimeSpan.Zero)),
            Assert.Single(prediction.Results));
    }

    private const string Head = """{"schemaVersion":1,"messageId":"3a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d","deviceId":"d1","mode":"weather","timestamp":"2026-11-06T20:15:30Z","model":"m@1",""";

    [Theory]
    [InlineData("not json", "not JSON")]
    [InlineData(Head + """ "results":[]}""", "schema")]
    [InlineData(Head + """ "results":[{"sensor":"temperature","kind":"anomaly","score":1.5,"isAnomaly":true}]}""", "schema")]
    [InlineData(Head + """ "results":[{"sensor":"temperature","kind":"prediction","value":1}]}""", "schema")]
    [InlineData(Head + """ "results":[{"sensor":"soil_moisture","kind":"anomaly","score":0.5,"isAnomaly":false}]}""", "sensor")]
    public void Rejects_invalid_messages(string body, string expectedError)
    {
        var outcome = Validator.Validate(Encoding.UTF8.GetBytes(body));

        Assert.False(outcome.IsValid);
        Assert.StartsWith(expectedError, outcome.Error);
    }
}
