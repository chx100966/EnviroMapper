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

    public async Task<UsageCounts> CountAsync(Guid? userId, string? subject, int cooldownMinutes, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = now.AddDays(-1);
        var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var since = month < day ? month : day;
        var rows = await db.LlmUsage.AsNoTracking().Where(u => u.At >= since)
            .Select(u => new { u.At, u.Purpose, u.UserId, u.Subject, u.InputTokens, u.OutputTokens, u.CostUsd })
            .ToListAsync(cancellationToken);
        // shortcut: counts in memory from at most a month of rows; fine at thousands of calls a day,
        // move to SQL aggregates if usage grows to millions.
        var escalation = rows.Where(r => r.Purpose == LlmPurpose.Escalation).ToList();
        var agent = rows.Where(r => r.Purpose == LlmPurpose.Agent).ToList();
        return new UsageCounts(
            escalation.Count(r => r.At >= now.AddMinutes(-1)),
            escalation.Count(r => r.At >= now.AddHours(-1)),
            escalation.Count(r => r.At >= day),
            subject is not null && cooldownMinutes > 0 && escalation.Any(r => r.Subject == subject && r.At >= now.AddMinutes(-cooldownMinutes)),
            agent.Count(r => r.At >= now.AddHours(-1)),
            agent.Count(r => r.UserId == userId && r.At >= day),
            rows.Where(r => r.At >= day).Sum(r => (long)r.InputTokens + r.OutputTokens),
            rows.Where(r => r.At >= month).Sum(r => r.CostUsd));
    }

    /// <summary>
    /// Calls the provider unless a limit of the AI settings forbids it (LlmLimitException). The test
    /// call is exempt. <paramref name="subject"/> ("device/sensor") keys the escalation cooldown.
    /// </summary>
    public async Task<LlmResponse> CompleteAsync(string purpose, LlmRequest request, Guid? userId, CancellationToken cancellationToken, string? subject = null)
    {
        var settings = await SettingsAsync(cancellationToken);
        if (purpose != LlmPurpose.Test
            && LlmLimits.Refusal(settings, purpose, await CountAsync(userId, subject, settings.EscalationCooldownMinutes, cancellationToken)) is { } refusal)
        {
            logger.LogWarning("LLM call ({Purpose}) refused: {Reason}", purpose, refusal);
            throw new LlmLimitException(refusal);
        }
        var client = ClientFor(settings.Provider, httpFactory.CreateClient(HttpClientName))
            ?? throw new LlmException("AI jest wyłączone: nie wybrano providera.");
        var key = await secrets.GetAsync(SecretStore.AiApiKey) ?? throw new LlmException("Brak klucza API providera.");

        var usage = new LlmUsage { At = time.GetUtcNow(), Purpose = purpose, UserId = userId, Provider = settings.Provider, Model = request.Model, Subject = subject };
        var watch = Stopwatch.StartNew();
        try
        {
            var response = await client.CompleteAsync(request, key, cancellationToken);
            usage.InputTokens = response.InputTokens;
            usage.OutputTokens = response.OutputTokens;
            usage.CostUsd = LlmLimits.Cost(settings, response.InputTokens, response.OutputTokens);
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
