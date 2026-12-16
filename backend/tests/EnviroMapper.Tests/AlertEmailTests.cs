using EnviroMapper.Api.Data;
using EnviroMapper.Api.Notifications;

namespace EnviroMapper.Tests;

public class AlertEmailTests
{
    private static readonly Alert Alert = new()
    {
        DeviceId = "sim-industry-01",
        Sensor = "vibration",
        Source = AlertSource.Threshold,
        Message = "Drgania (RMS): 12,5 mm/s powyżej progu 10 mm/s",
        PeakValue = 12.5,
        LastValue = 12.5,
        StartedAt = new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero),
    };

    [Fact]
    public void Names_the_device_and_the_problem_in_the_subject()
    {
        var email = AlertEmail.Compose(Alert, "Linia 1 — pompa", appUrl: null);

        Assert.Equal("[EnviroMapper] Linia 1 — pompa: Drgania (RMS): 12,5 mm/s powyżej progu 10 mm/s", email.Subject);
    }

    [Fact]
    public void Links_to_the_device_when_the_app_url_is_known()
    {
        var email = AlertEmail.Compose(Alert, "Linia 1 — pompa", appUrl: "https://app.example/");

        Assert.Contains("https://app.example/devices/sim-industry-01", email.Body);
        Assert.Contains("2026-12-17 10:30", email.Body); // Polish local time
    }

    [Fact]
    public void Falls_back_to_the_device_id_without_a_name()
    {
        var email = AlertEmail.Compose(Alert, deviceName: null, appUrl: null);

        Assert.StartsWith("[EnviroMapper] sim-industry-01:", email.Subject);
        Assert.DoesNotContain("http", email.Body);
    }
}
