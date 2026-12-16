using EnviroMapper.Api.Data;
using EnviroMapper.Api.Reports;
using EnviroMapper.Api.Telemetry;

namespace EnviroMapper.Tests;

public class ReportTests
{
    private static readonly DateTimeOffset From = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = From.AddDays(7);

    private static Device Dev(string id, string name) => new() { Id = id, Name = name, Mode = "weather" };

    private static Alert AlertOf(string device, string source, string status = AlertStatus.Resolved) => new()
    {
        DeviceId = device, Sensor = "temperature", Source = source, Status = status, Message = "m", StartedAt = From.AddDays(1),
    };

    private static ModeReport Sample() => ReportBuilder.Build(
        "weather", From, To,
        [Dev("w2", "Bravo"), Dev("w1", "Alfa")],
        [
            new SensorStats("w1", "temperature", 10, 5.0, -1.0, 12.0),
            new SensorStats("w1", "pressure", 10, 1010.0, 1000.0, 1020.0),
            new SensorStats("w2", "temperature", 30, 9.0, 2.0, 15.0),
        ],
        [AlertOf("w1", AlertSource.Threshold), AlertOf("w1", AlertSource.Ai, AlertStatus.Open), AlertOf("w1", AlertSource.Ai)]);

    [Fact]
    public void Lists_every_device_of_the_mode_by_name_with_its_sensor_stats()
    {
        var report = Sample();

        Assert.Equal(["Alfa", "Bravo"], report.Devices.Select(d => d.Name));
        var alfa = report.Devices[0];
        Assert.Equal(["pressure", "temperature"], alfa.Sensors.Select(s => s.Sensor));
        Assert.Equal(("Temperatura powietrza", "°C", 5.0, -1.0, 12.0, 10L),
            (alfa.Sensors[1].Label, alfa.Sensors[1].Unit, alfa.Sensors[1].Avg, alfa.Sensors[1].Min, alfa.Sensors[1].Max, alfa.Sensors[1].Count));
    }

    [Fact]
    public void Counts_alerts_by_source_per_device_and_for_the_mode()
    {
        var report = Sample();

        Assert.Equal(new AlertCounts(3, 1, 2, 1), report.Devices[0].Alerts);
        Assert.Equal(new AlertCounts(0, 0, 0, 0), report.Devices[1].Alerts);
        Assert.Equal(new AlertCounts(3, 1, 2, 1), report.Alerts);
    }

    [Fact]
    public void Summarises_each_sensor_over_the_whole_mode()
    {
        var temperature = Sample().Sensors.Single(s => s.Sensor == "temperature");

        Assert.Equal((40L, 8.0, -1.0, 15.0), (temperature.Count, temperature.Avg, temperature.Min, temperature.Max));
    }
}
