using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Sanitary service area and population projection (IDCM §3.12.2 EDUs and flows by basin) and the tools that take its loads.</summary>
public class SanitaryServiceAreaTests
{
    private static readonly SanitaryServiceAreaTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static string Ok(ToolResult r) => string.Join("\n", r.Messages.Select(m => m.Text));
    private static IReadOnlyList<object?> Total(ToolResult r) => r.Tables.Single(t => t.Title == "Basin totals").Rows.Single(x => (string)x[0]! == "Service area");

    // The sewers of the build-out tool's sample (MH-20 … MH-24), with no loads.
    private const string Network = """
        criteria = Rapid City
        [Manholes]
        Name	Rim	Deflection (deg)
        MH-20	3462.10	0
        MH-21	3458.40	0
        MH-22	3455.20	30
        MH-23	3452.60	0
        MH-24	3449.90	0
        [Pipes]
        Name	From	To	Length (ft)	Diameter (in)	Up invert	Down invert	n
        B-1	MH-20	MH-21	450	10	3452.00	3450.80	0.013
        B-2	MH-21	MH-22	460	15	3450.60	3449.75	0.013
        B-3	MH-22	MH-23	440	15	3449.50	3448.95	0.013
        B-4	MH-23	MH-24	470	18	3448.80	3448.20	0.013
        """;

    [Fact]
    public void Sample_Runs_AndSiIsRefused()
    {
        var r = Tool.Run(Sample, Us);
        Assert.True(r.Succeeded, Ok(r));
        Assert.Contains(r.Messages, m => m.Code == "W-SV-003");   // default zoning densities
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
        Assert.Equal("Sanitary sewers", DesignToolCatalog.Category(Tool));
        Assert.Single(r.Files);
    }

    [Fact]
    public void BuildOut_HandCalc()
    {
        // DU: A 60×5 + 90×5 = 750, B 150×7 = 1050, C 25×25 = 625, D park forest 18 × 0.3333 (3-acre lots) = 6.0 → 2431.0;
        // population 2431.0 × 2.65 = 6442.15. Residential Qave 100 × 6442.15 / 1440 = 447.37 gpm; commercial 3 × (12 + 40) = 156 gpm.
        // EDU = 603.37 × 1440 / 265 = 3278.7. Peak: RF(6442) = 0.775, RF(52 ac) = 1.0: 447.37×4.2×0.775 + 156×1.7 = 1721.4 gpm.
        var t = Total(Tool.Run(Sample, Us));
        Assert.Equal(6442.0, (double)t[4]!, 0);
        Assert.Equal(3278.7, (double)t[6]!, 1);
        Assert.Equal(603.37, (double)t[8]!, 2);
        Assert.Equal(1721.4, (double)t[10]!, 1);
        // Base year 2026: 306.0 DU → 810.9 people, 56.31 + 36 gpm; RF(811) = 0.955: 56.31×4.2×0.955 + 36×1.7 = 287.1 gpm.
        Assert.Equal(811.0, (double)t[3]!, 0);
        Assert.Equal(92.31, (double)t[7]!, 2);
        Assert.Equal(287.1, (double)t[9]!, 1);
    }

    [Fact]
    public void DefaultDensities_LdrFiveMdrTwentyFive_NoWarningWhenOnlyConfirmedZones()
    {
        var pr = SanitaryServiceAreaTool.Project(Sample, out _)!;
        Assert.Equal(5.0, pr.Parts.First(x => x.Zone.Zone == "LDR").Zone.DuPerAc);
        Assert.Equal(25.0, pr.Parts.First(x => x.Zone.Zone == "MDR").Zone.DuPerAc);
        var r = Tool.Run("base year = 2026\nbuild-out year = 2030\n[Basins]\nBasin\tManhole\tZone\tArea (ac)\tBuilt (%)\nA\tMH-1\tLDR\t10\t100\nB\tMH-1\tMDR\t5\t100\n", Us);
        Assert.True(r.Succeeded, Ok(r));
        Assert.DoesNotContain(r.Messages, m => m.Code == "W-SV-003");
    }

    [Fact]
    public void DefaultDensity_HdrIsFortyDwellingsPerAcre_AndConfirmed()
    {
        // Kyle, 2026-11-30: HDR is calculated at 40 DU/ac. 10 ac × 40 = 400 DU, no "typical density" warning.
        var r = Tool.Run("base year = 2026\nbuild-out year = 2030\n[Basins]\nBasin\tManhole\tZone\tArea (ac)\tBuilt (%)\nA\tMH-1\tHDR\t10\t100\n", Us);
        Assert.True(r.Succeeded, Ok(r));
        Assert.DoesNotContain(r.Messages, m => m.Code == "W-SV-003");
        var pr = SanitaryServiceAreaTool.Project("base year = 2026\nbuild-out year = 2030\n[Basins]\nBasin\tManhole\tZone\tArea (ac)\tBuilt (%)\nA\tMH-1\tHDR\t10\t100\n", out _)!;
        Assert.Equal(40.0, pr.Parts.Single().Zone.DuPerAc);
    }

