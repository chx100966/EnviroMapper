using System.Security.Claims;
using System.Text.Json;
using EnviroMapper.Api.Agent;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Llm;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public sealed record AgentMessageRequest(string Text, Guid? ConversationId = null);
public sealed record AgentConfirmRequest(bool Approve);
public sealed record AgentConversationDto(Guid Id, string Title, DateTimeOffset UpdatedAt);
/// <summary>A conversation as the chat panel shows it: user and assistant texts, actions, a pending change.</summary>
public sealed record AgentEntryDto(string Role, string Text, string? Tool = null);
public sealed record AgentConversationDetailDto(Guid Id, string Title, IReadOnlyList<AgentEntryDto> Entries, AgentEvent? Pending);
public sealed record AgentAuditDto(long Id, DateTimeOffset At, Guid UserId, string? UserEmail, Guid ConversationId, string Tool, string Input, string Status, int? HttpStatus);

public static class AgentEndpoints
{
    public const int MaxMessageChars = 4000;

    public static void MapAgentEndpoints(this RouteGroupBuilder api)
    {
        var agent = api.MapGroup("/agent").WithTags("Agent");

        agent.MapGet("/conversations", async (HttpContext http, AppDbContext db) =>
        {
            var userId = http.User.UserId();
            return await db.AgentConversations.AsNoTracking().Where(c => c.UserId == userId)
                .OrderByDescending(c => c.UpdatedAt).Take(50)
                .Select(c => new AgentConversationDto(c.Id, c.Title, c.UpdatedAt)).ToListAsync();
        });

        agent.MapGet("/conversations/{id:guid}", async (Guid id, HttpContext http, AppDbContext db) =>
            await db.AgentConversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.UserId == http.User.UserId()) is { } c
                ? Results.Ok(Detail(c))
                : Results.NotFound());

        agent.MapDelete("/conversations/{id:guid}", async (Guid id, HttpContext http, AppDbContext db) =>
            await db.AgentConversations.Where(c => c.Id == id && c.UserId == http.User.UserId()).ExecuteDeleteAsync() == 0
                ? Results.NotFound()
                : Results.NoContent());

        // Streams AgentEvents as server-sent events ("data: {json}") while the agent works.
        agent.MapPost("/messages", async (AgentMessageRequest request, HttpContext http, AppDbContext db, AgentRunner runner, LlmService llm, CancellationToken ct) =>
        {
            var text = request.Text?.Trim() ?? "";
            if (text.Length is 0 or > MaxMessageChars)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["text"] = [$"Wiadomość: 1–{MaxMessageChars} znaków."] });
            }
            if (await DisabledAsync(llm, ct) is { } disabled)
            {
                return disabled;
            }
            var userId = http.User.UserId();
            AgentConversation? c;
            if (request.ConversationId is { } id)
            {
                c = await db.AgentConversations.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
                if (c is null)
                {
                    return Results.NotFound();
                }
            }
            else
            {
                c = new AgentConversation { UserId = userId, Title = text.Length > 80 ? text[..80] + "…" : text };
                db.AgentConversations.Add(c);
            }
            await StreamAsync(http, c, emit => runner.SendAsync(c, text, Role(http.User), http.Request.Headers.Authorization!, emit, ct));
            return Results.Empty;
        });

        agent.MapPost("/conversations/{id:guid}/confirm", async (Guid id, AgentConfirmRequest request, HttpContext http, AppDbContext db, AgentRunner runner, LlmService llm, CancellationToken ct) =>
        {
            if (await DisabledAsync(llm, ct) is { } disabled)
            {
                return disabled;
            }
            var c = await db.AgentConversations.FirstOrDefaultAsync(x => x.Id == id && x.UserId == http.User.UserId(), ct);
            if (c is null)
            {
                return Results.NotFound();
            }
            await StreamAsync(http, c, emit => runner.ConfirmAsync(c, request.Approve, Role(http.User), http.Request.Headers.Authorization!, emit, ct));
            return Results.Empty;
        });

        agent.MapGet("/audit", async (Guid? userId, int? limit, AppDbContext db) =>
        {
            var query = db.AgentAudit.AsNoTracking();
            if (userId is { } u)
            {
                query = query.Where(a => a.UserId == u);
            }
            return await query.OrderByDescending(a => a.Id).Take(Math.Clamp(limit ?? 200, 1, 1000))
                .Select(a => new AgentAuditDto(a.Id, a.At, a.UserId, db.Users.Where(x => x.Id == a.UserId).Select(x => x.Email).FirstOrDefault(),
                    a.ConversationId, a.Tool, a.Input, a.Status, a.HttpStatus))
                .ToListAsync();
        }).RequireAuthorization(Policies.Admin);
    }

    private static string Role(ClaimsPrincipal user) => user.FindFirstValue("role") ?? Roles.User;

    private static async Task<IResult?> DisabledAsync(LlmService llm, CancellationToken ct)
    {
        var s = await llm.SettingsAsync(ct);
        return s.AgentEnabled && s.Provider != AiProviders.None
            ? null
            : Results.Problem("Asystent AI jest wyłączony (ustawienia AI).", statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task StreamAsync(HttpContext http, AgentConversation c, Func<Func<AgentEvent, Task>, Task> run)
    {
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-cache";
        // nginx in front must not buffer the stream.
        http.Response.Headers["X-Accel-Buffering"] = "no";
        async Task Emit(AgentEvent e)
        {
            await http.Response.WriteAsync($"data: {JsonSerializer.Serialize(e, AgentRunner.Json)}\n\n", CancellationToken.None);
            await http.Response.Body.FlushAsync(CancellationToken.None);
        }
        // Text: the conversation id (new conversations get theirs here), Tool: its title.
        await Emit(new AgentEvent("conversation", c.Id.ToString(), c.Title));
        await run(Emit);
    }

    public static AgentConversationDetailDto Detail(AgentConversation c)
    {
        var entries = new List<AgentEntryDto>();
        foreach (var m in AgentRunner.MessagesOf(c))
        {
            if (m.Role == "user" && m.ToolCallId is null && !string.IsNullOrWhiteSpace(m.Text))
            {
                entries.Add(new AgentEntryDto("user", m.Text));
            }
            else if (m.Role == "assistant")
            {
                if (!string.IsNullOrWhiteSpace(m.Text))
                {
                    entries.Add(new AgentEntryDto("assistant", m.Text));
                }
                foreach (var call in m.ToolCalls ?? [])
                {
                    if (AgentTools.Find(call.Name) is { } tool)
                    {
                        entries.Add(new AgentEntryDto("action", tool.Summary(call.Input), tool.Name));
                    }
                }
            }
        }
        AgentEvent? pending = null;
        if (c.PendingAction is not null && JsonSerializer.Deserialize<LlmToolCall>(c.PendingAction, AgentRunner.Json) is { } p && AgentTools.Find(p.Name) is { } t)
        {
            pending = new AgentEvent("confirm", t.Summary(p.Input), t.Name, Input: p.Input);
        }
        return new AgentConversationDetailDto(c.Id, c.Title, entries, pending);
    }
}
