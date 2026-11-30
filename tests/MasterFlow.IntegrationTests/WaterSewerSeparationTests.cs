using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Water main and sewer separation (Ten States §38.3, IDCM §3.9.12/§3.12.13): crossings, side-by-side runs, manholes, services, fixes.</summary>
public class WaterSewerSeparationTests
{
    private static readonly WaterSewerSeparationTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private const string Head = "[Lines]\nName, Type, Size (in.), Northing, Easting, Elev, Ref, Ground\n";

    private static ToolResult Run(string input, DesignToolContext? ctx = null) => Tool.Run(input, ctx ?? Us);
    private static List<IReadOnlyList<object?>> Findings(ToolResult r) => [.. r.Tables.Single(t => t.Title == "Separation findings").Rows];
    private static List<IReadOnlyList<object?>> Crossings(ToolResult r) => [.. r.Tables.Single(t => t.Title == "Crossings").Rows];
    private static string Ok(ToolResult r) => string.Join("\n", r.Messages.Select(m => m.Text));

    [Fact]
    public void Sample_Runs_AndSiIsRefused()
    {
        var r = Run(Tool.SampleInput(Us));
        Assert.True(r.Succeeded, Ok(r));
        Assert.Equal(4, Crossings(r).Count);
        Assert.Contains(Findings(r), f => (string)f[1]! == "CLASH" && (string)f[3]! == "ST-1");
        Assert.Contains(Findings(r), f => (string)f[1]! == "HORIZONTAL" && (string)f[2]! == "WM-2" && (string)f[3]! == "SS-A");
        Assert.False(Tool.Run(Tool.SampleInput(Us), new DesignToolContext(UnitSystem.SI)).Succeeded);
        Assert.NotNull(DesignTools.Find("water-sewer-separation"));
        Assert.Equal("Sanitary sewers", DesignToolCatalog.Category(Tool));
    }

    [Theory]
    [InlineData(8, 9.05)]
    [InlineData(12, 13.20)]
    [InlineData(16, 17.40)]
    public void WaterOd_IsDuctileIronC900(double d, double od) => Assert.Equal(od, WaterSewerSeparationTool.OutsideDiameter(WaterSewerSeparationTool.Kind.Water, d));

    [Fact]
    public void SewerOd_IsPvcThenRcpWallB()
    {
        Assert.Equal(8.40, WaterSewerSeparationTool.OutsideDiameter(WaterSewerSeparationTool.Kind.Sanitary, 8));
        Assert.Equal(24.803, WaterSewerSeparationTool.OutsideDiameter(WaterSewerSeparationTool.Kind.Sanitary, 24));
        Assert.Equal(36 + 2 * 4, WaterSewerSeparationTool.OutsideDiameter(WaterSewerSeparationTool.Kind.Storm, 36));
    }

    [Theory]
    [InlineData(8, 6.0)]
    [InlineData(12, 6.0)]
    [InlineData(16, 5.5)]
    [InlineData(20, 5.0)]
    [InlineData(24, 5.0)]
    public void MinBury_IsIdcmTable(double d, double bury) => Assert.Equal(bury, WaterSewerSeparationTool.MinBury(d));

    [Fact]
    public void ShortCrossing_HandCalc_AndRaiseFixWithBury()
    {
        // Water 8 in. (OD 9.05) top 101.00: bottom 100.246. Sewer 8 in. invert 99.00: center 99.333, OD 8.40, top 99.683.
        // Clearance 0.563 ft; short 1.5 − 0.563 = 0.937. Raising the water 0.94 ft leaves 108.0 − 101.937 = 6.06 ft bury (≥ 6.0).
        var r = Run(Head + "WM, water, 8, 0, 50, 101.0, top, 108.0\nWM, water, 8, 100, 50, 101.0, top, 108.0\nSS, sanitary, 8, 50, 0, 99.0, invert\nSS, sanitary, 8, 50, 100, 99.0, invert\n");
        Assert.True(r.Succeeded, Ok(r));
        var f = Findings(r).Single();
        Assert.Equal("VERTICAL", f[1]);
        Assert.Equal(0.56, (double)f[7]!, 2);
        Assert.Equal(0.94, (double)f[8]!, 2);
        Assert.Contains("raise WM 0.94 ft (bury 6.06 ft", (string)f[9]!);
        // Lowering the level sewer: crossing at mid-length, so the downstream end drops 2 × 0.937 = 1.87 ft (0 % → 1.87 %).
        Assert.Contains("dropping its downstream end 1.87 ft (slope 0.00 % → 1.87 %", (string)f[9]!);
        // Encasement: 10 ft each side at 90° plus the water OD = 20.75 → 21 ft.
        Assert.Contains("21 ft along SS", (string)f[9]!);
        var c = Crossings(r).Single();
        Assert.Equal(90.0, c[6]);
        Assert.Equal(7.0, (double)c[13]!, 2);      // bury 108 − 101
        Assert.Equal(9.6, (double)c[14]!, 1);      // joints 10 ft each way − 0.35 ft sewer radius
    }