    [Fact]
    public void ParkForest_IsThreeAcreLots_AndOldCodesStillRead()
    {
        // Kyle, 2026-12-01: PF develops as 3-acre residential lots; codes are GA and LDR (GAD and LDR-1 still read).
        var pr = SanitaryServiceAreaTool.Project("base year = 2026\nbuild-out year = 2030\n[Basins]\nBasin\tManhole\tZone\tArea (ac)\tBuilt (%)\nA\tMH-1\tPF\t30\t100\nB\tMH-1\tLDR-1\t10\t100\nC\tMH-1\tGAD\t10\t100\n", out _)!;
        var pf = pr.Parts.Single(x => x.Zone.Zone == "PF").Zone;
        Assert.Equal(SanitaryLandUse.Residential, pf.Use);
        Assert.Equal(1.0 / 3, pf.DuPerAc, 3);
        Assert.Equal(5.0, pr.Parts.Single(x => x.Zone.Zone == "LDR").Zone.DuPerAc);
        Assert.Contains(pr.Parts, x => x.Zone.Zone == "GA");
        Assert.Equal("LDR", MasterFlow.Application.Feasibility.RapidCityZoning.Find("LDR-1")!.Code);
        Assert.Equal("GA", MasterFlow.Application.Feasibility.RapidCityZoning.Find("gad")!.Code);
        Assert.Equal("PF", MasterFlow.Application.Feasibility.RapidCityZoning.Find("PF")!.Code);
    }

    [Fact]
    public void Growth_IsLinearFromStartToEnd_LikeTheBuildoutTool()
    {
        var part = new SanitaryServiceAreaTool.BasinPart("A", "MH-20", new("LDR", SanitaryLandUse.Residential, 4, null, ""), 90, 0, 2027, 2040);
        Assert.Equal(0.0, part.Share(2027));
        Assert.Equal(6.0 / 13, part.Share(2033), 10);
        Assert.Equal(1.0, part.Share(2040));
        var half = part with { BuiltPct = 50 };
        Assert.Equal(0.5 + 0.5 * 6.0 / 13, half.Share(2033), 10);
        var once = part with { End = 2027 };
        Assert.Equal(0.0, once.Share(2026));
        Assert.Equal(1.0, once.Share(2027));
    }

    [Fact]
    public void Projection_TableRunsEveryFiveYearsToBuildOut()
    {
        var r = Tool.Run(Sample, Us);
        var rows = r.Tables.Single(t => t.Title == "Projection by year").Rows;
        Assert.Equal([2026.0, 2031.0, 2036.0, 2041.0, 2046.0, 2051.0, 2056.0], rows.Select(x => (double)x[0]!));
        // 2041: everything but B (2032–2050: 9/18 built) is in. DU = 750 + 525 + 625 + 6 (PF, 3-acre lots) = 1906.
        Assert.Equal(1906.0, (double)rows[3][2]!, 0);
    }

    [Fact]
    public void SanitaryNetwork_TakesTheLoadsFromTheProject()
    {
        var ctx = Us with { ToolInputs = new Dictionary<string, string> { [SanitaryServiceAreaTool.ToolId] = Sample } };
        var r = new SanitarySewerTool().Run(Network, ctx, out var layout);
        Assert.True(r.Succeeded, Ok(r));
        Assert.Contains(r.Messages, m => m.Code == "I-SS-020");
        Assert.Equal(603.37, layout!.Sewers.Single(s => s.Name == "B-4").QaveGpm, 2);
        // The same as pasting the generated [Loads].
        string loads = SanitaryServiceAreaTool.Project(Sample, out _)!.LoadsTable(2056);
        var pasted = new SanitarySewerTool().Run(Network + "\n" + loads, Us, out var layout2);
        Assert.True(pasted.Succeeded, Ok(pasted));
        Assert.Equal(layout2!.Sewers.Single(s => s.Name == "B-4").QpeakGpm, layout.Sewers.Single(s => s.Name == "B-4").QpeakGpm, 6);
        // Its own [Loads] win.
        var own = new SanitarySewerTool().Run(Network + "\n[Loads]\nManhole\tLand use\tArea (ac)\tDU/ac\nMH-20\tResidential\t10\t4\n", ctx, out var layout3);
        Assert.DoesNotContain(own.Messages, m => m.Code == "I-SS-020");
        Assert.Equal(100 * 10 * 4 * 2.65 / 1440, layout3!.Sewers.Single(s => s.Name == "B-4").QaveGpm, 6);
    }

    [Fact]
    public void LoadsYear_Base_WritesTodaysLoads()
    {
        var pr = SanitaryServiceAreaTool.Project(Sample.Replace("loads year = build-out", "loads year = base"), out _)!;
        Assert.Equal(2026, pr.LoadsYear);
        var rows = ToolInput.Parse(pr.LoadsTable(pr.LoadsYear)).Rows("Loads");
        Assert.Equal(3, rows.Count);   // A's 60 built acres, C's 12 commercial acres and D's 18 park forest acres
        Assert.False(SanitaryServiceAreaTool.Project(Sample.Replace("loads year = build-out", "loads year = soon"), out _) is not null);
    }

