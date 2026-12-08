using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace EnviroMapper.Api.Telemetry;

/// <summary>
/// Live feed for the web app at /api/hubs/telemetry. The server sends "reading" (a validated device
/// message) and "alert" (an alert opened, updated or resolved) to every signed-in client.
/// </summary>
[Authorize]
public sealed class TelemetryHub : Hub;
