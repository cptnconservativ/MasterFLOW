using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Wet well flotation (groundwater and flood) and emergency storage in a power outage.</summary>
public class WetWellBuoyancyTests
{
    private static readonly WetWellBuoyancyTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input) => Tool.Run(input, Us);
    private static double Item(ToolResult r, string table, string startsWith) => (double)r.Tables.First(t => t.Title == table).Rows.First(x => ((string)x[0]!).StartsWith(startsWith))[1]!;

    [Fact]
    public void Sample_Runs_FlagsTheFloodCase_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Equal(["W-WW-002"], r.Messages.Where(m => m.Severity == MessageSeverity.Warning).Select(m => m.Code));
        Assert.Single(r.Charts);
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    [Fact]
    public void Flotation_ByHand()
    {
        // 8 ft ID, 0.67 wall, 1 ft base + 0.5 ext, 0.67 top slab, 12 ft² hatch, 20 ft³ fillet, 19 ft tall, water 13 ft above the bottom.
        var w = new WetWellBuoyancyTool.WetWell(true, 8, 8, 0.67, 1, 0.5, 0.67, 12, 3367, 3386, 3386, 20);
        var (u, c, s) = WetWellBuoyancyTool.Forces(w, 0.5, 3380, 150, 62.4, 120, 125);
        double o = Math.PI * 9.34 * 9.34 / 4, b = Math.PI * 10.34 * 10.34 / 4, i = Math.PI * 16;
        Assert.Equal(62.4 * (b * 1 + o * 12), u, 6);
        Assert.Equal(150 * (b * 1 + (o - i) * (19 - 1 - 0.67) + (o - 12) * 0.67 + 20), c, 6);
        Assert.Equal((b - o) * (6 * 120 + 12 * (125 - 62.4)), s, 6);
        // Without fillet, hatch and with grade at the top it matches the general structure tool.
        var w2 = w with { Fillet = 0, Hatch = Math.PI };
        var g = StructureBuoyancyTool.Forces(new("x", true, 8, 8, 0.67, 1, 0.5, 0.67, 2, 3367, 3386, 3380), 0.5, 150, 62.4, 120, 125);
        var mine = WetWellBuoyancyTool.Forces(w2, 0.5, 3380, 150, 62.4, 120, 125);
        Assert.Equal(g.Uplift, mine.Uplift, 6); Assert.Equal(g.Concrete, mine.Concrete, 6); Assert.Equal(g.Soil, mine.Soil, 6);
    }

    [Fact]
    public void FloodCase_BallastReachesTheFactor()
    {
        var r = Run(Sample);
        var flood = r.Tables[0].Rows[1];
        Assert.Equal("FLOATS", flood[8]);
        double ballast = (double)flood[9]!;
        // Adding that ballast as fillet concrete brings the flood case to FS 1.25 (fillet adds weight, no uplift).
        var fixedRun = Run(Sample.Replace("fillet volume = 20", $"fillet volume = {20 + ballast + 0.05}"));
        Assert.True((double)fixedRun.Tables[0].Rows[1][6]! >= 1.25);
        Assert.DoesNotContain(fixedRun.Messages, m => m.Code == "W-WW-002");
    }

    [Fact]
    public void PipeStorage_MatchesCircleGeometry()
    {
        // Level pipe, half full: πD²/8 per foot. Full: πD²/4.
        Assert.Equal(Math.PI / 8 * 100, WetWellBuoyancyTool.PipeStorage(12, 100, 100, 100, 100.5), 3);
        Assert.Equal(Math.PI / 4 * 100, WetWellBuoyancyTool.PipeStorage(12, 100, 100, 100, 105), 6);
        Assert.Equal(0, WetWellBuoyancyTool.PipeStorage(12, 100, 100, 101, 99));
        // Sloped pipe filled to the upstream invert: the wedge is between empty and full.
        double v = WetWellBuoyancyTool.PipeStorage(8, 400, 100, 102, 102);
        Assert.InRange(v, 0.35 * 0.349 * 400 * 0.5, 0.349 * 400);
    }

    [Fact]
    public void Storage_ByHand_AndDuration()
    {
        var r = Run(Sample);
        // Wet well: π·8²/4 × (3381.5 − 3372.5) = 452.4 ft³ = 3,384 gal.
        var comp = r.Tables.First(t => t.Title.StartsWith("Storage by component")).Rows;
        Assert.Equal(Math.Round(Math.PI * 16 * 9 * 7.4805), (double)comp[0][1]!);
        // MH-1: 4 ft, from 3376.2 to 3381.5 = 5.3 ft.
        Assert.Equal(Math.Round(Math.PI * 4 * 5.3 * 7.4805), (double)comp.First(x => (string)x[0]! == "MH-1")[1]!);
        double total = Item(r, "Emergency storage", "Storage pump on");
        Assert.Equal(Math.Round(total / 300, 1), Item(r, "Emergency storage", "Time at peak"), 1);
        // The tank fills only above the alarm, so the alarm-to-overflow time includes it.
        Assert.True(Item(r, "Emergency storage", "Alarm to overflow") > 60);
    }

    [Fact]
    public void Requirements_FollowTheStandbyArrangement()
    {
        // No standby, 90 min outage, no tank: short, and relying on the sewers alone is flagged (30 TAC 217.63(i)(2)).
        var none = Run(Sample.Replace("standby = portable pump", "standby = none").Replace("tank volume = 15000", "tank volume = 0"));
        Assert.Equal(90, Item(none, "Emergency storage", "Required"));
        Assert.Contains(none.Messages, m => m.Code == "W-WW-004");
        Assert.Contains(none.Messages, m => m.Code == "W-WW-006");
        // 20 minute floor when the outage record is shorter.
        var shortOutage = Run(Sample.Replace("standby = portable pump", "standby = none").Replace("longest outage = 90", "longest outage = 5"));
        Assert.Equal(20, Item(shortOutage, "Emergency storage", "Required"));
        // Permanent generator: no storage time required.
        var gen = Run(Sample.Replace("standby = portable pump", "standby = generator").Replace("tank volume = 15000", "tank volume = 0"));
        Assert.DoesNotContain(gen.Messages, m => m.Code is "W-WW-004" or "W-WW-005");
        Assert.Contains(gen.Messages, m => m.Code == "I-WW-003");
        // Portable pump with a slow crew and no tank: short, and the alarm margin is too small.
        var slow = Run(Sample.Replace("tank volume = 15000", "tank volume = 0"));
        Assert.Contains(slow.Messages, m => m.Code == "W-WW-004");
        Assert.Contains(slow.Messages, m => m.Code == "W-WW-005");
    }

    [Fact]
    public void RinkerSection_IsUsedWhenWallIsBlank()
    {
        var r = Run(Sample.Replace("inside diameter = 8 ", "inside diameter = 5 ").Replace("wall = 0.67", "wall =").Replace("base = 1.0 ", "base = "));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Contains(r.Messages, m => m.Code == "I-WW-001");
    }

    [Fact]
    public void BadInput_IsRefused()
    {
        Assert.Contains(Run(Sample.Replace("overflow elevation = 3381.5", "overflow elevation = 3370")).Messages, m => m.Code == "E-WW-005");
        Assert.Contains(Run(Sample.Replace("shape = round", "shape = oval")).Messages, m => m.Code == "E-WW-003");
        Assert.Contains(Run(Sample.Replace("hatch area = 12", "hatch area = 500")).Messages, m => m.Code == "E-WW-003");
        Assert.Contains(Run(Sample.Replace("groundwater = 3380.0", "")).Messages, m => m.Code == "E-WW-002");
        Assert.Contains(Run(Sample.Replace("standby = portable pump", "standby = prayer")).Messages, m => m.Code == "E-WW-005");
        Assert.Contains(Run(Sample.Replace("average flow = 120", "average flow = 500")).Messages, m => m.Code == "E-WW-005");
        Assert.Contains(Run(Sample.Replace("MH-1	4	3376.2	3388.0", "MH-1	4	3390	3388.0")).Messages, m => m.Code == "E-WW-004");
        // Groundwater below the structure: no uplift.
        var dry = Run(Sample.Replace("groundwater = 3380.0", "groundwater = 3360").Replace("flood elevation = 3384.0", "flood elevation ="));
        Assert.True(dry.Succeeded);
        Assert.Equal("no uplift", dry.Tables[0].Rows[0][8]);
    }
}
