using EnviroMapper.Api.Alerts;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;

namespace EnviroMapper.Tests;

public class ThresholdTests
{
    private static Threshold Range(double? min, double? max, bool enabled = true) =>
        new() { DeviceId = "d", Sensor = "temperature", Min = min, Max = max, Enabled = enabled };

    [Theory]
    [InlineData(10.0, 30.0, 31.0, "above", 30.0)]
    [InlineData(10.0, 30.0, 9.5, "below", 10.0)]
    [InlineData(null, 30.0, 30.01, "above", 30.0)]
    [InlineData(10.0, null, -5.0, "below", 10.0)]
    public void Reports_values_out_of_range(double? min, double? max, double value, string kind, double limit)
    {
        Assert.Equal((kind, limit), ThresholdEvaluator.Violation(Range(min, max), value));
    }

    [Theory]
    [InlineData(10.0, 30.0, 10.0)]
    [InlineData(10.0, 30.0, 30.0)]
    [InlineData(null, 30.0, -100.0)]
    public void Accepts_values_in_range(double? min, double? max, double value)
    {
        Assert.Null(ThresholdEvaluator.Violation(Range(min, max), value));
    }

    [Fact]
    public void Ignores_disabled_thresholds()
    {
        Assert.Null(ThresholdEvaluator.Violation(Range(10, 30, enabled: false), 100));
    }

    [Theory]
    [InlineData(1, 15)]
    [InlineData(6, 60)]
    [InlineData(24, 300)]
    [InlineData(24 * 7, 1800)]
    [InlineData(24 * 90, 21600)]
    public void Picks_a_bucket_that_keeps_series_short(int hours, int expectedSeconds)
    {
        var bucket = TelemetryQueries.BucketSecondsFor(TimeSpan.FromHours(hours));
        Assert.Equal(expectedSeconds, bucket);
        Assert.True(TimeSpan.FromHours(hours).TotalSeconds / bucket <= TelemetryQueries.MaxPoints);
    }
}
