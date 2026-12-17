namespace EnviroMapper.Api.Data;

public static class Roles
{
    public const string Admin = "Admin";
    public const string User = "User";
    public static readonly string[] All = [Admin, User];
}

public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public string PasswordHash { get; set; } = "";
    public required string Role { get; set; }
    /// <summary>E-mail me when an alert opens (Notifications/AlertNotifier).</summary>
    public bool NotifyByEmail { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A device known to the system. Its ID is the telemetry deviceId (and MQTT client ID).</summary>
public sealed class Device
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string Mode { get; set; }
    public string? Location { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Threshold> Thresholds { get; set; } = [];
}

/// <summary>Alarm threshold of one sensor of one device: a reading below Min or above Max raises an alert.</summary>
public sealed class Threshold
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string DeviceId { get; set; }
    public required string Sensor { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public bool Enabled { get; set; } = true;
}

public static class AlertStatus
{
    public const string Open = "open";
    public const string Acknowledged = "acknowledged";
    public const string Resolved = "resolved";
}

public static class AlertSource
{
    /// <summary>Raised by an alarm threshold (Threshold).</summary>
    public const string Threshold = "threshold";

    /// <summary>Raised by the AI anomaly detection (ai/ service, later).</summary>
    public const string Ai = "ai";
}

/// <summary>
/// One out-of-range episode of one sensor: opened by the first bad reading, kept up to date while
/// readings stay bad, resolved by the first good one. Acknowledging only records that someone saw it.
/// </summary>
public sealed class Alert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string DeviceId { get; set; }
    public required string Sensor { get; set; }
    public required string Source { get; set; }
    public string Status { get; set; } = AlertStatus.Open;
    public required string Message { get; set; }
    /// <summary>"above" or "below" for threshold alerts.</summary>
    public string? Kind { get; set; }
    public double? Limit { get; set; }
    /// <summary>Most extreme reading of the episode.</summary>
    public double PeakValue { get; set; }
    public double LastValue { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
}

/// <summary>
/// A dashboard saved on the server: its panels (queries, chart types, layout) as JSON the frontend
/// owns. Private to its owner unless Shared; admins see and edit all.
/// </summary>
public sealed class Dashboard
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? Description { get; set; }
    public Guid OwnerId { get; set; }
    public bool Shared { get; set; }
    /// <summary>JSON object with a "panels" array (jsonb).</summary>
    public required string Definition { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
