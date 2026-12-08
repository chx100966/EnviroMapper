namespace EnviroMapper.Contracts;

/// <summary>A sensor of one operating mode, as defined in schemas/telemetry/v1.schema.json.</summary>
public sealed record SensorInfo(string Key, string Label, string Unit, double Min, double Max);

public sealed record ModeInfo(string Key, string Label, IReadOnlyList<SensorInfo> Sensors);

/// <summary>
/// Modes and sensors of the telemetry schema (version 1). Kept in step with
/// schemas/telemetry/v1.schema.json by a test (SensorCatalogTests).
/// </summary>
public static class SensorCatalog
{
    public static readonly IReadOnlyList<ModeInfo> Modes =
    [
        new("agriculture", "Rolnictwo",
        [
            new("soil_moisture", "Wilgotność gleby", "%", 0, 100),
            new("temperature", "Temperatura powietrza", "°C", -40, 60),
            new("humidity", "Wilgotność powietrza", "%", 0, 100),
        ]),
        new("industry", "Przemysł / UR",
        [
            new("vibration", "Drgania (RMS)", "mm/s", 0, 100),
            new("temperature", "Temperatura maszyny", "°C", -40, 200),
            new("pressure", "Ciśnienie procesowe", "bar", 0, 25),
        ]),
        new("weather", "Pogoda",
        [
            new("temperature", "Temperatura powietrza", "°C", -50, 60),
            new("pressure", "Ciśnienie atmosferyczne", "hPa", 850, 1100),
            new("wind_speed", "Prędkość wiatru", "km/h", 0, 300),
        ]),
    ];

    public static ModeInfo? FindMode(string mode) => Modes.FirstOrDefault(m => m.Key == mode);

    public static SensorInfo? FindSensor(string mode, string sensor) =>
        FindMode(mode)?.Sensors.FirstOrDefault(s => s.Key == sensor);
}
