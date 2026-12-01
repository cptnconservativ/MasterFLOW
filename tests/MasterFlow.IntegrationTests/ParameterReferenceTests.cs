using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using Xunit;

namespace MasterFlow.IntegrationTests;

/// <summary>The Parameters list and "add missing keys" read a tool's documented inputs from its sample.</summary>
public class ParameterReferenceTests
{
    private const string Sample = """
        # demo
        slope = 0.02          # ft/ft, IDCM 4.2
        n = 0.013
        [BMP 1]
        area = 2.5            # ac
        [Reaches]
        Name, Length (ft)
        R1, 100
        """;

    [Fact]
    public void FromSample_ReadsKeysNotesAndTables()
    {
        var p = ParameterReference.FromSample(Sample);
        Assert.Equal(["slope", "n", "[BMP 1] area", "[Reaches] table"], p.Select(x => x.Display));
        Assert.Equal("ft/ft, IDCM 4.2", p[0].Note);
        Assert.Equal("0.02", p[0].SampleValue);
        Assert.Equal("BMP 1.area", p[2].FullKey);
        Assert.Equal("Columns: Name, Length (ft)", p[3].Note);
    }

    [Fact]
    public void AddMissing_CommentsThemOut_BeforeTheFirstSection_AndChangesNoResult()
    {
        var input = "n = 0.015\n[Reaches]\nName, Length (ft)\nR1, 50\n";
        var added = ParameterReference.AddMissingAsComments(input, Sample);
        Assert.Contains("# slope = 0.02    # ft/ft, IDCM 4.2", added);
        Assert.Contains("# [BMP 1] area = 2.5", added);
        Assert.True(added.IndexOf("# slope", StringComparison.Ordinal) < added.IndexOf("[Reaches]", StringComparison.Ordinal));
        var parsed = ToolInput.Parse(added);
        Assert.Empty(parsed.Errors);
        Assert.False(parsed.Has("slope"));
        Assert.Equal("0.015", parsed.Text("n"));
        Assert.Single(parsed.Rows("Reaches"));
        Assert.Equal(added, ParameterReference.AddMissingAsComments(added, Sample));   // a second press adds nothing
    }

    [Theory]
    [MemberData(nameof(DesignToolTests.ToolIds), MemberType = typeof(DesignToolTests))]
    public void EveryTool_AddingMissingKeysToAnEmptyInput_LeavesItParseable(string id)
    {
        var us = new DesignToolContext(UnitSystem.USCustomary);
        var tool = DesignTools.Find(id)!;
        var text = ParameterReference.AddMissingAsComments("", tool.SampleInput(us));
        Assert.Empty(ToolInput.Parse(text).Errors);
        Assert.All(text.Split('\n'), l => Assert.True(l.Trim().Length == 0 || l.TrimStart().StartsWith('#'), l));
    }
}
