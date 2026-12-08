using System.Text.Json;
using EnviroMapper.Contracts;

namespace EnviroMapper.Tests;

/// <summary>SensorCatalog must describe exactly what schemas/telemetry/v1.schema.json allows.</summary>
public class SensorCatalogTests
{
    [Fact]
    public void Matches_the_telemetry_schema()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "schemas", "telemetry", "v1.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        var modes = schema.RootElement.GetProperty("properties").GetProperty("mode").GetProperty("enum")
            .EnumerateArray().Select(m => m.GetString()!).ToList();

        Assert.Equal(modes, SensorCatalog.Modes.Select(m => m.Key));
        foreach (var mode in SensorCatalog.Modes)
        {
            var sensors = defs.GetProperty($"{mode.Key}Readings").GetProperty("properties");
            Assert.Equal(sensors.EnumerateObject().Select(p => p.Name), mode.Sensors.Select(s => s.Key));
            foreach (var sensor in mode.Sensors)
            {
                var def = sensors.GetProperty(sensor.Key);
                Assert.Equal(def.GetProperty("x-unit").GetString(), sensor.Unit);
                Assert.Equal(def.GetProperty("minimum").GetDouble(), sensor.Min);
                Assert.Equal(def.GetProperty("maximum").GetDouble(), sensor.Max);
            }
        }
    }
}
