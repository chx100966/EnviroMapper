using System.Net;
using System.Text;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Llm;
using EnviroMapper.Api.Secrets;
using EnviroMapper.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EnviroMapper.Tests;

/// <summary>A provider stand-in: answers queued responses in order and keeps the requests it got.</summary>
public sealed class FakeProvider : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> answers = new();
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    public FakeProvider Answer(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        answers.Enqueue((status, body));
        return this;
    }

    /// <summary>An OpenAI-format answer with text and/or tool calls (name, JSON arguments).</summary>
    public FakeProvider Reply(string? text, params (string Name, string Arguments)[] calls)
    {
        var message = new System.Text.Json.Nodes.JsonObject { ["role"] = "assistant", ["content"] = text };
        if (calls.Length > 0)
        {
            message["tool_calls"] = new System.Text.Json.Nodes.JsonArray(calls.Select((c, i) => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = $"call_{answers.Count}_{i}",
                ["type"] = "function",
                ["function"] = new System.Text.Json.Nodes.JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
            }).ToArray());
        }
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["choices"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["message"] = message }),
            ["usage"] = new System.Text.Json.Nodes.JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 20 },
        };
        return Answer(body.ToJsonString());
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        var (status, body) = answers.Count > 0 ? answers.Dequeue() : (HttpStatusCode.InternalServerError, """{"error":{"message":"no answer queued"}}""");
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public sealed class CapturingLoggerProvider(List<string> lines) : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
    {
        lock (lines) lines.Add(format(state, e) + e);
    }
    public void Dispose() { }
}

public static class LlmTestKit
{
    public const string Key = "sk-test-0123456789abcdefghij";

    /// <summary>App services on the test database, with the provider replaced by <paramref name="provider"/>.</summary>
    public static ServiceProvider Services(FakeProvider provider, List<string> logs, Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection()
            .AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(new CapturingLoggerProvider(logs)))
            .AddDbContext<AppDbContext>(o => o
                .UseNpgsql(ConnectionUrls.ToNpgsqlConnectionString(AppDbFactAttribute.Url!))
                .UseSnakeCaseNamingConvention())
            .AddSingleton(TimeProvider.System)
            .AddScoped<SecretStore>()
            .AddScoped<LlmService>()
            .AddEnviroMapperDataProtection();
        services.AddHttpClient(LlmService.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => provider);
        more?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>Migrated database with fresh AI settings (provider openai, everything on) and the test key.</summary>
    public static async Task<AppDbContext> PrepareAsync(IServiceProvider scope, Action<AiSettings>? configure = null)
    {
        var db = scope.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await db.LlmUsage.ExecuteDeleteAsync();
        await db.AiSettings.ExecuteDeleteAsync();
        var settings = new AiSettings { Provider = AiProviders.OpenAi, EscalationModel = "gpt-test", AgentModel = "gpt-test", EscalationEnabled = true, AgentEnabled = true };
        configure?.Invoke(settings);
        db.AiSettings.Add(settings);
        await db.SaveChangesAsync();
        await scope.GetRequiredService<SecretStore>().SetAsync(SecretStore.AiApiKey, Key, null);
        db.ChangeTracker.Clear();
        return db;
    }
}