    [Fact]
    public void RaiseFix_ReportsWhenBuryWouldBeTooShallow()
    {
        var r = Run(Head + "WM, water, 8, 0, 50, 101.0, top, 107.5\nWM, water, 8, 100, 50, 101.0, top, 107.5\nSS, sanitary, 8, 50, 0, 99.0, invert\nSS, sanitary, 8, 50, 100, 99.0, invert\n");
        Assert.Contains("not possible: bury would be 5.56 ft, under the 6.0 ft minimum", (string)Findings(r).Single()[9]!);
    }

    [Fact]
    public void CrossingAtExactly18Inches_Passes()
    {
        // Water bottom = sewer top + 1.5: sewer top 99.683 → water bottom 101.183 → water top 101.937.
        var r = Run(Head + "WM, water, 8, 0, 50, 101.9375, top\nWM, water, 8, 100, 50, 101.9375, top\nSS, sanitary, 8, 50, 0, 99.0, invert\nSS, sanitary, 8, 50, 100, 99.0, invert\n");
        Assert.Empty(Findings(r));
        Assert.Equal("OK", Crossings(r).Single()[12]);
    }

    [Fact]
    public void WaterBelow_WithRoom_IsAllowedButNoted_WithoutRoomGivesLowerAndOverFixes()
    {
        string sewer = "SS, sanitary, 8, 50, 0, 105.0, invert\nSS, sanitary, 8, 50, 100, 105.0, invert\n";
        var ok = Run(Head + "WM, water, 8, 0, 50, 102.0, top\nWM, water, 8, 100, 50, 102.0, top\n" + sewer);
        Assert.Equal("OK, water below (above preferred)", Crossings(ok).Single()[12]);
        Assert.Equal("WATER BELOW", Findings(ok).Single()[1]);
        Assert.DoesNotContain(ok.Messages, m => m.Code == "W-WS-006");
        // Sewer bottom 105.333 − 0.35 = 104.983; water top 104.0 → 0.983 clear, short 0.517.
        var bad = Run(Head + "WM, water, 8, 0, 50, 104.0, top\nWM, water, 8, 100, 50, 104.0, top\n" + sewer);
        var f = Findings(bad).Single();
        Assert.Equal("VERTICAL, WATER BELOW", f[1]);
        Assert.Equal(0.52, (double)f[8]!, 2);
        Assert.Contains("lower WM 0.52 ft", (string)f[9]!);
        Assert.Contains("take WM over the sewer", (string)f[9]!);
    }

    [Fact]
    public void Clash_IsReportedWithNegativeClearance()
    {
        var r = Run(Head + "WM, water, 8, 0, 50, 100.0, top\nWM, water, 8, 100, 50, 100.0, top\nSS, sanitary, 8, 50, 0, 99.0, invert\nSS, sanitary, 8, 50, 100, 99.0, invert\n");
        var f = Findings(r).Single();
        Assert.Equal("CLASH", f[1]);
        Assert.True((double)f[7]! < 0);
        Assert.Contains(r.Messages, m => m.Code == "W-WS-005");
    }

