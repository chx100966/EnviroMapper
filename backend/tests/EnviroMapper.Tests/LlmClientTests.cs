using System.Net;
using System.Text.Json.Nodes;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Llm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnviroMapper.Tests;

/// <summary>The provider layer (PRACAINYNI-101): one interface, Anthropic and OpenAI-format adapters.</summary>
[Collection("app-db")]
public class LlmClientTests
{
    private static readonly LlmTool Tool = new("list_devices", "Lists devices", new JsonObject { ["type"] = "object" });

    private static readonly LlmRequest Conversation = new("model-x", "Be brief.",
    [
        LlmMessage.User("What devices are there?"),
        new LlmMessage("assistant", "Checking.", [new LlmToolCall("t1", "list_devices", new JsonObject { ["mode"] = "industry" })]),
        LlmMessage.ToolResult("t1", "[\"pump-1\"]"),
        LlmMessage.User("And?"),
    ], [Tool], MaxTokens: 50);

    [Fact]
    public void AnthropicPutsToolResultsInTheUserTurn()
    {
        var body = AnthropicClient.Body(Conversation);
        Assert.Equal("Be brief.", body["system"]!.GetValue<string>());
        Assert.Equal(50, body["max_tokens"]!.GetValue<int>());
        Assert.Null(body["temperature"]); // removed in API version 2026-10-21
        var messages = body["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => m!["role"]!.GetValue<string>()));
        var toolUse = messages[1]!["content"]![1]!;
        Assert.Equal("tool_use", toolUse["type"]!.GetValue<string>());
        Assert.Equal("industry", toolUse["input"]!["mode"]!.GetValue<string>());
        var turn = messages[2]!["content"]!.AsArray();
        Assert.Equal("tool_result", turn[0]!["type"]!.GetValue<string>());
        Assert.Equal("t1", turn[0]!["tool_use_id"]!.GetValue<string>());
        Assert.Equal("And?", turn[1]!["text"]!.GetValue<string>());
        Assert.Equal("list_devices", body["tools"]![0]!["name"]!.GetValue<string>());
        Assert.NotNull(body["tools"]![0]!["input_schema"]);
    }

    [Fact]
    public void AnthropicResponseYieldsTextToolCallsAndTokens()
    {
        var response = AnthropicClient.Parse(JsonNode.Parse("""
            {"content":[{"type":"text","text":"Let me look."},{"type":"tool_use","id":"tu1","name":"list_devices","input":{"mode":"weather"}}],
             "stop_reason":"tool_use","usage":{"input_tokens":12,"output_tokens":7}}
            """)!);
        Assert.Equal("Let me look.", response.Text);
        Assert.Equal("weather", response.ToolCalls.Single().Input["mode"]!.GetValue<string>());
        Assert.Equal((12, 7), (response.InputTokens, response.OutputTokens));
    }

    [Theory]
    [InlineData("openai", "https://api.openai.com/v1/chat/completions", "max_completion_tokens")]
    [InlineData("openrouter", "https://openrouter.ai/api/v1/chat/completions", "max_tokens")]
    [InlineData("google", "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", "max_tokens")]
    public void OpenAiFormatProvidersShareTheBody(string provider, string url, string maxTokens)
    {
        var client = (OpenAiCompatibleClient)LlmService.ClientFor(provider, new HttpClient())!;
        Assert.Equal(url, client.Url);
        var body = client.Body(Conversation);
        Assert.Equal(50, body[maxTokens]!.GetValue<int>());
        var messages = body["messages"]!.AsArray();
        Assert.Equal(["system", "user", "assistant", "tool", "user"], messages.Select(m => m!["role"]!.GetValue<string>()));
        var call = messages[2]!["tool_calls"]![0]!;
        Assert.Equal("""{"mode":"industry"}""", call["function"]!["arguments"]!.GetValue<string>());
        Assert.Equal("t1", messages[3]!["tool_call_id"]!.GetValue<string>());
        Assert.Equal("function", body["tools"]![0]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void OpenAiResponseParsesArgumentsAndSurvivesBadJson()
    {
        var response = OpenAiCompatibleClient.Parse(JsonNode.Parse("""
            {"choices":[{"message":{"content":null,"tool_calls":[
              {"id":"c1","type":"function","function":{"name":"a","arguments":"{\"x\":1}"}},
              {"id":"c2","type":"function","function":{"name":"b","arguments":"{not json"}}]}}],
             "usage":{"prompt_tokens":30,"completion_tokens":5}}
            """)!);
        Assert.Null(response.Text);
        Assert.Equal(1, response.ToolCalls[0].Input["x"]!.GetValue<int>());
        Assert.Empty(response.ToolCalls[1].Input);
        Assert.Equal((30, 5), (response.InputTokens, response.OutputTokens));
    }

    [Fact]
    public void GeminiThoughtSignaturesGoBackWithTheHistory()
    {
        var response = OpenAiCompatibleClient.Parse(JsonNode.Parse("""
            {"choices":[{"message":{"role":"assistant","tool_calls":[
              {"id":"c1","type":"function","function":{"name":"get_modes","arguments":"{}"},
               "extra_content":{"google":{"thought_signature":"sig-123"}}},
              {"id":"c2","type":"function","function":{"name":"list_devices","arguments":"{}"}}]}}]}
            """)!);
        // Through the stored conversation (agent_conversations) and back into the next request.
        var stored = System.Text.Json.JsonSerializer.Serialize(new[] { response.AsMessage() }, EnviroMapper.Api.Agent.AgentRunner.Json);
        var history = System.Text.Json.JsonSerializer.Deserialize<List<LlmMessage>>(stored, EnviroMapper.Api.Agent.AgentRunner.Json)!;

        var body = OpenAiCompatibleClient.Google(new HttpClient()).Body(new LlmRequest("gemini-test", "s", history));

        var calls = body["messages"]![1]!["tool_calls"]!.AsArray();
        Assert.Equal("sig-123", calls[0]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        Assert.Equal(["id", "type", "function"], calls[1]!.AsObject().Select(p => p.Key));
    }

    [Theory]
    [InlineData("""{"error":{"message":"Invalid model"}}""")]
    [InlineData("""[{"error":{"code":400,"message":"Invalid model"}}]""")]
    public async Task ProviderErrorsBecomeReadable(string body)
    {
        var provider = new FakeProvider().Answer(body, HttpStatusCode.BadRequest);
        var client = OpenAiCompatibleClient.Google(new HttpClient(provider));
        var error = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Conversation, "k", default));
        Assert.Equal("Provider odpowiedział 400: Invalid model", error.Message);
        Assert.Equal("Bearer k", provider.Requests[0].Request.Headers.Authorization!.ToString());
    }

    [Fact]
    public void NoProviderNoClient() => Assert.Null(LlmService.ClientFor(AiProviders.None, new HttpClient()));

    [AppDbFact]
    public async Task EveryCallIsRecordedAndTheKeyNeverLeaks()
    {
        var logs = new List<string>();
        var provider = new FakeProvider()
            .Reply("OK")
            .Answer("{\"error\":{\"message\":\"Incorrect API key provided: " + LlmTestKit.Key + "\"}}", HttpStatusCode.Unauthorized);
        await using var sp = LlmTestKit.Services(provider, logs);
        await using var scope = sp.CreateAsyncScope();
        var db = await LlmTestKit.PrepareAsync(scope.ServiceProvider);
        var llm = scope.ServiceProvider.GetRequiredService<LlmService>();
        var request = new LlmRequest("gpt-test", "s", [LlmMessage.User("hi")]);

        var ok = await llm.CompleteAsync(LlmPurpose.Test, request, null, default);
        Assert.Equal("OK", ok.Text);
        Assert.Equal($"Bearer {LlmTestKit.Key}", provider.Requests[0].Request.Headers.Authorization!.ToString());
        var error = await Assert.ThrowsAsync<LlmException>(() => llm.CompleteAsync(LlmPurpose.Escalation, request, null, default));
        Assert.DoesNotContain(LlmTestKit.Key, error.Message);

        var usage = await db.LlmUsage.OrderBy(u => u.Id).ToListAsync();
        Assert.Equal([LlmPurpose.Test, LlmPurpose.Escalation], usage.Select(u => u.Purpose));
        Assert.Equal((100, 20, (string?)null), (usage[0].InputTokens, usage[0].OutputTokens, usage[0].Error));
        Assert.Contains("401", usage[1].Error);
        Assert.DoesNotContain(LlmTestKit.Key, usage[1].Error);
        Assert.DoesNotContain(logs, l => l.Contains(LlmTestKit.Key, StringComparison.Ordinal));
    }
}
