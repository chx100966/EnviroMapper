using System.Text;
using EnviroMapper.Api.Data;

namespace EnviroMapper.Api.Notifications;

/// <summary>The e-mail sent when an alert opens (plain text, Polish).</summary>
public sealed record AlertEmail(string Subject, string Body)
{
    private static readonly TimeZoneInfo Poland = FindPoland();

    public static AlertEmail Compose(Alert alert, string? deviceName, string? appUrl)
    {
        var device = string.IsNullOrWhiteSpace(deviceName) ? alert.DeviceId : deviceName;
        var started = TimeZoneInfo.ConvertTime(alert.StartedAt, Poland);
        var body = new StringBuilder()
            .AppendLine("Nowy alert w EnviroMapper.")
            .AppendLine()
            .AppendLine($"Urządzenie: {device} ({alert.DeviceId})")
            .AppendLine($"Czujnik: {alert.Sensor}")
            .AppendLine($"Źródło: {(alert.Source == AlertSource.Ai ? "detekcja anomalii (AI)" : "próg alarmowy")}")
            .AppendLine($"Opis: {alert.Message}")
            .AppendLine($"Początek: {started:yyyy-MM-dd HH:mm:ss}");
        if (!string.IsNullOrWhiteSpace(appUrl))
        {
            body.AppendLine().AppendLine($"Szczegóły: {appUrl.TrimEnd('/')}/devices/{Uri.EscapeDataString(alert.DeviceId)}");
        }
        return new AlertEmail($"[EnviroMapper] {device}: {alert.Message}", body.ToString());
    }

    private static TimeZoneInfo FindPoland() =>
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Warsaw", out var zone) ? zone : TimeZoneInfo.Utc;
}
