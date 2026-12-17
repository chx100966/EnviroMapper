using System.Text.RegularExpressions;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Llm;
using EnviroMapper.Api.Secrets;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public sealed record AiSettingsRequest(
    string Provider, string EscalationModel, string AgentModel, bool EscalationEnabled, bool AgentEnabled,
    double UncertaintyMin, double UncertaintyMax, int MaxCallsPerHour, int MaxCallsPerDay, decimal MonthlyBudgetUsd,
    int MaxCallsPerMinute = 10, int EscalationCooldownMinutes = 10, int AgentMaxCallsPerHour = 120,
    int AgentMaxCallsPerUserPerDay = 200, int MaxTokensPerDay = 2_000_000,
    decimal InputPricePerMTokUsd = 0.10m, decimal OutputPricePerMTokUsd = 0.50m, string EscalationFallback = EscalationFallbacks.KeepMl);

public sealed record AiSettingsDto(
    string Provider, string EscalationModel, string AgentModel, bool EscalationEnabled, bool AgentEnabled,
    double UncertaintyMin, double UncertaintyMax, int MaxCallsPerHour, int MaxCallsPerDay, decimal MonthlyBudgetUsd,
    int MaxCallsPerMinute, int EscalationCooldownMinutes, int AgentMaxCallsPerHour, int AgentMaxCallsPerUserPerDay,
    int MaxTokensPerDay, decimal InputPricePerMTokUsd, decimal OutputPricePerMTokUsd, string EscalationFallback,
    SecretInfo? ApiKey, DateTimeOffset UpdatedAt);

public sealed record UsageTotals(int Calls, int Errors, long InputTokens, long OutputTokens, decimal CostUsd);

public sealed record UsageCallDto(DateTimeOffset At, string Purpose, string? User, string Model, int InputTokens, int OutputTokens, decimal CostUsd, int DurationMs, string? Error);

/// <summary>GET /settings/ai/usage: totals per purpose for the last 24 h and this month, what the limits allow, and the latest calls.</summary>
public sealed record AiUsageDto(
    Dictionary<string, UsageTotals> Day, Dictionary<string, UsageTotals> Month, UsageCounts Used, string? EscalationRefusal,
    IReadOnlyList<UsageCallDto> Recent);

public sealed record ApiKeyRequest(string ApiKey);

public sealed record ConnectionTestDto(bool Ok, string Provider, string Model, int LatencyMs, string? Reply, string? Error);

public sealed record AuditDto(DateTimeOffset At, string? User, string Area, string Change);

/// <summary>What AI settings are accepted. Pure, so it is tested directly.</summary>
public static partial class AiSettingsRules
{
    // OpenRouter ids have a vendor prefix and a variant: "anthropic/claude-haiku-5-5", "…:free".
    [GeneratedRegex("^[a-z0-9][a-z0-9./:_-]{0,63}$")]
    private static partial Regex ModelId();

