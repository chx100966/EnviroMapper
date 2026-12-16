using EnviroMapper.Api.Alerts;
using EnviroMapper.Api.Data;
using EnviroMapper.Contracts;

namespace EnviroMapper.Tests;

public class AnomalyRuleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    private static ValidatedAiResult Result(DateTimeOffset time) =>
        new(Guid.NewGuid(), "sim-industry-01", "industry", time, "industry-anomaly@1", []);

    private static AiFinding Finding(bool isAnomaly, double score) => new("vibration", AiFinding.Anomaly, score, isAnomaly, null, null);

    [Fact]
    public void Opens_an_ai_alert_on_the_first_anomaly()
    {
        var change = AnomalyEvaluator.Step(null, Result(T0), Finding(true, 0.93), reading: 12.5);

        Assert.NotNull(change);
        Assert.True(change.Opened);
        var alert = change.Alert;
        Assert.Equal((AlertSource.Ai, "anomaly", "vibration", AlertStatus.Open), (alert.Source, alert.Kind, alert.Sensor, alert.Status));
        Assert.Equal((12.5, 12.5, 0.93), (alert.PeakValue, alert.LastValue, alert.Limit));
        Assert.Equal((T0, T0), (alert.StartedAt, alert.LastSeenAt));
        Assert.Contains("industry-anomaly@1", alert.Message);
        Assert.Contains("12,5 mm/s", alert.Message);
    }

    [Fact]
    public void Keeps_the_reading_of_the_highest_score_as_the_peak()
    {
        var alert = AnomalyEvaluator.Step(null, Result(T0), Finding(true, 0.80), reading: 12.5)!.Alert;

        AnomalyEvaluator.Step(alert, Result(T0.AddSeconds(15)), Finding(true, 0.95), reading: 14.0);
        AnomalyEvaluator.Step(alert, Result(T0.AddSeconds(30)), Finding(true, 0.70), reading: 30.0);

        Assert.Equal((14.0, 30.0, 0.95, T0.AddSeconds(30)), (alert.PeakValue, alert.LastValue, alert.Limit, alert.LastSeenAt));
        Assert.Equal(AlertStatus.Open, alert.Status);
    }

    [Fact]
    public void Resolves_on_the_first_normal_verdict()
    {
        var alert = AnomalyEvaluator.Step(null, Result(T0), Finding(true, 0.9), reading: 12.5)!.Alert;

        var change = AnomalyEvaluator.Step(alert, Result(T0.AddSeconds(15)), Finding(false, 0.1), reading: 3.0);

        Assert.True(change!.Resolved);
        Assert.Equal((AlertStatus.Resolved, T0.AddSeconds(15), 3.0), (alert.Status, alert.ResolvedAt, alert.LastValue));
    }

    [Fact]
    public void Ignores_normal_verdicts_without_an_alert_and_late_results()
    {
        Assert.Null(AnomalyEvaluator.Step(null, Result(T0), Finding(false, 0.1), reading: 3.0));

        var alert = AnomalyEvaluator.Step(null, Result(T0), Finding(true, 0.9), reading: 12.5)!.Alert;
        Assert.Null(AnomalyEvaluator.Step(alert, Result(T0.AddSeconds(-15)), Finding(false, 0.1), reading: 3.0));
        Assert.Equal(AlertStatus.Open, alert.Status);
    }
}
