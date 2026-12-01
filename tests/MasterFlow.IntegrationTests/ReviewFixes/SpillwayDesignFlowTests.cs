using MasterFlow.Application.Tools;

namespace MasterFlow.IntegrationTests.ReviewFixes;

/// <summary>
/// Review defect 1: the emergency spillway check must use the largest unattenuated 100-yr inflow (no pond storage,
/// principal outlet blocked), not the peak of the storm duration that governs the pond stage.
/// </summary>
public class SpillwayDesignFlowTests
{
    private static string Sample(string berm = "106.70")
    {
        var t = new DetentionTool();
        return t.SampleInput(DesignToolTests.Ctx()).Replace("top of berm = 107.0", $"top of berm = {berm}");
    }

    private static IReadOnlyList<object?> Row(ToolResult r, string item) => r.Tables[1].Rows.Single(x => (string)x[0]! == item);

    [Fact]
    public void ShippedExample_Berm106_70_FailsFreeboard_AtTheTcPeakInflow()
    {
        var r = new DetentionTool().Run(Sample(), DesignToolTests.Ctx());
        Assert.True(r.Succeeded, string.Join("\n", r.Messages));
        var row100 = r.Tables[0].Rows.Single(x => (string)x[0]! == "100-yr");
        Assert.Equal(23.01, (double)row100[2]!, 2);          // the 60-min storm governs the pond stage
        Assert.Equal(60, (double)row100[1]!, 6);
        Assert.Equal(48.98, (double)row100[^1]!, 2);          // largest unattenuated inflow: Td = tc = 15 min
        var fb = Row(r, "Freeboard");
        Assert.Equal(0.82, (double)fb[2]!, 2);
        Assert.Equal("FAILS", fb[3]);
        Assert.Contains("48.98 cfs", (string)fb[1]!);
        Assert.Contains("no pond storage", (string)fb[1]!);
        Assert.Contains(r.Messages, m => m.Code == "I-DT-005" && m.Text.Contains("48.98") && m.Text.Contains("15-min"));
    }

    [Fact]
    public void ExplicitSpillwayDesignQ_StillOverridesTheDefault()
    {
        var r = new DetentionTool().Run(Sample().Replace("top of berm = 106.70", "top of berm = 106.70\nspillway design Q = 23.01"), DesignToolTests.Ctx());
        var fb = Row(r, "Freeboard");
        Assert.Equal(1.15, (double)fb[2]!, 2);
        Assert.Equal("OK", fb[3]);
        Assert.Contains("entered spillway design Q", (string)fb[1]!);
    }

    [Fact]
    public void TrickleChannelAndInletProtection_UseTheUnattenuatedPeak()
    {
        var r = new DetentionTool().Run(Sample(), DesignToolTests.Ctx());
        var tr = Row(r, "Trickle channel capacity");
        Assert.Contains($"{0.02 * 48.98:F2} cfs", (string)tr[1]!);
        Assert.Contains(r.Messages, m => m.Code == "I-DT-001" && m.Text.Contains("48.98"));
    }

    [Fact]
    public void HydrographMode_SpillwayUsesTheEnteredPeak()
    {
        // Two durations entered as one 100-yr column cannot happen; the peak of the entered table is the unattenuated peak.
        var r = new DetentionTool().Run(DetentionRoutingValidationTests.ValidationInput, DesignToolTests.Ctx());
        Assert.Contains("120.00 cfs", (string)Row(r, "Freeboard")[1]!);
    }
}