    public static Dictionary<string, string[]> Validate(AiSettingsRequest r, bool hasKey)
    {
        var errors = new Dictionary<string, string[]>();
        if (!AiProviders.All.Contains(r.Provider))
        {
            errors["provider"] = [$"Nieznany provider. Dostępne: {string.Join(", ", AiProviders.All)}."];
        }
        else if (r.Provider == AiProviders.None && (r.EscalationEnabled || r.AgentEnabled))
        {
            errors["provider"] = ["Aby włączyć eskalację lub agenta, wybierz providera."];
        }
        if (!ModelId().IsMatch(r.EscalationModel ?? ""))
        {
            errors["escalationModel"] = ["Podaj identyfikator modelu providera, np. claude-haiku-5-5, gpt-5-mini, gemini-3.8-flash."];
        }
        if (!ModelId().IsMatch(r.AgentModel ?? ""))
        {
            errors["agentModel"] = ["Podaj identyfikator modelu providera, np. claude-sonnet-5-5."];
        }
        if (r.UncertaintyMin < 0 || r.UncertaintyMax > 1 || r.UncertaintyMin >= r.UncertaintyMax)
        {
            errors["uncertaintyMax"] = ["Przedział niepewności: 0 ≤ od < do ≤ 1."];
        }
        if (r.MaxCallsPerHour is < 0 or > 10_000)
        {
            errors["maxCallsPerHour"] = ["Limit na godzinę: od 0 do 10 000."];
        }
        if (r.MaxCallsPerDay is < 0 or > 100_000)
        {
            errors["maxCallsPerDay"] = ["Limit na dobę: od 0 do 100 000."];
        }
        if (r.MonthlyBudgetUsd is < 0 or > 100_000)
        {
            errors["monthlyBudgetUsd"] = ["Budżet miesięczny: od 0 do 100 000 USD."];
        }
        void Range(string field, long value, long max, string label)
        {
            if (value < 0 || value > max)
            {
                errors[field] = [$"{label}: od 0 do {max}."];
            }
        }
        Range("maxCallsPerMinute", r.MaxCallsPerMinute, 1_000, "Limit na minutę");
        Range("escalationCooldownMinutes", r.EscalationCooldownMinutes, 1_440, "Odstęp eskalacji (min)");
        Range("agentMaxCallsPerHour", r.AgentMaxCallsPerHour, 10_000, "Limit agenta na godzinę");
        Range("agentMaxCallsPerUserPerDay", r.AgentMaxCallsPerUserPerDay, 10_000, "Limit agenta na użytkownika");
        Range("maxTokensPerDay", r.MaxTokensPerDay, 1_000_000_000, "Tokeny na dobę");
        if (!EscalationFallbacks.All.Contains(r.EscalationFallback))
        {
            errors["escalationFallback"] = ["Zachowanie awaryjne: ml (zostaw werdykt ML) albo skip (pomiń)."];
        }
        if (r.InputPricePerMTokUsd is < 0 or > 1_000 || r.OutputPricePerMTokUsd is < 0 or > 1_000)
        {
            errors["outputPricePerMTokUsd"] = ["Ceny za milion tokenów: od 0 do 1000 USD."];
        }
        if ((r.EscalationEnabled || r.AgentEnabled) && !hasKey)
        {
            errors["apiKey"] = ["Najpierw zapisz klucz API providera."];
        }
        return errors;
    }
}

