using System.Text.Json;
using EnviroMapper.Api.Auth;
using EnviroMapper.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnviroMapper.Api.Endpoints;

public sealed record DashboardRequest(string Name, string? Description, bool Shared, JsonElement Definition);

public sealed record DashboardDto(
    Guid Id, string Name, string? Description, bool Shared, Guid OwnerId, string OwnerName, bool CanEdit,
    JsonElement Definition, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>What a dashboard may hold and who may see or change it. Pure, so it is tested directly.</summary>
public static class DashboardRules
{
    public const int MaxPanels = 50;
    public const int MaxDefinitionBytes = 64 * 1024;

    public static Dictionary<string, string[]> Validate(DashboardRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 128)
        {
            errors["name"] = ["Podaj nazwę (do 128 znaków)."];
        }
        if (request.Description is { Length: > 512 })
        {
            errors["description"] = ["Opis może mieć najwyżej 512 znaków."];
        }
        var d = request.Definition;
        if (d.ValueKind != JsonValueKind.Object
            || !d.TryGetProperty("panels", out var panels)
            || panels.ValueKind != JsonValueKind.Array)
        {
            errors["definition"] = ["Definicja musi być obiektem z listą „panels”."];
        }
        else if (panels.GetArrayLength() > MaxPanels)
        {
            errors["definition"] = [$"Dashboard może mieć najwyżej {MaxPanels} paneli."];
        }
        else if (d.GetRawText().Length > MaxDefinitionBytes)
        {
            errors["definition"] = [$"Definicja jest za duża (najwyżej {MaxDefinitionBytes / 1024} KiB)."];
        }
        return errors;
    }

    public static bool CanView(Dashboard d, Guid userId, bool isAdmin) => isAdmin || d.Shared || d.OwnerId == userId;

    public static bool CanEdit(Dashboard d, Guid userId, bool isAdmin) => isAdmin || d.OwnerId == userId;
}

public static class DashboardEndpoints
{
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder api)
    {
        var dashboards = api.MapGroup("/dashboards").WithTags("Dashboards");

        // Own and shared dashboards (all of them for admins), most recently changed first.
        dashboards.MapGet("/", async (HttpContext http, AppDbContext db) =>
        {
            var (me, admin) = Who(http);
            var rows = await WithOwner(db, db.Dashboards
                    .Where(d => admin || d.Shared || d.OwnerId == me)
                    .OrderByDescending(d => d.UpdatedAt))
                .ToListAsync();
            return rows.Select(x => ToDto(x.Dashboard, x.OwnerName, me, admin));
        });

        dashboards.MapGet("/{id:guid}", async (Guid id, HttpContext http, AppDbContext db) =>
        {
            var (me, admin) = Who(http);
            var row = await WithOwner(db, db.Dashboards.Where(d => d.Id == id)).FirstOrDefaultAsync();
            // Someone else's private dashboard is "not found", so its existence is not revealed.
            return row is null || !DashboardRules.CanView(row.Dashboard, me, admin)
                ? Results.NotFound()
                : Results.Ok(ToDto(row.Dashboard, row.OwnerName, me, admin));
        });

        dashboards.MapPost("/", async (DashboardRequest request, HttpContext http, AppDbContext db, TimeProvider time) =>
        {
            var errors = DashboardRules.Validate(request);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }
            var (me, admin) = Who(http);
            var now = time.GetUtcNow();
            var dashboard = new Dashboard
            {
                Name = request.Name.Trim(),
                Description = request.Description,
                Shared = request.Shared,
                OwnerId = me,
                Definition = request.Definition.GetRawText(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Dashboards.Add(dashboard);
            await db.SaveChangesAsync();
            var owner = await db.Users.Where(u => u.Id == me).Select(u => u.DisplayName).FirstAsync();
            return Results.Created($"/api/dashboards/{dashboard.Id}", ToDto(dashboard, owner, me, admin));
        });

        dashboards.MapPut("/{id:guid}", async (Guid id, DashboardRequest request, HttpContext http, AppDbContext db, TimeProvider time) =>
        {
            var (me, admin) = Who(http);
            var row = await WithOwner(db, db.Dashboards.Where(d => d.Id == id)).FirstOrDefaultAsync();
            if (row is null || !DashboardRules.CanView(row.Dashboard, me, admin))
            {
                return Results.NotFound();
            }
            if (!DashboardRules.CanEdit(row.Dashboard, me, admin))
            {
                return Results.Forbid();
            }
            var errors = DashboardRules.Validate(request);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }
            var d = row.Dashboard;
            d.Name = request.Name.Trim();
            d.Description = request.Description;
            d.Shared = request.Shared;
            d.Definition = request.Definition.GetRawText();
            d.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(d, row.OwnerName, me, admin));
        });

        dashboards.MapDelete("/{id:guid}", async (Guid id, HttpContext http, AppDbContext db) =>
        {
            var (me, admin) = Who(http);
            var dashboard = await db.Dashboards.FindAsync(id);
            if (dashboard is null || !DashboardRules.CanView(dashboard, me, admin))
            {
                return Results.NotFound();
            }
            if (!DashboardRules.CanEdit(dashboard, me, admin))
            {
                return Results.Forbid();
            }
            db.Dashboards.Remove(dashboard);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private sealed record Row(Dashboard Dashboard, string OwnerName);

    // The join comes last: EF cannot filter or sort through the Row it projects to.
    private static IQueryable<Row> WithOwner(AppDbContext db, IQueryable<Dashboard> dashboards) =>
        dashboards.Join(db.Users, d => d.OwnerId, u => u.Id, (d, u) => new Row(d, u.DisplayName));

    private static (Guid Me, bool Admin) Who(HttpContext http) => (http.User.UserId(), http.User.IsInRole(Roles.Admin));

    private static DashboardDto ToDto(Dashboard d, string ownerName, Guid me, bool admin)
    {
        using var definition = JsonDocument.Parse(d.Definition);
        return new DashboardDto(
            d.Id, d.Name, d.Description, d.Shared, d.OwnerId, ownerName, DashboardRules.CanEdit(d, me, admin),
            definition.RootElement.Clone(), d.CreatedAt, d.UpdatedAt);
    }
}
