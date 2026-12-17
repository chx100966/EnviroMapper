using System.Text.RegularExpressions;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Llm;
using EnviroMapper.Api.Secrets;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public sealed record AiSettingsRequest(
    string Provider, string EscalationModel, string AgentModel, bool EscalationEnabled, bool AgentEnabled,
    double UncertaintyMin, double UncertaintyMax, int MaxCallsPerHour, int MaxCallsPerDay, decimal MonthlyBudgetUsd);

public sealed record AiSettingsDto(
    string Provider, string EscalationModel, string AgentModel, bool EscalationEnabled, bool AgentEnabled,
    double UncertaintyMin, double UncertaintyMax, int MaxCallsPerHour, int MaxCallsPerDay, decimal MonthlyBudgetUsd,
    SecretInfo? ApiKey, DateTimeOffset UpdatedAt);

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
        return changes;
    }

    private static string? Show(object? v) => v is bool b ? (b ? "wł." : "wył.") : v?.ToString();

    private static AiSettingsDto ToDto(AiSettings s, SecretInfo? key) => new(
        s.Provider, s.EscalationModel, s.AgentModel, s.EscalationEnabled, s.AgentEnabled,
        s.UncertaintyMin, s.UncertaintyMax, s.MaxCallsPerHour, s.MaxCallsPerDay, s.MonthlyBudgetUsd, key, s.UpdatedAt);
}
