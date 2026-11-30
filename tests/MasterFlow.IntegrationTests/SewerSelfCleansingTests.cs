using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Sewer self-cleansing by tractive force, flushing program and design exceptions (slopes never changed).</summary>
public class SewerSelfCleansingTests
{
    private static readonly SewerSelfCleansingTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input, DesignToolContext? ctx = null) => Tool.Run(input, ctx ?? Us);
    private static ToolTable Table(ToolResult r, string starts) => r.Tables.First(t => t.Title.StartsWith(starts));
    private static IReadOnlyList<object?> Row(ToolTable t, string name) => t.Rows.First(x => (string)x[0]! == name);

    [Fact]
    public void Sample_Runs_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Single(r.Charts);
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    [Fact]
    public void Shear_HalfFullEqualsGammaDOver4S()
    {
        // 8 in. at 0.40 % half full: R = D/4 = 0.1667 ft, τ = 62.4 × 0.1667 × 0.004 = 0.0416 psf = 1.99 Pa.
        double d = 8 / 12.0, s = 0.004;
        double qHalf = SanitarySewerTool.QFull(d, 0.013, s) / 2;
        Assert.Equal(62.4 * d / 4 * s, SewerSelfCleansingTool.Shear(qHalf, d, 0.013, s), 5);
        Assert.Equal(0.004, SewerSelfCleansingTool.SlopeForShear(qHalf, d, 0.013, 62.4 * d / 4 * s), 5);
        // Flow for that shear is the half-full flow.
        Assert.Equal(qHalf, SewerSelfCleansingTool.FlowForShear(d, 0.013, s, 62.4 * d / 4 * s)!.Value, 4);
    }

    [Fact]
    public void GrainMoved_Shields()
    {
        // 1 Pa = 0.020885 psf; d = 0.020885 / (0.06 × 1.65 × 62.4) ft = 1.03 mm.
        Assert.Equal(1.03, SewerSelfCleansingTool.GrainMoved(1 / 47.880259), 2);
    }

    [Fact]
    public void FlatLowFlowLine_IsFlaggedNotSteepened_WithFlushing()
    {
        var r = Run(Sample);
        var t = Table(r, "Tractive force");
        Assert.Equal("self-cleansing daily", Row(t, "S-3")[14]);
        // S-1: 8 in. at the 0.40 % Ten States minimum with 2 gpm average: daily peak 3 gpm.
        var s1 = Row(t, "S-1");
        Assert.Equal(0.4, s1[2]);   // slope unchanged
        double qDay = 2 * 1.5 / 448.831, d = 8 / 12.0;
        double tau = SewerSelfCleansingTool.Shear(qDay, d, 0.013, 0.004) * 47.880259;
        Assert.Equal(Math.Round(tau, 2), s1[8]);
        Assert.True(tau < 1.0);
        Assert.Equal("does not self-clean", s1[14]);
        Assert.Contains(r.Messages, m => m.Code == "W-SX-002" && m.Text.StartsWith("S-1"));
        var e = Row(Table(r, "Design exceptions"), "S-1");
        double need = (double)e[6]!;
        Assert.True(need > 0.4);
        Assert.Equal(1.0, SewerSelfCleansingTool.Shear(qDay, d, 0.013, need / 100) * 47.880259, 2);
        // Flushing: ratio 0.34 → every 3 months; flush flow reaches 2 Pa.
        var f = Row(Table(r, "Flushing"), "S-1");
        Assert.Equal(3.0, f[3]);
        Assert.Equal(2.0, SewerSelfCleansingTool.Shear((double)f[4]! / 448.831, d, 0.013, 0.004) * 47.880259, 1);
        Assert.Equal("cleans only at design peak", Row(t, "S-2")[14]);
    }

    [Fact]
    public void FlushingInterval_FollowsSchedule()
    {
        // A very flat line: ratio below 0.25 → monthly; a custom schedule changes it.
        string flat = Sample.Replace("S-5\t12\t0.22\t0.013\t420\t150\t520", "S-5\t12\t0.05\t0.013\t420\t5\t20");
        var r = Run(flat);
        var row = Row(Table(r, "Flushing"), "S-5");
        double ratio = (double)row[2]!;
        double expect = ratio >= 0.75 ? 12 : ratio >= 0.5 ? 6 : ratio >= 0.25 ? 3 : 1;
        Assert.Equal(expect, row[3]);
        var c = Run(flat.Replace("flush duration = 10", "flush duration = 10\nflushing schedule = 0.5:12, 0:2"));
        Assert.Equal(ratio >= 0.5 ? 12.0 : 2.0, Row(Table(c, "Flushing"), "S-5")[3]);
    }

    [Fact]
    public void LowPeakVelocity_IsADesignException()
    {
        var r = Run(Sample.Replace("S-4\t10\t0.28\t0.013\t400\t80\t300", "S-4\t10\t0.10\t0.013\t400\t20\t60"));
        Assert.Contains(r.Messages, m => m.Code == "W-SX-001" && m.Text.StartsWith("S-4"));
        var e = Row(Table(r, "Design exceptions"), "S-4");
        Assert.Equal(0.1, e[2]);
        double need = (double)e[4]!;
        Assert.Equal(2.0, SewerSelfCleansingTool.Velocity(60 / 448.831, 10 / 12.0, 0.013, need / 100), 2);
    }

    [Fact]
    public void ReadsTheProjectSanitaryDesign()
    {
        var ctx = Us with { ToolInputs = new Dictionary<string, string> { ["sanitary-network"] = new SanitarySewerTool().SampleInput(Us) } };
        var (_, design) = SanitarySewerTool.FlowDesign(ctx.ToolInputs["sanitary-network"], ctx);
        var r = Run("critical shear = 1.0", ctx);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Equal(design!.Pipes.Count, Table(r, "Tractive force").Rows.Count);
        Assert.False(Run("critical shear = 1.0").Succeeded);   // no reaches, no project design
    }

    [Theory]
    [InlineData("critical shear = 0")]
    [InlineData("daily minimum factor = 1.5")]
    [InlineData("flushing schedule = half")]
    [InlineData("[Reaches]\nReach\tDiameter (in)\tSlope (%)\tn\tLength (ft)\tAverage (gpm)\tPeak (gpm)\nA\t8\t0\t0.013\t100\t10\t40")]
    [InlineData("[Reaches]\nReach\tDiameter (in)\tSlope (%)\tn\tLength (ft)\tAverage (gpm)\tPeak (gpm)\nA\t8\t0.4\t0.013\t100\t50\t40")]
    [InlineData("[Reaches]\nReach\tDiameter (in)\tSlope (%)\tn\tLength (ft)\tAverage (gpm)\tPeak (gpm)\nA\t-8\t0.4\t0.013\t100\t10\t40")]
    public void BadInput_IsRejected(string input)
    {
        if (!input.Contains("[Reaches]"))
        {
            string key = input[..input.IndexOf('=')].Trim();
            input = input + "\n" + string.Join("\n", Sample.Split('\n').Where(l => !l.TrimStart().StartsWith(key)));
        }
        Assert.False(Run(input).Succeeded);
    }
}