    [Fact]
    public void Parallel_GravitySewerGetsSeparateTrenchOption_ForceMainDoesNot()
    {
        // 6 ft apart center to center: edge = 6 − 0.377 − 0.35 = 5.27 ft, short 4.73; water bottom 2 ft above sewer top.
        string w = "WM, water, 8, 0, 0, 104.0, top\nWM, water, 8, 0, 200, 104.0, top\n";
        var g = Run(Head + w + "SS, sanitary, 8, 6, 0, 101.0, invert\nSS, sanitary, 8, 6, 200, 100.0, invert\n");
        var f = Findings(g).Single();
        Assert.Equal("HORIZONTAL", f[1]);
        Assert.Equal(5.27, (double)f[7]!, 2);
        Assert.Contains("separate trench", (string)f[9]!);
        Assert.Contains("close for about 200 ft", (string)f[9]!);
        var fm = Run(Head + w + "FM, force main, 6, 6, 0, 101.0, invert\nFM, force main, 6, 6, 200, 100.0, invert\n");
        Assert.Contains("separate-trench allowance is for gravity sewers", (string)Findings(fm).Single()[9]!);
        // 10 ft clear passes.
        var far = Run(Head + w + "SS, sanitary, 8, 11, 0, 101.0, invert\nSS, sanitary, 8, 11, 200, 100.0, invert\n");
        Assert.Empty(Findings(far));
    }

    [Fact]
    public void NearACrossing_TheCrossingGoverns_NotAHorizontalFinding()
    {
        // Both lines have a vertex 5–10 ft from the crossing; the legs next to it are within 10 ft of the other line only there.
        var r = Run(Head + "WM, water, 8, 0, 50, 104.0, top\nWM, water, 8, 55, 50, 104.0, top\nWM, water, 8, 155, 50, 104.0, top\nSS, sanitary, 8, 50, 0, 99.0, invert\nSS, sanitary, 8, 50, 40, 99.0, invert\nSS, sanitary, 8, 50, 60, 99.0, invert\n");
        Assert.True(r.Succeeded, Ok(r));
        Assert.DoesNotContain(Findings(r), f => (string)f[1]! == "HORIZONTAL");
        Assert.Single(Crossings(r));
    }

    [Fact]
    public void SkewedCrossing_JointDistanceFollowsTheAngle()
    {
        // Sewer at 30° to the water main: joints 10 ft along the main are 10 sin 30° = 5 ft from the sewer centerline − 0.35.
        double dn = 100 * Math.Sin(Math.PI / 6), de = 100 * Math.Cos(Math.PI / 6);
        var r = Run(Head + $"WM, water, 8, 0, -50, 110.0, top\nWM, water, 8, 0, 150, 110.0, top\nSS, sanitary, 8, {-dn / 2}, {-de / 2 + 50}, 99.0, invert\nSS, sanitary, 8, {dn / 2}, {de / 2 + 50}, 99.0, invert\n");
        var c = Crossings(r).Single();
        Assert.Equal(30.0, (double)c[6]!, 0);
        Assert.Equal(4.6, (double)c[14]!, 1);
        Assert.Contains(r.Messages, m => m.Code == "I-WS-003");
    }

    [Fact]
    public void SanitaryDesign_FromTheProject_WithManholeCoordinates()
    {
        var san = new SanitarySewerTool();
        var ctx = Us with { ToolInputs = new Dictionary<string, string> { ["sanitary-network"] = san.SampleInput(Us) } };
        string mhs = "[Manholes]\nName, Northing, Easting\nMH-1, 1000, 1000\nMH-2, 1000, 1350\nMH-3, 1000, 1730\nMH-4, 1300, 1730\nMH-5, 600, 1730\nMH-6, 600, 2050\n";
        // A water main crossing S-1, and one running 4 ft beside S-1 and S-2 past MH-2 (1.12 ft from its wall).
        var r = Run(mhs + Head + "WM-1, water, 8, 900, 1175, 3405.0, top\nWM-1, water, 8, 1100, 1175, 3405.0, top\nWM-2, water, 8, 1004, 1300, 3405.0, top\nWM-2, water, 8, 1004, 1400, 3405.0, top\n", ctx);
        Assert.True(r.Succeeded, Ok(r));
        Assert.Contains(Crossings(r), c => ((string)c[2]!).StartsWith("S-1"));
        var m = Findings(r).Single(f => (string)f[1]! == "MANHOLE");
        Assert.Equal("MH-2", m[3]);
        Assert.Equal(4 - 2.5 - 9.05 / 24, (double)m[7]!, 2);
        Assert.Contains(Findings(r), f => (string)f[1]! == "HORIZONTAL" && (string)f[2]! == "WM-2");
        Assert.Contains("sanitary design (5 sewers)", r.Summary[0]);
        // Without coordinates the sewers are left out with a warning.
        var none = Run(Head + "WM-1, water, 8, 900, 1175, 3405.0, top\nWM-1, water, 8, 1100, 1175, 3405.0, top\n", ctx);
        Assert.Contains(none.Messages, m => m.Code == "W-WS-002");
    }