public static class SettingsEndpoints
{
    public static void MapSettingsEndpoints(this IEndpointRouteBuilder api)
    {
        var settings = api.MapGroup("/settings").WithTags("Settings").RequireAuthorization(Policies.Admin);

        settings.MapGet("/ai", async (AppDbContext db, SecretStore secrets) =>
            ToDto(await LoadAsync(db), await secrets.InfoAsync(SecretStore.AiApiKey)));

        settings.MapPut("/ai", async (AiSettingsRequest request, HttpContext http, AppDbContext db, SecretStore secrets, TimeProvider time) =>
        {
            var key = await secrets.InfoAsync(SecretStore.AiApiKey);
            var errors = AiSettingsRules.Validate(request, key is not null);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }
            var s = await LoadAsync(db);
            var changes = Diff(s, request);
            s.Provider = request.Provider;
            s.EscalationModel = request.EscalationModel;
            s.AgentModel = request.AgentModel;
            s.EscalationEnabled = request.EscalationEnabled;
            s.AgentEnabled = request.AgentEnabled;
            s.UncertaintyMin = request.UncertaintyMin;
            s.UncertaintyMax = request.UncertaintyMax;
            s.MaxCallsPerHour = request.MaxCallsPerHour;
            s.MaxCallsPerDay = request.MaxCallsPerDay;
            s.MonthlyBudgetUsd = request.MonthlyBudgetUsd;
            s.MaxCallsPerMinute = request.MaxCallsPerMinute;
            s.EscalationCooldownMinutes = request.EscalationCooldownMinutes;
            s.AgentMaxCallsPerHour = request.AgentMaxCallsPerHour;
            s.AgentMaxCallsPerUserPerDay = request.AgentMaxCallsPerUserPerDay;
            s.MaxTokensPerDay = request.MaxTokensPerDay;
            s.InputPricePerMTokUsd = request.InputPricePerMTokUsd;
            s.OutputPricePerMTokUsd = request.OutputPricePerMTokUsd;
            s.EscalationFallback = request.EscalationFallback;
            s.UpdatedAt = time.GetUtcNow();
            s.UpdatedBy = http.User.UserId();
            if (changes.Count > 0)
            {
                Audit(db, http, time, string.Join("; ", changes));
            }
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(s, key));
        });

        settings.MapPut("/ai/key", async (ApiKeyRequest request, HttpContext http, AppDbContext db, SecretStore secrets, TimeProvider time) =>
        {
            var value = request.ApiKey?.Trim() ?? "";
            if (value.Length is < 8 or > 512 || value.Any(char.IsWhiteSpace))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["apiKey"] = ["Klucz API ma od 8 do 512 znaków, bez spacji."] });
            }
            await secrets.SetAsync(SecretStore.AiApiKey, value, http.User.UserId());
            Audit(db, http, time, "zmieniono klucz API");
            await db.SaveChangesAsync();
            return Results.Ok(await secrets.InfoAsync(SecretStore.AiApiKey));
        });

        settings.MapDelete("/ai/key", async (HttpContext http, AppDbContext db, SecretStore secrets, TimeProvider time) =>
        {
            if (!await secrets.DeleteAsync(SecretStore.AiApiKey))
            {
                return Results.NoContent();
            }
            // Without a key nothing may call the provider any more.
            var s = await LoadAsync(db);
            s.EscalationEnabled = false;
            s.AgentEnabled = false;
            Audit(db, http, time, "usunięto klucz API (eskalacja i agent wyłączone)");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // One tiny request with the saved provider, key and escalation model: does it work, and how fast.
        settings.MapPost("/ai/test", async (HttpContext http, LlmService llm, CancellationToken ct) =>
        {
            var s = await llm.SettingsAsync(ct);
            var started = TimeProvider.System.GetTimestamp();
            try
            {
                var reply = await llm.CompleteAsync(LlmPurpose.Test, new LlmRequest(
                    s.EscalationModel, "To jest test połączenia.", [LlmMessage.User("Odpowiedz jednym słowem: OK")], MaxTokens: 16),
                    http.User.UserId(), ct);
                return new ConnectionTestDto(true, s.Provider, s.EscalationModel, Elapsed(started), reply.Text?.Trim(), null);
            }
            catch (LlmException e)
            {
                return new ConnectionTestDto(false, s.Provider, s.EscalationModel, Elapsed(started), null, e.Message);
            }
        });

        settings.MapGet("/ai/usage", async (AppDbContext db, LlmService llm, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow();
            var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var since = month < now.AddDays(-1) ? month : now.AddDays(-1);
            var rows = await db.LlmUsage.AsNoTracking().Where(u => u.At >= since).ToListAsync(ct);
            Dictionary<string, UsageTotals> Totals(DateTimeOffset from) => rows.Where(r => r.At >= from).GroupBy(r => r.Purpose)
                .ToDictionary(g => g.Key, g => new UsageTotals(g.Count(), g.Count(r => r.Error != null),
                    g.Sum(r => (long)r.InputTokens), g.Sum(r => (long)r.OutputTokens), g.Sum(r => r.CostUsd)));
            var settings = await llm.SettingsAsync(ct);
            var used = await llm.CountAsync(null, null, 0, ct);
            var recent = await db.LlmUsage.AsNoTracking().OrderByDescending(u => u.Id).Take(20)
                .GroupJoin(db.Users, u => u.UserId, x => x.Id, (u, users) => new { u, users })
                .SelectMany(x => x.users.DefaultIfEmpty(), (x, user) => new UsageCallDto(x.u.At, x.u.Purpose, user == null ? null : user.DisplayName,
                    x.u.Model, x.u.InputTokens, x.u.OutputTokens, x.u.CostUsd, x.u.DurationMs, x.u.Error))
                .ToListAsync(ct);
            return new AiUsageDto(Totals(now.AddDays(-1)), Totals(month), used, LlmLimits.Refusal(settings, LlmPurpose.Escalation, used), recent);
        });

        settings.MapGet("/audit", async (string? area, AppDbContext db) =>
            await db.SettingsAudit
                .Where(a => area == null || a.Area == area)
                .OrderByDescending(a => a.At)
                .Take(50)
                .GroupJoin(db.Users, a => a.UserId, u => u.Id, (a, users) => new { a, users })
                .SelectMany(x => x.users.DefaultIfEmpty(), (x, u) => new AuditDto(x.a.At, u == null ? null : u.DisplayName, x.a.Area, x.a.Change))
                .ToListAsync());
    }

    private static int Elapsed(long started) => (int)TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;

    private static async Task<AiSettings> LoadAsync(AppDbContext db)
    {
        var s = await db.AiSettings.FindAsync(1);
        if (s is null)
        {
            s = new AiSettings();
            db.AiSettings.Add(s);
        }
        return s;
    }

    private static void Audit(AppDbContext db, HttpContext http, TimeProvider time, string change) =>
        db.SettingsAudit.Add(new SettingsAudit { At = time.GetUtcNow(), UserId = http.User.UserId(), Area = "ai", Change = change });

    private static List<string> Diff(AiSettings s, AiSettingsRequest r)
    {
        var changes = new List<string>();
        void Check<T>(string name, T before, T after)
        {
            if (!EqualityComparer<T>.Default.Equals(before, after))
            {
                changes.Add($"{name}: {Show(before)} → {Show(after)}");
            }
        }
        Check("provider", s.Provider, r.Provider);
        Check("model eskalacji", s.EscalationModel, r.EscalationModel);
        Check("model agenta", s.AgentModel, r.AgentModel);
        Check("eskalacja", s.EscalationEnabled, r.EscalationEnabled);
        Check("agent", s.AgentEnabled, r.AgentEnabled);
        Check("niepewność od", s.UncertaintyMin, r.UncertaintyMin);
        Check("niepewność do", s.UncertaintyMax, r.UncertaintyMax);
        Check("limit/h", s.MaxCallsPerHour, r.MaxCallsPerHour);
        Check("limit/dobę", s.MaxCallsPerDay, r.MaxCallsPerDay);
        Check("budżet USD", s.MonthlyBudgetUsd, r.MonthlyBudgetUsd);
        Check("limit/min", s.MaxCallsPerMinute, r.MaxCallsPerMinute);
        Check("odstęp eskalacji (min)", s.EscalationCooldownMinutes, r.EscalationCooldownMinutes);
        Check("agent limit/h", s.AgentMaxCallsPerHour, r.AgentMaxCallsPerHour);
        Check("agent limit/użytkownika/dobę", s.AgentMaxCallsPerUserPerDay, r.AgentMaxCallsPerUserPerDay);
        Check("tokeny/dobę", s.MaxTokensPerDay, r.MaxTokensPerDay);
        Check("cena wejścia USD/1M", s.InputPricePerMTokUsd, r.InputPricePerMTokUsd);
        Check("cena wyjścia USD/1M", s.OutputPricePerMTokUsd, r.OutputPricePerMTokUsd);
        Check("bez decyzji LLM", s.EscalationFallback, r.EscalationFallback);
        return changes;
    }

    private static string? Show(object? v) => v is bool b ? (b ? "wł." : "wył.") : v?.ToString();

    private static AiSettingsDto ToDto(AiSettings s, SecretInfo? key) => new(
        s.Provider, s.EscalationModel, s.AgentModel, s.EscalationEnabled, s.AgentEnabled,
        s.UncertaintyMin, s.UncertaintyMax, s.MaxCallsPerHour, s.MaxCallsPerDay, s.MonthlyBudgetUsd,
        s.MaxCallsPerMinute, s.EscalationCooldownMinutes, s.AgentMaxCallsPerHour, s.AgentMaxCallsPerUserPerDay,
        s.MaxTokensPerDay, s.InputPricePerMTokUsd, s.OutputPricePerMTokUsd, s.EscalationFallback, key, s.UpdatedAt);
}
