using System.Text.Json;
using EnviroMapper.Api.Data;
using EnviroMapper.Api.Endpoints;

namespace EnviroMapper.Tests;

/// <summary>Dashboards saved on the server (PRACAINYNI-106): what is accepted and who may see or change one.</summary>
public class DashboardTests
{
    private static DashboardRequest Request(string name = "Hala B", string definition = """{"panels":[]}""") =>
        new(name, null, false, JsonDocument.Parse(definition).RootElement);

    [Fact]
    public void AcceptsANamedDashboardWithPanels()
    {
        Assert.Empty(DashboardRules.Validate(Request(definition: """{"panels":[{"type":"timeseries","query":"mode:industry"}]}""")));
    }

    [Theory]
    [InlineData("", "name")]
    [InlineData("   ", "name")]
    public void RefusesABlankName(string name, string field)
    {
        Assert.Contains(field, DashboardRules.Validate(Request(name)).Keys);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"panels":{}}""")]
    [InlineData("""{"title":"x"}""")]
    public void RefusesADefinitionWithoutAPanelList(string definition)
    {
        Assert.Contains("definition", DashboardRules.Validate(Request(definition: definition)).Keys);
    }

    [Fact]
    public void RefusesTooManyPanelsAndTooLargeDefinitions()
    {
        var many = JsonSerializer.Serialize(new { panels = Enumerable.Range(0, DashboardRules.MaxPanels + 1).Select(i => new { i }) });
        Assert.Contains("definition", DashboardRules.Validate(Request(definition: many)).Keys);
        var big = JsonSerializer.Serialize(new { panels = new[] { new { note = new string('x', DashboardRules.MaxDefinitionBytes) } } });
        Assert.Contains("definition", DashboardRules.Validate(Request(definition: big)).Keys);
    }

    [Fact]
    public void OwnersAndAdminsEditOthersOnlySeeShared()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var mine = new Dashboard { Name = "a", OwnerId = owner, Definition = "{}" };
        var shared = new Dashboard { Name = "b", OwnerId = owner, Shared = true, Definition = "{}" };

        Assert.True(DashboardRules.CanView(mine, owner, isAdmin: false));
        Assert.False(DashboardRules.CanView(mine, other, isAdmin: false));
        Assert.True(DashboardRules.CanView(shared, other, isAdmin: false));
        Assert.True(DashboardRules.CanView(mine, other, isAdmin: true));

        Assert.True(DashboardRules.CanEdit(shared, owner, isAdmin: false));
        Assert.False(DashboardRules.CanEdit(shared, other, isAdmin: false));
        Assert.True(DashboardRules.CanEdit(shared, other, isAdmin: true));
    }
}
