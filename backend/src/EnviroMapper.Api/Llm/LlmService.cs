using System.Diagnostics;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Secrets;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Llm;

/// <summary>
/// Calls the provider chosen in the AI settings with the key from the secret store (never from the
/// environment) and records every call in llm_usage: purpose, user, tokens, time, error.
/// </summary>
public sealed class LlmService(AppDbContext db, SecretStore secrets, IHttpClientFactory httpFactory, TimeProvider time, ILogger<LlmService> logger)
{
    public const string HttpClientName = "llm";

    public static ILlmClient? ClientFor(string provider, HttpClient http) => provider switch
    {
        AiProviders.Anthropic => new AnthropicClient(http),
        AiProviders.OpenAi => OpenAiCompatibleClient.OpenAi(http),
        AiProviders.OpenRouter => OpenAiCompatibleClient.OpenRouter(http),
        AiProviders.Google => OpenAiCompatibleClient.Google(http),
        _ => null,
    };

    /// <summary>Removes the key from a text that may echo it (some providers quote it in errors).</summary>
    public static string Scrub(string text, string key) =>
        key.Length == 0 ? text : text.Replace(key, SecretStore.Mask(key), StringComparison.Ordinal);

    public async Task<AiSettings> SettingsAsync(CancellationToken cancellationToken) =>
        await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? new AiSettings();

    public async Task<LlmResponse> CompleteAsync(string purpose, LlmRequest request, Guid? userId, CancellationToken cancellationToken)
    {
        var settings = await SettingsAsync(cancellationToken);
        var client = ClientFor(settings.Provider, httpFactory.CreateClient(HttpClientName))
            ?? throw new LlmException("AI jest wyłączone: nie wybrano providera.");
        var key = await secrets.GetAsync(SecretStore.AiApiKey) ?? throw new LlmException("Brak klucza API providera.");

        var usage = new LlmUsage { At = time.GetUtcNow(), Purpose = purpose, UserId = userId, Provider = settings.Provider, Model = request.Model };
        var watch = Stopwatch.StartNew();
        try
        {
            var response = await client.CompleteAsync(request, key, cancellationToken);
            usage.InputTokens = response.InputTokens;
            usage.OutputTokens = response.OutputTokens;
            return response;
        }
        catch (LlmException e)
        {
            usage.Error = Scrub(e.Message, key);
            throw new LlmException(usage.Error, e.Status);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            usage.Error = e is TaskCanceledException ? "Provider nie odpowiedział w czasie." : "Brak połączenia z providerem.";
            throw new LlmException(usage.Error);
        }
        finally
        {
            usage.DurationMs = (int)watch.ElapsedMilliseconds;
            if (usage.Error is not null)
            {
                logger.LogWarning("LLM call ({Purpose}, {Provider} {Model}) failed: {Error}", purpose, usage.Provider, usage.Model, usage.Error);
            }
            usage.Error = usage.Error?.Length > 512 ? usage.Error[..512] : usage.Error;
            db.LlmUsage.Add(usage);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
