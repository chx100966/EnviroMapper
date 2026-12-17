using EnviroMapper.Api.Data;

namespace EnviroMapper.Api.Llm;

/// <summary>What has been used, counted from llm_usage (shared by every API instance).</summary>
public sealed record UsageCounts(
    int EscalationLastMinute, int EscalationLastHour, int EscalationLastDay, bool SubjectInCooldown,
    int AgentLastHour, int AgentUserLastDay, long TokensLastDay, decimal CostThisMonth);

/// <summary>The limits of the AI settings (0 = no limit). Pure, so it is tested directly.</summary>
public static class LlmLimits
{
    /// <summary>Why a call of <paramref name="purpose"/> may not be made now, or null when it may.</summary>
    public static string? Refusal(AiSettings s, string purpose, UsageCounts used)
    {
        static bool Over(long used, long limit) => limit > 0 && used >= limit;

        if (s.MonthlyBudgetUsd > 0 && used.CostThisMonth >= s.MonthlyBudgetUsd)
        {
            return $"Wyczerpany miesięczny budżet AI ({s.MonthlyBudgetUsd:0.##} USD).";
        }
        if (Over(used.TokensLastDay, s.MaxTokensPerDay))
        {
            return $"Wyczerpany dobowy limit tokenów ({s.MaxTokensPerDay}).";
        }
        return purpose switch
        {
            LlmPurpose.Escalation when used.SubjectInCooldown => $"Ten czujnik był oceniany przez model w ostatnich {s.EscalationCooldownMinutes} min.",
            LlmPurpose.Escalation when Over(used.EscalationLastMinute, s.MaxCallsPerMinute) => $"Limit eskalacji: {s.MaxCallsPerMinute} na minutę.",
            LlmPurpose.Escalation when Over(used.EscalationLastHour, s.MaxCallsPerHour) => $"Limit eskalacji: {s.MaxCallsPerHour} na godzinę.",
            LlmPurpose.Escalation when Over(used.EscalationLastDay, s.MaxCallsPerDay) => $"Limit eskalacji: {s.MaxCallsPerDay} na dobę.",
            LlmPurpose.Agent when Over(used.AgentLastHour, s.AgentMaxCallsPerHour) => $"Limit agenta: {s.AgentMaxCallsPerHour} zapytań na godzinę dla wszystkich.",
            LlmPurpose.Agent when Over(used.AgentUserLastDay, s.AgentMaxCallsPerUserPerDay) => $"Twój limit agenta: {s.AgentMaxCallsPerUserPerDay} zapytań na dobę.",
            _ => null,
        };
    }

    public static decimal Cost(AiSettings s, int inputTokens, int outputTokens) =>
        (inputTokens * s.InputPricePerMTokUsd + outputTokens * s.OutputPricePerMTokUsd) / 1_000_000m;
}