    [Fact]
    public void ProjectNetworks_TypedByNameOrTable_WaterThroughManholeIsFlagged()
    {
        NetworkPipe P(string n, string f, string t, double d, double l, double ui, double di) => new() { Name = n, From = f, To = t, Rise = d, Span = d, Length = l, UpstreamInvert = ui, DownstreamInvert = di, Discharge = 1 };
        NetworkStructure S(string n, double rim, double dn, double de) => new() { Name = n, RimElevation = rim, Northing = dn, Easting = de };
        var san = new StormNetwork { Name = "SAN Main", Structures = [S("A", 110, 0, 0), S("B", 110, 0, 300)], Pipes = [P("SP1", "A", "B", 8 / 12.0, 300, 100, 99)] };
        var wtr = new StormNetwork { Name = "Proposed WM", Structures = [S("V1", 110, -50, 150), S("V2", 110, 50, 150), S("V3", 110, 1, 300)], Pipes = [P("W1", "V1", "V2", 8 / 12.0, 100, 103.5, 103.5), P("W2", "V2", "V3", 8 / 12.0, 150, 103.5, 103.5)] };
        var ctx = Us with { Networks = [(san, null), (wtr, null)] };
        var r = Run("", ctx);
        Assert.True(r.Succeeded, Ok(r));
        var c = Crossings(r).Single();
        Assert.Equal("Proposed WM W1", c[1]);
        // Rims for bury: 110 − water top (invert 103.5 + 0.333 + OD/2 0.377 = 104.21) = 5.79.
        Assert.Equal(5.79, (double)c[13]!, 2);
        // W2 ends 1 ft from manhole B (5 ft OD): the water main passes through it.
        Assert.Contains(Findings(r), f => (string)f[1]! == "THROUGH MANHOLE" && (string)f[3]! == "SAN Main B");
        // Typed under [Networks] as skip: no water mains left.
        Assert.False(Run("[Networks]\nName, Type\nProposed WM, skip\n", ctx).Succeeded);
    }

    [Fact]
    public void Services_IdcmRules()
    {
        var r = Run(Tool.SampleInput(Us));
        var s = r.Tables.Single(t => t.Title.StartsWith("Service lines")).Rows;
        Assert.Equal("OK", s[0][5]);
        Assert.Equal("EXCEPTION (request)", s[1][5]);
        Assert.Equal("FAILS", s[2][5]);
        var cased = Run("[Services]\nLot, Horizontal, Below, Rock, Casing\nL, 2, 0, yes, yes\nM, 0.5, 20, yes, no\n");
        Assert.Equal("EXCEPTION (request)", cased.Tables.Single(t => t.Title.StartsWith("Service")).Rows[0][5]);
        Assert.Equal("FAILS", cased.Tables.Single(t => t.Title.StartsWith("Service")).Rows[1][5]);
    }

    [Theory]
    [InlineData("horizontal separation = -1\n")]
    [InlineData("water pipe length = 0\n")]
    public void BadSettings_AreErrors(string line) => Assert.False(Run(line + Head + "WM, water, 8, 0, 0, 100, top\nWM, water, 8, 0, 10, 100, top\n").Succeeded);

    [Fact]
    public void BadRows_AreErrors()
    {
        Assert.False(Run("[Lines]\nName, Size\nWM, 8\n").Succeeded);
        Assert.False(Run(Head + "WM, gas, 8, 0, 0, 100, top\n").Succeeded);
        Assert.False(Run(Head + "WM, water, -8, 0, 0, 100, top\n").Succeeded);
        Assert.False(Run(Head + "WM, water, 8, x, 0, 100, top\n").Succeeded);
        Assert.False(Run("").Succeeded);   // nothing to check
    }
}
