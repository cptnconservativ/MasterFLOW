using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using Xunit;

namespace MasterFlow.IntegrationTests;

/// <summary>Misspelled keys and section headings are reported instead of silently falling back to defaults.</summary>
public class InputUsageTests
{
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);

    [Theory]
    [MemberData(nameof(DesignToolTests.ToolIds), MemberType = typeof(DesignToolTests))]
    public void EverySample_HasNoUnusedKeys(string id)
    {
        var tool = DesignTools.Find(id)!;
        var input = tool.SampleInput(Us);
        var r = InputUsage.Run(tool, input, Us, () => tool.Run(input, Us));
        Assert.DoesNotContain(r.Messages, m => m.Code is "W-TL-010" or "W-TL-011");
    }

    [Fact]
    public void MisspelledKey_IsReportedWithSuggestion()
    {
        var tool = DesignTools.Find("low-pressure-sewer")!;
        var input = tool.SampleInput(Us).Replace("min velocity = 2.5", "min velocty = 3.5");
        var r = InputUsage.Run(tool, input, Us, () => tool.Run(input, Us));
        var w = Assert.Single(r.Messages, m => m.Code == "W-TL-010");
        Assert.Contains("\"min velocty\"", w.Text);
        Assert.Contains("did you mean \"min velocity\"", w.Text);
    }

    [Fact]
    public void MisspelledSection_IsReported()
    {
        var tool = DesignTools.Find("low-pressure-sewer")!;
        var input = tool.SampleInput(Us).Replace("[Pump curve]", "[Pump curv]");
        var r = InputUsage.Run(tool, input, Us, () => tool.Run(input, Us));
        Assert.Contains(r.Messages, m => m.Code == "W-TL-011" && m.Text.Contains("[Pump curv]") && m.Text.Contains("[Pump curve]"));
    }

    [Fact]
    public void ClosestMatch_OnlySuggestsNearWords()
    {
        Assert.Equal("slope", InputUsage.Closest("slop", ["slope", "length"]));
        Assert.Null(InputUsage.Closest("discharge", ["slope", "length"]));
    }
}


public class InputUsageErrorRunTests
{
    [Fact]
    public void FailedRun_ReportsOnlyLikelyTypos()
    {
        var us = new DesignToolContext(UnitSystem.USCustomary);
        var tool = DesignTools.Find("low-pressure-sewer")!;
        var input = tool.SampleInput(us).Replace("method = rational", "method = bogus") + "\nmy own note = 5\nmin velocty = 3\n";
        var r = InputUsage.Run(tool, input, us, () => tool.Run(input, us));
        Assert.False(r.Succeeded);
        Assert.DoesNotContain(r.Messages, m => m.Text.Contains("my own note"));
    }
}
