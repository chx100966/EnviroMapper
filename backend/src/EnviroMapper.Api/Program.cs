using EnviroMapper.Api.Alerts;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Endpoints;
using EnviroMapper.Api.Llm;
using EnviroMapper.Api.Secrets;
using EnviroMapper.Api.Notifications;
using EnviroMapper.Api.Telemetry;
using EnviroMapper.Contracts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

// EnviroMapper API. Every route is under /api (CloudFront sends /api/* here, infra/terraform).
// Configuration (environment variables in Docker/ECS, appsettings.Development.json locally):
//   ConnectionStrings__App, ConnectionStrings__Telemetry  Npgsql connection strings
//   Broker__Url                                           amqp:// URL (live readings, threshold alerts)
//   Jwt__SecretKey                                        token signing key, >= 32 characters
//   Seed__AdminEmail, Seed__AdminPassword                 first administrator, created when there are no users
//   Notifications__Smtp__Host, __Port, __Username, __Password, __From, Notifications__AppUrl
//                                                         alert e-mails (off without Host/From), Notifications/AlertNotifier.cs
var builder = WebApplication.CreateBuilder(args);

// snake_case tables and columns, like the telemetry database (db/telemetry/migrations), so hand-written
// SQL needs no quoted identifiers in either database.
builder.Services.AddEnviroMapperDataProtection();
builder.Services.AddScoped<SecretStore>();
builder.Services.AddHttpClient(LlmService.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped<LlmService>();
builder.Services.AddHttpClient(EnviroMapper.Api.Agent.HttpAgentApi.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<EnviroMapper.Api.Agent.IAgentApi, EnviroMapper.Api.Agent.HttpAgentApi>();
builder.Services.AddScoped<EnviroMapper.Api.Agent.AgentRunner>();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("App")
            ?? throw new InvalidOperationException("ConnectionStrings:App is not set"))
        .UseSnakeCaseNamingConvention());

var telemetryConnection = builder.Configuration.GetConnectionString("Telemetry")
    ?? throw new InvalidOperationException("ConnectionStrings:Telemetry is not set");
builder.Services.AddSingleton(new TelemetryDataSource(NpgsqlDataSource.Create(ConnectionUrls.ToNpgsqlConnectionString(telemetryConnection))));
builder.Services.AddSingleton<TelemetryQueries>();
builder.Services.AddScoped<ThresholdEvaluator>();
builder.Services.AddScoped<AnomalyEvaluator>();
builder.Services.AddScoped<Escalation>();
builder.Services.AddSingleton<AiResultPublisher>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<JwtTokens>();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = JwtOptions.Issuer,
            ValidAudience = JwtOptions.Audience,
            IssuerSigningKey = jwt.SigningKey(),
            NameClaimType = "name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        // Browsers cannot set headers on WebSocket requests: SignalR sends the token in the query string.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/api/hubs"))
                {
                    context.Token = token;
                }
                return Task.CompletedTask;
            },
            // A token outlives a deleted user: check the user still exists with the token's role.
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                if (!await JwtTokens.IsCurrentAsync(context.Principal!, db))
                {
                    context.Fail("The user of this token no longer exists or has another role.");
                }
            },
        };
    });
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.Admin, policy => policy.RequireRole(Roles.Admin));

builder.Services.AddSingleton(builder.Configuration.GetSection("Notifications").Get<NotificationOptions>() ?? new NotificationOptions());
builder.Services.AddSingleton<AlertNotifier>();
builder.Services.AddHostedService(services => services.GetRequiredService<AlertNotifier>());

builder.Services.AddSignalR();
builder.Services.AddHostedService<LiveTelemetryListener>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

await PrepareDatabaseAsync(app);

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api");
if (app.Environment.IsDevelopment())
{
    api.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
}

api.MapGet("/health", async (AppDbContext db, TelemetryQueries telemetry, CancellationToken ct) =>
{
    var appDb = await db.Database.CanConnectAsync(ct);
    var telemetryDb = await telemetry.PingAsync(ct).ContinueWith(t => t.IsCompletedSuccessfully && t.Result, ct);
    var body = new { status = appDb && telemetryDb ? "ok" : "degraded", appDb, telemetryDb };
    return appDb && telemetryDb ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous().WithTags("Health");

api.MapGet("/meta/modes", () => SensorCatalog.Modes).WithTags("Meta");
api.MapAuthEndpoints();
api.MapUserEndpoints();
api.MapDeviceEndpoints();
api.MapAlertEndpoints();
api.MapReportEndpoints();
api.MapDashboardEndpoints();
api.MapSettingsEndpoints();
api.MapAgentEndpoints();
api.MapHub<TelemetryHub>("/hubs/telemetry");

app.Run();

// Applies the EF Core migrations and creates the first admin. Retries while the database is not up
// yet: in ECS the containers start in no particular order.
static async Task PrepareDatabaseAsync(WebApplication app)
{
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    var delay = TimeSpan.FromSeconds(2);
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
            await AdminSeeder.SeedAsync(db, app.Configuration, scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(), logger);
            return;
        }
        catch (Exception e) when (e is NpgsqlException or System.Net.Sockets.SocketException && attempt < 30)
        {
            logger.LogWarning("App database not reachable yet ({Error}); retrying in {Delay}s", e.Message, delay.TotalSeconds);
            await Task.Delay(delay);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }
}

public partial class Program;
