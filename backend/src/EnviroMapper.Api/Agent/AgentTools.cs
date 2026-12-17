using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using EnviroMapper.Api.Llm;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace EnviroMapper.Api.Agent;

/// <summary>One platform API call: method, path under /api, optional JSON body.</summary>
public sealed record ApiCall(HttpMethod Method, string Path, JsonNode? Body = null);

/// <summary>
/// A tool of the agent = one call to the platform's own API. Mutates: changes or deletes data, so
/// the user has to approve it first. There are deliberately no tools for settings, secrets, the API
/// key, users' passwords, code, files or infrastructure.
/// </summary>
public sealed record AgentTool(string Name, string Description, JsonObject Schema, bool Mutates, Func<JsonObject, ApiCall> Call, Func<JsonObject, string> Summary)
{
    public LlmTool AsLlmTool() => new(Name, Description, Schema);
}

/// <summary>Sends an ApiCall to the platform API as the signed-in user (HttpAgentApi), or a stand-in in tests.</summary>
public interface IAgentApi
{
    Task<(int Status, string Body)> SendAsync(ApiCall call, string authorization, CancellationToken ct);
}

/// <summary>
/// Calls the API's own endpoints over loopback HTTP with the user's bearer token, so every tool
/// passes exactly the authorization and validation an ordinary request does: the agent can never do
/// more than its user.
/// </summary>
public sealed class HttpAgentApi(IHttpClientFactory httpFactory, IServer server) : IAgentApi
{
    public const string HttpClientName = "agent-loopback";

    private Uri? baseAddress;

    /// <summary>The first HTTP address Kestrel listens on, as localhost ("http://[::]:8081" → "http://localhost:8081").</summary>
    public static Uri Loopback(IEnumerable<string> addresses)
    {
        var address = addresses.OrderBy(a => a.StartsWith("https", StringComparison.Ordinal)).First();
        var uri = new Uri(address.Replace("://+", "://localhost").Replace("://*", "://localhost").Replace("://[::]", "://localhost").Replace("://0.0.0.0", "://localhost"));
        return new UriBuilder(uri.Scheme, "localhost", uri.Port).Uri;
    }

