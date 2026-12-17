using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace EnviroMapper.Api.Llm;

/// <summary>Claude Messages API (https://api.anthropic.com/v1/messages).</summary>
public sealed class AnthropicClient(HttpClient http) : ILlmClient
{
    public const string Url = "https://api.anthropic.com/v1/messages";
    public const string Version = "2026-10-21";

    public static JsonObject Body(LlmRequest request)
    {
        var messages = new JsonArray();
        foreach (var m in request.Messages)
        {
            var role = m.Role == "assistant" ? "assistant" : "user";
            var blocks = new JsonArray();
            if (m.Role == "tool")
            {
                blocks.Add(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = m.ToolCallId, ["content"] = m.Text ?? "" });
            }
            else
            {
                if (!string.IsNullOrEmpty(m.Text))
                {
                    blocks.Add(new JsonObject { ["type"] = "text", ["text"] = m.Text });
                }
                foreach (var call in m.ToolCalls ?? [])
                {
                    blocks.Add(new JsonObject { ["type"] = "tool_use", ["id"] = call.Id, ["name"] = call.Name, ["input"] = call.Input.DeepClone() });
                }
            }
            // Turns alternate: tool results (and text after them) join the user turn before them.
            if (messages.Count > 0 && messages[^1]!["role"]!.GetValue<string>() == role)
            {
                foreach (var block in blocks)
                {
                    messages[^1]!["content"]!.AsArray().Add(block!.DeepClone());
                }
            }
            else
            {
                messages.Add(new JsonObject { ["role"] = role, ["content"] = blocks });
            }
        }
        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System,
            ["messages"] = messages,
        };
        if (request.Tools is { Count: > 0 })
        {
            body["tools"] = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["name"] = t.Name, ["description"] = t.Description, ["input_schema"] = t.InputSchema.DeepClone(),
            }).ToArray());
        }
        return body;
    }

    public static LlmResponse Parse(JsonNode response)
    {
        string? text = null;
        var calls = new List<LlmToolCall>();
        foreach (var block in response["content"]?.AsArray() ?? [])
        {
            switch (block?["type"]?.GetValue<string>())
            {
                case "text":
                    text = (text is null ? "" : text + "\n") + block["text"]!.GetValue<string>();
                    break;
                case "tool_use":
                    calls.Add(new LlmToolCall(block["id"]!.GetValue<string>(), block["name"]!.GetValue<string>(), block["input"]?.AsObject().DeepClone().AsObject() ?? []));
                    break;
            }
        }
        var usage = response["usage"];
        return new LlmResponse(text, calls, usage?["input_tokens"]?.GetValue<int>() ?? 0, usage?["output_tokens"]?.GetValue<int>() ?? 0);
    }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, string apiKey, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent(Body(request)) };
        message.Headers.Add("x-api-key", apiKey);
        message.Headers.Add("anthropic-version", Version);
        return Parse(await LlmHttp.SendAsync(http, message, cancellationToken));
    }

    private static StringContent JsonContent(JsonNode body) =>
        new(body.ToJsonString(), new MediaTypeHeaderValue("application/json"));
}
