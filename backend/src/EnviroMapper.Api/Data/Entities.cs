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
    /// <summary>AI alerts: whether the ML verdict went to the LLM (EscalationOutcomes), null if not.</summary>
    public string? Escalation { get; set; }
    /// <summary>The LLM that decided, when Escalation is "llm".</summary>
    public string? EscalationModel { get; set; }
}

public static class EscalationOutcomes
{
    /// <summary>The LLM decided (its reason is in the message).</summary>
    public const string Llm = "llm";
    /// <summary>Sent to the LLM, but no decision (limit, cooldown, error): the ML verdict stood.</summary>
    public const string Fallback = "fallback";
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

/// <summary>
/// A secret set in the app (e.g. an AI provider API key), encrypted with Data Protection
/// (Secrets/SecretStore). Hint is the mask shown in the UI; the value is never returned by the API.
/// </summary>
public sealed class Secret
{
    public required string Name { get; set; }
    public required string Ciphertext { get; set; }
    public required string Hint { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>The Data Protection key ring, kept in the database (Secrets/DbXmlRepository).</summary>
public sealed class DataProtectionKey
{
    public int Id { get; set; }
    public string? FriendlyName { get; set; }
    public required string Xml { get; set; }
}

public static class AiProviders
{
    public const string None = "none";
    public const string Anthropic = "anthropic";
    public const string OpenAi = "openai";
    public const string OpenRouter = "openrouter";
    public const string Google = "google";
    public static readonly string[] All = [None, Anthropic, OpenAi, OpenRouter, Google];
}

public static class EscalationFallbacks
{
    /// <summary>Without an LLM decision the ML verdict stands.</summary>
    public const string KeepMl = "ml";
    /// <summary>Without an LLM decision the uncertain finding is ignored.</summary>
    public const string Skip = "skip";
    public static readonly string[] All = [KeepMl, Skip];
}

/// <summary>
/// AI settings (one row): provider, models for ML escalation and the platform agent, when the ML
/// score is uncertain enough to ask the LLM, and the call limits. Read on each use: no restart.
/// </summary>
public sealed class AiSettings
{
    public int Id { get; set; } = 1;
    public string Provider { get; set; } = AiProviders.None;
    public string EscalationModel { get; set; } = "claude-haiku-5-5";
    public string AgentModel { get; set; } = "claude-sonnet-5-5";
    public bool EscalationEnabled { get; set; }
    public bool AgentEnabled { get; set; }
    /// <summary>ML anomaly scores in [UncertaintyMin, UncertaintyMax] go to the LLM.</summary>
    public double UncertaintyMin { get; set; } = 0.4;
    public double UncertaintyMax { get; set; } = 0.7;
    /// <summary>What happens to an uncertain finding when the LLM can't decide (EscalationFallbacks).</summary>
    public string EscalationFallback { get; set; } = EscalationFallbacks.KeepMl;
    // Limits (Llm/LlmLimits); 0 = no limit. Escalation calls per minute/hour/day (rolling):
    public int MaxCallsPerMinute { get; set; } = 10;
    public int MaxCallsPerHour { get; set; } = 60;
    public int MaxCallsPerDay { get; set; } = 500;
    /// <summary>At most one escalation per device and sensor within this many minutes.</summary>
    public int EscalationCooldownMinutes { get; set; } = 10;
    /// <summary>Agent calls (each step of a conversation is one) per hour, all users together.</summary>
    public int AgentMaxCallsPerHour { get; set; } = 120;
    public int AgentMaxCallsPerUserPerDay { get; set; } = 200;
    /// <summary>Input + output tokens of all calls in 24 hours.</summary>
    public int MaxTokensPerDay { get; set; } = 2_000_000;
    /// <summary>Hard stop once the calls of this calendar month (UTC) cost this much.</summary>
    public decimal MonthlyBudgetUsd { get; set; } = 10;
    /// <summary>Provider prices of the models in use, per million tokens, to estimate costs.</summary>
    public decimal InputPricePerMTokUsd { get; set; } = 0.10m;
    public decimal OutputPricePerMTokUsd { get; set; } = 0.50m;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Who changed which settings when; secret values are never written here.</summary>
public sealed class SettingsAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset At { get; set; }
    public Guid? UserId { get; set; }
    public required string Area { get; set; }
    public required string Change { get; set; }
}

public static class LlmPurpose
{
    public const string Test = "test";
    public const string Escalation = "escalation";
    public const string Agent = "agent";
}

/// <summary>One call to the LLM provider: who and what for, tokens, time, outcome (Llm/LlmService). For limits and costs.</summary>
public sealed class LlmUsage
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public required string Purpose { get; set; }
    public Guid? UserId { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int DurationMs { get; set; }
    /// <summary>Estimated from the token prices in the AI settings at the time of the call.</summary>
    public decimal CostUsd { get; set; }
    /// <summary>What the call was about, e.g. "device/sensor" of an escalation (cooldown).</summary>
    public string? Subject { get; set; }
    /// <summary>Null when the call succeeded.</summary>
    public string? Error { get; set; }
}

/// <summary>
/// A conversation with the platform agent (Agent/AgentRunner), private to its user. Messages are the
/// LLM turns as JSON (Llm/LlmMessage); PendingAction is the change waiting for the user's approval.
/// </summary>
public sealed class AgentConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Title { get; set; }
    /// <summary>JSON array of LlmMessage (jsonb).</summary>
    public string Messages { get; set; } = "[]";
    /// <summary>JSON LlmToolCall of a change the agent asked to make, until approved or rejected.</summary>
    public string? PendingAction { get; set; }
    /// <summary>LLM calls made in this conversation (a budget per conversation).</summary>
    public int Steps { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class AgentAuditStatus
{
    public const string Ok = "ok";
    public const string Failed = "failed";
    public const string Rejected = "rejected";
    public const string Unknown = "unknown-tool";
}

/// <summary>Every tool call of the agent: who, in which conversation, what with which input, and the outcome.</summary>
public sealed class AgentAudit
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid UserId { get; set; }
    public Guid ConversationId { get; set; }
    public required string Tool { get; set; }
    public required string Input { get; set; }
    public required string Status { get; set; }
    public int? HttpStatus { get; set; }
    public string? Result { get; set; }
}
