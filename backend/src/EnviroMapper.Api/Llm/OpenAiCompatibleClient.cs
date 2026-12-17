using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EnviroMapper.Api.Llm;

/// <summary>
/// OpenAI Chat Completions format, spoken by OpenAI, OpenRouter and Google (Gemini's
/// OpenAI-compatible endpoint): one adapter, three base URLs.
/// </summary>
public sealed class OpenAiCompatibleClient(HttpClient http, string url, string maxTokensField) : ILlmClient
{
    public static OpenAiCompatibleClient OpenAi(HttpClient http) =>
        new(http, "https://api.openai.com/v1/chat/completions", "max_completion_tokens");

    public static OpenAiCompatibleClient OpenRouter(HttpClient http) =>
        new(http, "https://openrouter.ai/api/v1/chat/completions", "max_tokens");

    public static OpenAiCompatibleClient Google(HttpClient http) =>
        new(http, "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", "max_tokens");

    public string Url => url;

    public JsonObject Body(LlmRequest request)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = request.System } };
        foreach (var m in request.Messages)
        {
            var message = new JsonObject { ["role"] = m.Role, ["content"] = m.Text ?? "" };
            if (m.Role == "tool")
            {
                message["tool_call_id"] = m.ToolCallId;
            }
            if (m.ToolCalls is { Count: > 0 })
            {
                message["tool_calls"] = new JsonArray(m.ToolCalls.Select(c =>
                {
                    var call = c.Extra?.DeepClone().AsObject() ?? [];
                    call["id"] = c.Id;
                    call["type"] = "function";
                    call["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Input.ToJsonString() };
                    return (JsonNode)call;
                }).ToArray());
            }
            messages.Add(message);
        }
        var body = new JsonObject { ["model"] = request.Model, ["messages"] = messages, [maxTokensField] = request.MaxTokens };
        if (request.Tools is { Count: > 0 })
        {
            body["tools"] = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = t.InputSchema.DeepClone() },
            }).ToArray());
        }
        return body;
    }

    public static LlmResponse Parse(JsonNode response)
    {
        var message = response["choices"]?[0]?["message"] ?? throw new LlmException("Provider zwrócił odpowiedź bez treści.");
        var calls = new List<LlmToolCall>();
        foreach (var call in message["tool_calls"]?.AsArray() ?? [])
        {
            var arguments = call!["function"]?["arguments"]?.GetValue<string>();
            JsonObject input;
            try
            {
                input = string.IsNullOrWhiteSpace(arguments) ? [] : JsonNode.Parse(arguments)?.AsObject() ?? [];
            }
            catch (JsonException)
            {
                input = []; // the tool then reports the missing arguments back to the model
            }
            var extra = call.AsObject().Where(p => p.Key is not ("id" or "type" or "function" or "index"))
                .ToDictionary(p => p.Key, p => p.Value?.DeepClone());
            calls.Add(new LlmToolCall(call["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("n"), call["function"]!["name"]!.GetValue<string>(), input,
                extra.Count > 0 ? new JsonObject(extra) : null));
        }
        var usage = response["usage"];
        var text = message["content"]?.GetValueKind() == JsonValueKind.String ? message["content"]!.GetValue<string>() : null;
        return new LlmResponse(string.IsNullOrEmpty(text) ? null : text, calls,
            usage?["prompt_tokens"]?.GetValue<int>() ?? 0, usage?["completion_tokens"]?.GetValue<int>() ?? 0);
    }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, string apiKey, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(Body(request).ToJsonString(), new MediaTypeHeaderValue("application/json")),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return Parse(await LlmHttp.SendAsync(http, message, cancellationToken));
    }
}

/// <summary>Sends a provider request; a non-2xx answer becomes an LlmException with the provider's message.</summary>
public static class LlmHttp
{
    public static async Task<JsonNode> SendAsync(HttpClient http, HttpRequestMessage message, CancellationToken cancellationToken)
    {
        using var response = await http.SendAsync(message, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        JsonNode? json = null;
        try
        {
            json = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
        }
        if (!response.IsSuccessStatusCode)
        {
            // {"error":{"message":…}} for all of them; Gemini sometimes wraps it in a list.
            var error = json is JsonArray list && list.Count > 0 ? list[0] : json;
            var detail = error?["error"]?["message"]?.GetValue<string>() ?? (body.Length > 300 ? body[..300] : body);
            throw new LlmException($"Provider odpowiedział {(int)response.StatusCode}: {detail}", (int)response.StatusCode);
        }
        return json ?? throw new LlmException("Provider zwrócił nieczytelną odpowiedź.");
    }
}