    [Fact]
    public void Buildout_TakesLoadsAndGrowthFromTheProject_SameAsPasted()
    {
        var ctx = Us with { ToolInputs = new Dictionary<string, string> { [SanitaryServiceAreaTool.ToolId] = Sample } };
        var bo = new SanitaryBuildoutTool();
        var fromProject = bo.Run(Network, ctx);
        Assert.True(fromProject.Succeeded, Ok(fromProject));
        Assert.Contains(fromProject.Messages, m => m.Code == "I-BO-010");
        var pr = SanitaryServiceAreaTool.Project(Sample, out _)!;
        var pasted = bo.Run($"base year = 2026\nbuild-out year = 2056\n{Network}\n{pr.BuildoutTables()}", Us);
        Assert.True(pasted.Succeeded, Ok(pasted));
        Assert.Equal(pasted.Summary, fromProject.Summary);
    }

    [Fact]
    public void OwnZoning_AndCustomRateZoneBecomesAFlowLoad()
    {
        string input = """
            base year = 2026
            build-out year = 2036
            [Zoning]
            Zone	Land use	DU/ac	Rate (gpm/ac)
            R1	Residential	3
            SCH	Public		1.5
            [Basins]
            Basin	Manhole	Zone	Area (ac)	Built (%)	Start year	End year
            X	MH-1	R1	100	50	2030	2034
            X	MH-1	SCH	20	100
            """;
        var r = Tool.Run(input, Us);
        Assert.True(r.Succeeded, Ok(r));
        Assert.DoesNotContain(r.Messages, m => m.Code == "W-SV-003");
        var loads = r.Tables.Single(t => t.Title.StartsWith("Loads for")).Rows;
        Assert.Contains(loads, x => (string)x[1]! == "Flow" && (string)x[5]! == "30" && (string)x[6]! == "1.2");
        // 2026: 50 ac × 3 = 150 DU → 397.5 people → 27.6 gpm + 30 gpm school.
        var t = Total(r);
        Assert.Equal(57.6, (double)t[7]!, 1);
        // Growth rows: the unbuilt 50 ac, 2030–2034.
        var g = r.Tables.Single(t => t.Title.StartsWith("Growth")).Rows.Single();
        Assert.Equal(["MH-1", "Residential", "50", "3", "", "", "", "2030", "2034"], g.Select(c => (string)c!));
    }

    [Fact]
    public void Harmon_Peaking()
    {
        var r = Tool.Run(Sample.Replace("peaking = Rapid City", "peaking = Harmon"), Us);
        // 603.37 gpm × Harmon(6.44215) = 1 + 14/(4 + √6.44215).
        Assert.InRange((double)Total(r)[10]!, 603.37 * (1 + 14 / (4 + Math.Sqrt(6.44215))) - 0.1, 603.37 * (1 + 14 / (4 + Math.Sqrt(6.44215))) + 0.1);
    }

    [Theory]
    [InlineData("A\tMH-20\tXYZ\t60\t100\n", "E-SV-004")]          // unknown zone
    [InlineData("A\tMH-20\tLDR\t60\t120\n", "E-SV-004")]          // built over 100 %
    [InlineData("A\tMH-20\tLDR\t-5\t100\n", "E-SV-004")]          // negative area
    [InlineData("A\tMH-20\tLDR\t60\t0\n", "E-SV-004")]            // growth without a Start year
    [InlineData("A\tMH-20\tLDR\t60\t0\t2040\t2030\n", "E-SV-004")] // End before Start
    [InlineData("\tMH-20\tLDR\t60\t100\n", "E-SV-004")]           // no basin name
    public void BadBasins_AreErrors(string row, string code)
    {
        var r = Tool.Run("base year = 2026\nbuild-out year = 2050\n[Basins]\nBasin\tManhole\tZone\tArea (ac)\tBuilt (%)\tStart year\tEnd year\n" + row, Us);
        Assert.False(r.Succeeded);
        Assert.Contains(r.Messages, m => m.Code == code);
    }

    [Theory]
    [InlineData("build-out year = 2056", "build-out year = 2020")]
    [InlineData("gpcd = 100", "gpcd = 0")]
    [InlineData("commercial rate = 3", "commercial rate = -1")]
    [InlineData("report every = 5", "report every = 0")]
    [InlineData("peaking = Rapid City", "peaking = fast")]
    public void BadSettings_AreErrors(string from, string to)
    {
        Assert.Contains(from, Sample);
        Assert.False(Tool.Run(Sample.Replace(from, to), Us).Succeeded);
    }

    [Fact]
    public void GrowthPastBuildOut_IsWarned()
    {
        var r = Tool.Run(Sample.Replace("B\tMH-21\tLDR-2\t150\t0\t2032\t2050", "B\tMH-21\tLDR-2\t150\t0\t2032\t2070"), Us);
        Assert.Contains(r.Messages, m => m.Code == "W-SV-001");
        Assert.False(Tool.Run("[Basins]\nBasin\tManhole\tZone\tArea\n", Us).Succeeded);   // no basins
    }
}