    public async Task<(int Status, string Body)> SendAsync(ApiCall call, string authorization, CancellationToken ct)
    {
        baseAddress ??= Loopback(server.Features.Get<IServerAddressesFeature>()?.Addresses ?? []);
        using var request = new HttpRequestMessage(call.Method, new Uri(baseAddress, "/api/" + call.Path));
        request.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);
        if (call.Body is not null)
        {
            request.Content = new StringContent(call.Body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        using var response = await httpFactory.CreateClient(HttpClientName).SendAsync(request, ct);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }
}

public static class AgentTools
{
    private static JsonObject Schema(string required, params (string Name, string Type, string Description)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, type, description) in properties)
        {
            props[name] = type == "panels" ? PanelsSchema() : type == "thresholds" ? ThresholdsSchema() : new JsonObject { ["type"] = type, ["description"] = description };
            if (type is "panels" or "thresholds")
            {
                props[name]!["description"] = description;
            }
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(required.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => (JsonNode)r).ToArray()),
        };
    }

    private static JsonObject PanelsSchema() => new()
    {
        ["type"] = "array",
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("timeseries", "stat", "table", "alerts") },
                ["title"] = new JsonObject { ["type"] = "string" },
                ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Zapytanie w języku zapytań platformy (patrz instrukcja systemowa)." },
                ["width"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(1, 2) },
                ["stat"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("last", "avg", "min", "max") },
            },
            ["required"] = new JsonArray("type", "title", "query"),
        },
    };

    private static JsonObject ThresholdsSchema() => new()
    {
        ["type"] = "array",
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["sensor"] = new JsonObject { ["type"] = "string" },
                ["min"] = new JsonObject { ["type"] = new JsonArray("number", "null") },
                ["max"] = new JsonObject { ["type"] = new JsonArray("number", "null") },
                ["enabled"] = new JsonObject { ["type"] = "boolean" },
            },
            ["required"] = new JsonArray("sensor"),
        },
    };

    private static string S(JsonObject input, string name) => input[name]?.ToString() ?? "";

    /// <summary>A path segment from model input: escaped, so "../settings" can't leave the tool's route.</summary>
    private static string Id(JsonObject input, string name = "id") =>
        S(input, name) is "" or "." or ".." ? throw new FormatException($"Niepoprawne {name}.") : Uri.EscapeDataString(S(input, name));

    private static string Query(JsonObject input, params string[] names)
    {
        var parts = names.Where(n => input[n] is not null && S(input, n) != "").Select(n => $"{n}={Uri.EscapeDataString(S(input, n))}").ToList();
        return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
    }

    private static JsonObject Pick(JsonObject input, params string[] names)
    {
        var body = new JsonObject();
        foreach (var n in names)
        {
            body[n] = input[n]?.DeepClone();
        }
        return body;
    }

    private static JsonObject Dashboard(JsonObject input)
    {
        var panels = new JsonArray();
        foreach (var panel in input["panels"]?.AsArray() ?? [])
        {
            if (panel is JsonObject p)
            {
                var copy = p.DeepClone().AsObject();
                copy["id"] ??= Guid.NewGuid().ToString("n")[..8];
                copy["width"] ??= 1;
                copy["stat"] ??= "last";
                panels.Add(copy);
            }
        }
        return new JsonObject
        {
            ["name"] = input["name"]?.DeepClone(),
            ["description"] = input["description"]?.DeepClone(),
            ["shared"] = input["shared"]?.DeepClone() ?? false,
            ["definition"] = new JsonObject { ["panels"] = panels },
        };
    }

    private const string Dates = "Daty ISO 8601, np. 2026-12-17T08:00:00Z; domyślnie ostatnie 24 h.";

    public static readonly IReadOnlyList<AgentTool> All =
    [
        new("get_modes", "Tryby platformy (agriculture, industry, weather) z ich czujnikami, etykietami, jednostkami i zakresami.",
            Schema(""), false, _ => new(HttpMethod.Get, "meta/modes"), _ => "tryby i czujniki"),
        new("list_devices", "Lista urządzeń: id, nazwa, tryb, lokalizacja, ostatni kontakt, ostatnie odczyty, liczba aktywnych alertów.",
            Schema(""), false, _ => new(HttpMethod.Get, "devices"), _ => "lista urządzeń"),
        new("get_device", "Szczegóły jednego urządzenia.",
            Schema("id", ("id", "string", "id urządzenia")), false, i => new(HttpMethod.Get, $"devices/{Id(i)}"), i => $"urządzenie {S(i, "id")}"),
        new("get_readings", "Odczyty urządzenia w okresie, uśrednione w przedziały (avg/min/max). " + Dates,
            Schema("id", ("id", "string", "id urządzenia"), ("from", "string", "początek"), ("to", "string", "koniec"), ("sensor", "string", "jeden czujnik (opcjonalnie)")),
            false, i => new(HttpMethod.Get, $"devices/{Id(i)}/readings{Query(i, "from", "to", "sensor")}"), i => $"odczyty {S(i, "id")} {S(i, "sensor")}".Trim()),
        new("get_ai_results", "Wyniki AI urządzenia w okresie: anomalie wykryte przez modele (także decyzje LLM, model llm-…) i prognozy. " + Dates,
            Schema("id", ("id", "string", "id urządzenia"), ("from", "string", "początek"), ("to", "string", "koniec"), ("sensor", "string", "jeden czujnik (opcjonalnie)")),
            false, i => new(HttpMethod.Get, $"devices/{Id(i)}/ai{Query(i, "from", "to", "sensor")}"), i => $"wyniki AI {S(i, "id")}"),
        new("get_thresholds", "Progi alarmowe czujników urządzenia.",
            Schema("id", ("id", "string", "id urządzenia")), false, i => new(HttpMethod.Get, $"devices/{Id(i)}/thresholds"), i => $"progi {S(i, "id")}"),
        new("list_alerts", "Alerty (progowe source=threshold i AI source=ai), najnowsze najpierw.",
            Schema("", ("status", "string", "open, acknowledged lub resolved"), ("deviceId", "string", "jedno urządzenie"), ("limit", "integer", "ile, domyślnie 100")),
            false, i => new(HttpMethod.Get, $"alerts{Query(i, "status", "deviceId", "limit")}"), _ => "alerty"),
        new("get_report", "Raport trybu za okres: statystyki per urządzenie i czujnik, alerty progowe i AI. " + Dates + " (domyślnie 7 dni)",
            Schema("mode", ("mode", "string", "agriculture, industry lub weather"), ("from", "string", "początek"), ("to", "string", "koniec")),
            false, i => new(HttpMethod.Get, $"reports/{Id(i, "mode")}{Query(i, "from", "to")}"), i => $"raport {S(i, "mode")}"),
        new("list_dashboards", "Dashboardy widoczne dla użytkownika (bez paneli).",
            Schema(""), false, _ => new(HttpMethod.Get, "dashboards"), _ => "lista dashboardów"),
        new("get_dashboard", "Dashboard z panelami (definition.panels).",
            Schema("id", ("id", "string", "id dashboardu")), false, i => new(HttpMethod.Get, $"dashboards/{Id(i)}"), i => $"dashboard {S(i, "id")}"),
        new("list_users", "Użytkownicy platformy (tylko administrator).",
            Schema(""), false, _ => new(HttpMethod.Get, "users"), _ => "użytkownicy"),

        new("register_device", "Rejestruje nowe urządzenie (wymaga administratora).",
            Schema("id,name,mode", ("id", "string", "id = deviceId w telemetrii"), ("name", "string", "nazwa"), ("mode", "string", "tryb"),
                ("location", "string", "lokalizacja"), ("latitude", "number", "szerokość"), ("longitude", "number", "długość"), ("description", "string", "opis")),
            true, i => new(HttpMethod.Post, "devices", Pick(i, "id", "name", "mode", "location", "latitude", "longitude", "description")),
            i => $"zarejestruj urządzenie {S(i, "id")} „{S(i, "name")}” ({S(i, "mode")})"),
        new("update_device", "Zmienia dane urządzenia; podaj wszystkie pola (wymaga administratora).",
            Schema("id,name,mode", ("id", "string", "id"), ("name", "string", "nazwa"), ("mode", "string", "tryb"),
                ("location", "string", "lokalizacja"), ("latitude", "number", "szerokość"), ("longitude", "number", "długość"), ("description", "string", "opis")),
            true, i => new(HttpMethod.Put, $"devices/{Id(i)}", Pick(i, "id", "name", "mode", "location", "latitude", "longitude", "description")),
            i => $"zmień urządzenie {S(i, "id")}: nazwa „{S(i, "name")}”, lokalizacja „{S(i, "location")}”"),
        new("delete_device", "Usuwa urządzenie wraz z progami (wymaga administratora).",
            Schema("id", ("id", "string", "id")), true, i => new(HttpMethod.Delete, $"devices/{Id(i)}"), i => $"USUŃ urządzenie {S(i, "id")}"),
        new("set_thresholds", "Ustawia progi alarmowe urządzenia; lista zastępuje dotychczasowe progi (wymaga administratora).",
            Schema("id,thresholds", ("id", "string", "id urządzenia"), ("thresholds", "thresholds", "progi: sensor, min, max, enabled")),
            true, i => new(HttpMethod.Put, $"devices/{Id(i)}/thresholds", i["thresholds"]?.DeepClone() ?? new JsonArray()),
            i => $"ustaw progi {S(i, "id")}: " + string.Join(", ", (i["thresholds"]?.AsArray() ?? []).Select(t => $"{t?["sensor"]} {t?["min"]?.ToString() ?? "–"}…{t?["max"]?.ToString() ?? "–"}"))),
        new("acknowledge_alert", "Potwierdza alert (odnotowuje, że ktoś go widział).",
            Schema("id", ("id", "string", "id alertu")), true, i => new(HttpMethod.Post, $"alerts/{Id(i)}/acknowledge"), i => $"potwierdź alert {S(i, "id")}"),
        new("create_dashboard", "Tworzy dashboard z panelami.",
            Schema("name,panels", ("name", "string", "nazwa"), ("description", "string", "opis"), ("shared", "boolean", "widoczny dla wszystkich"), ("panels", "panels", "panele")),
            true, i => new(HttpMethod.Post, "dashboards", Dashboard(i)), i => $"utwórz dashboard „{S(i, "name")}” ({i["panels"]?.AsArray().Count ?? 0} paneli)"),
        new("update_dashboard", "Zapisuje dashboard: nazwę i PEŁNĄ listę paneli (najpierw pobierz go get_dashboard, zmień i wyślij całość).",
            Schema("id,name,panels", ("id", "string", "id"), ("name", "string", "nazwa"), ("description", "string", "opis"), ("shared", "boolean", "widoczny dla wszystkich"), ("panels", "panels", "wszystkie panele")),
            true, i => new(HttpMethod.Put, $"dashboards/{Id(i)}", Dashboard(i)), i => $"zapisz dashboard „{S(i, "name")}” ({i["panels"]?.AsArray().Count ?? 0} paneli)"),
        new("delete_dashboard", "Usuwa dashboard.",
            Schema("id", ("id", "string", "id")), true, i => new(HttpMethod.Delete, $"dashboards/{Id(i)}"), i => $"USUŃ dashboard {S(i, "id")}"),
        new("set_email_notifications", "Włącza lub wyłącza powiadomienia e-mail o alertach dla bieżącego użytkownika.",
            Schema("notifyByEmail", ("notifyByEmail", "boolean", "czy wysyłać")), true,
            i => new(HttpMethod.Put, "auth/notifications", Pick(i, "notifyByEmail")), i => $"powiadomienia e-mail: {(i["notifyByEmail"]?.ToString() == "true" ? "włącz" : "wyłącz")}"),
    ];

    public static AgentTool? Find(string name) => All.FirstOrDefault(t => t.Name == name);
}
