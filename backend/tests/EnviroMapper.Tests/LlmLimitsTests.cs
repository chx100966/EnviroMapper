using EnviroMapper.Api.Data;
using EnviroMapper.Api.Endpoints;
using EnviroMapper.Api.Llm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnviroMapper.Tests;

/// <summary>Rate limits and budget of the LLM (PRACAINYNI-105).</summary>
[Collection("app-db")]
public class LlmLimitsTests
{
    private static readonly UsageCounts Nothing = new(0, 0, 0, false, 0, 0, 0, 0);
    private static readonly AiSettings Settings = new() { MaxCallsPerMinute = 2, MaxCallsPerHour = 10, MaxCallsPerDay = 20, AgentMaxCallsPerHour = 5, AgentMaxCallsPerUserPerDay = 3, MaxTokensPerDay = 1000, MonthlyBudgetUsd = 1 };

    [Fact]
    public void NothingUsedNothingRefused()
    {
        Assert.Null(LlmLimits.Refusal(Settings, LlmPurpose.Escalation, Nothing));
        Assert.Null(LlmLimits.Refusal(Settings, LlmPurpose.Agent, Nothing));
    }

    [Theory]
    [InlineData("escalation", "minutę")]
    [InlineData("agent", "Twój limit")]
    public void EachPurposeHasItsOwnLimits(string purpose, string expected)
    {
        var used = Nothing with { EscalationLastMinute = 2, AgentUserLastDay = 3 };
        Assert.Contains(expected, LlmLimits.Refusal(Settings, purpose, used));
        // the escalation's limit does not stop the agent and vice versa
        Assert.Null(LlmLimits.Refusal(Settings, purpose == "agent" ? "escalation" : "agent", used with { EscalationLastMinute = purpose == "agent" ? 0 : 2, AgentUserLastDay = purpose == "agent" ? 3 : 0 }));
    }

    [Fact]
    public void BudgetTokensAndCooldownStopCalls()
    {
        Assert.Contains("budżet", LlmLimits.Refusal(Settings, LlmPurpose.Agent, Nothing with { CostThisMonth = 1 }));
        Assert.Contains("tokenów", LlmLimits.Refusal(Settings, LlmPurpose.Agent, Nothing with { TokensLastDay = 1000 }));
        Assert.Contains("czujnik", LlmLimits.Refusal(Settings, LlmPurpose.Escalation, Nothing with { SubjectInCooldown = true }));
    }

    [Fact]
    public void ZeroMeansNoLimit()
    {
        var unlimited = new AiSettings { MaxCallsPerMinute = 0, MaxCallsPerHour = 0, MaxCallsPerDay = 0, MaxTokensPerDay = 0, MonthlyBudgetUsd = 0 };
        Assert.Null(LlmLimits.Refusal(unlimited, LlmPurpose.Escalation, Nothing with { EscalationLastMinute = 99, EscalationLastHour = 999, TokensLastDay = 10_000_000, CostThisMonth = 500 }));
    }

    [Fact]
    public void CostFollowsThePrices() =>
        Assert.Equal(0.0006m, LlmLimits.Cost(new AiSettings { InputPricePerMTokUsd = 1, OutputPricePerMTokUsd = 5 }, 100, 100));

    [Fact]
    public void SettingsRefuseNegativeLimitsAndPrices()
    {
        var request = new AiSettingsRequest("anthropic", "claude-haiku-5-5", "claude-sonnet-5-5", false, false, 0.4, 0.7, 60, 500, 10,
            MaxCallsPerMinute: -1, OutputPricePerMTokUsd: -1);
        var errors = AiSettingsRules.Validate(request, hasKey: true);
        Assert.Contains("maxCallsPerMinute", errors.Keys);
        Assert.Contains("outputPricePerMTokUsd", errors.Keys);
        Assert.Empty(AiSettingsRules.Validate(request with { MaxCallsPerMinute = 5, OutputPricePerMTokUsd = 2 }, hasKey: true));
    }

    [AppDbFact]
    public async Task RefusedCallsSendNothingAndCooldownIsPerSensor()
    {
        var provider = new FakeProvider().Reply("a").Reply("b").Reply("c");
        await using var sp = LlmTestKit.Services(provider, []);
        await using var scope = sp.CreateAsyncScope();
        var db = await LlmTestKit.PrepareAsync(scope.ServiceProvider, s =>
        {
            s.EscalationCooldownMinutes = 10;
            s.MaxCallsPerMinute = 2;
            s.InputPricePerMTokUsd = 1;
            s.OutputPricePerMTokUsd = 2;
        });
        var llm = scope.ServiceProvider.GetRequiredService<LlmService>();
        var request = new LlmRequest("gpt-test", "s", [LlmMessage.User("x")]);

        await llm.CompleteAsync(LlmPurpose.Escalation, request, null, default, subject: "pump/vibration");
        await Assert.ThrowsAsync<LlmLimitException>(() => llm.CompleteAsync(LlmPurpose.Escalation, request, null, default, subject: "pump/vibration"));
        await llm.CompleteAsync(LlmPurpose.Escalation, request, null, default, subject: "pump/pressure");
        var limited = await Assert.ThrowsAsync<LlmLimitException>(() => llm.CompleteAsync(LlmPurpose.Escalation, request, null, default, subject: "pump/temperature"));
        Assert.Contains("minutę", limited.Message);
        // The test call ignores the limits.
        await llm.CompleteAsync(LlmPurpose.Test, request, null, default);

        Assert.Equal(3, provider.Requests.Count);
        var usage = await db.LlmUsage.OrderBy(u => u.Id).ToListAsync();
        Assert.Equal(["pump/vibration", "pump/pressure", null], usage.Select(u => u.Subject));
        Assert.Equal(0.00014m, usage[0].CostUsd); // 100 in × 1 + 20 out × 2 per million
    }
}
