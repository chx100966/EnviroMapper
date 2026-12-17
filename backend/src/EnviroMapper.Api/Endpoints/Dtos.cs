using EnviroMapper.Api.Data;
using EnviroMapper.Api.Telemetry;

namespace EnviroMapper.Api.Endpoints;

public sealed record UserDto(Guid Id, string Email, string DisplayName, string Role, bool NotifyByEmail, DateTimeOffset CreatedAt)
{
    public static UserDto From(User u) => new(u.Id, u.Email, u.DisplayName, u.Role, u.NotifyByEmail, u.CreatedAt);
}

public sealed record LoginRequest(string Email, string Password);
public sealed record LoginResponse(string Token, DateTimeOffset ExpiresAt, UserDto User);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record NotificationSettings(bool NotifyByEmail);
public sealed record CreateUserRequest(string Email, string DisplayName, string Password, string Role);

public sealed record ThresholdDto(string Sensor, double? Min, double? Max, bool Enabled)
{
    public static ThresholdDto From(Threshold t) => new(t.Sensor, t.Min, t.Max, t.Enabled);
}

public sealed record DeviceRequest(
    string Id, string Name, string Mode, string? Location, double? Latitude, double? Longitude, string? Description);

public sealed record DeviceDto(
    string Id,
    string Name,
    string Mode,
    string? Location,
    double? Latitude,
    double? Longitude,
    string? Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeen,
    IReadOnlyList<LatestReading> Latest,
    int ActiveAlerts);

public sealed record AlertDto(
    Guid Id,
    string DeviceId,
    string Sensor,
    string Source,
    string Status,
    string Message,
    string? Kind,
    double? Limit,
    double PeakValue,
    double LastValue,
    DateTimeOffset StartedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? AcknowledgedAt,
    string? Escalation,
    string? EscalationModel)
{
    public static AlertDto From(Alert a) => new(
        a.Id, a.DeviceId, a.Sensor, a.Source, a.Status, a.Message, a.Kind, a.Limit, a.PeakValue, a.LastValue,
        a.StartedAt, a.LastSeenAt, a.ResolvedAt, a.AcknowledgedAt, a.Escalation, a.EscalationModel);
}
