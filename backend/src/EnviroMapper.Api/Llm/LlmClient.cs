using System.Text.Json.Nodes;

namespace EnviroMapper.Api.Llm;

/// <summary>A tool the model may call: name, what it does, and its input as JSON Schema.</summary>
public sealed record LlmTool(string Name, string Description, JsonObject InputSchema);

/// <param name="Extra">
/// Provider fields of the call besides id, type and function (Gemini's thought signature), sent back
/// unchanged with the conversation: some providers refuse a history without them.
/// </param>
public sealed record LlmToolCall(string Id, string Name, JsonObject Input, JsonObject? Extra = null);

/// <summary>
/// One turn of a conversation. Role "user" or "assistant" carries Text (an assistant turn may also
/// carry ToolCalls); role "tool" is the result (Text) of the tool call ToolCallId.
/// </summary>
public sealed record LlmMessage(string Role, string? Text, IReadOnlyList<LlmToolCall>? ToolCalls = null, string? ToolCallId = null)
{
    public static LlmMessage User(string text) => new("user", text);
    public static LlmMessage ToolResult(string toolCallId, string text) => new("tool", text, ToolCallId: toolCallId);
}

public sealed record LlmRequest(
    string Model, string System, IReadOnlyList<LlmMessage> Messages, IReadOnlyList<LlmTool>? Tools = null, int MaxTokens = 1024);

public sealed record LlmResponse(string? Text, IReadOnlyList<LlmToolCall> ToolCalls, int InputTokens, int OutputTokens)
{
    /// <summary>The model's turn, to send back with the tool results.</summary>
    public LlmMessage AsMessage() => new("assistant", Text, ToolCalls.Count > 0 ? ToolCalls : null);
}

/// <summary>A provider call that failed, with a message fit for the UI (never the API key).</summary>
public class LlmException(string message, int? status = null) : Exception(message)
{
    public int? Status { get; } = status;
}

/// <summary>A call the limits of the AI settings forbid (Llm/LlmLimits); nothing was sent.</summary>
public sealed class LlmLimitException(string message) : LlmException(message);

/// <summary>One provider's chat API. Adapters: AnthropicClient, OpenAiCompatibleClient.</summary>
public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, string apiKey, CancellationToken cancellationToken);
}
