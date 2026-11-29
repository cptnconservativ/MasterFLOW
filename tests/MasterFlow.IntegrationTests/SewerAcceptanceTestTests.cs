using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Sewer acceptance tests: F1417 air test, C1244 vacuum test, mandrel, exfiltration (Ten States §33.85, §33.93–33.95).</summary>
public class SewerAcceptanceTestTests
{
    private static readonly SewerAcceptanceTestTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input) => Tool.Run(input, Us);
    private static ToolTable Table(ToolResult r, string starts) => r.Tables.First(t => t.Title.StartsWith(starts));
    private static IReadOnlyList<object?> Row(ToolTable t, string name) => t.Rows.First(x => (string)x[0]! == name);

    [Fact]
    public void Sample_RunsClean_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.DoesNotContain(r.Messages, m => m.Severity == MessageSeverity.Warning);
        Assert.Contains(r.Summary, s => s.Contains("Every measured test passes"));
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    // Uni-Bell UNI-B-6 / ASTM F1417 table (1.0 psi drop): minimum time, length for minimum time, s/ft for longer lengths.
    [Theory]
    [InlineData(4, 227, 597, 0.380)]
    [InlineData(6, 340, 398, 0.854)]
    [InlineData(8, 454, 298, 1.520)]
    [InlineData(10, 567, 239, 2.374)]
    [InlineData(12, 680, 199, 3.418)]
    [InlineData(15, 850, 159, 5.342)]
    public void AirTest_MatchesF1417Table(double d, double tMin, double lMin, double perFt)
    {
        Assert.Equal(tMin, Math.Ceiling(SewerAcceptanceTestTool.AirTestSeconds([(d, 50)])));   // tables round up
        Assert.Equal(lMin, SewerAcceptanceTestTool.AirMinTimeLength(d), 0);
        double l = 3 * lMin;
        Assert.Equal(perFt, SewerAcceptanceTestTool.AirTestSeconds([(d, l)]) / l, 2);
        // 0.85·D·K/q form: T = 0.085·D·(0.000419·D·L)/0.0015.
        double printed = 0.085 * d * (0.000419 * d * l) / 0.0015;   // 0.000419 is rounded in the standard
        Assert.InRange(SewerAcceptanceTestTool.AirTestSeconds([(d, l)]) / printed, 0.999, 1.001);
    }

    [Fact]
    public void AirTest_HalfPsiDropHalvesTheTime_AndMixedDiametersCombine()
    {
        Assert.Equal(SewerAcceptanceTestTool.AirTestSeconds([(8, 400)]) / 2, SewerAcceptanceTestTool.AirTestSeconds([(8, 400)], dropPsi: 0.5), 6);
        // 8 in. × 400 ft + 6 in. × 240 ft: V = 139.63 + 47.12 = 186.75 ft³; A = 1,215 ft² > 625 → T = 4.08 × 186.75 / (0.0015 × 625) = 812.7 s.
        Assert.Equal(812.7, SewerAcceptanceTestTool.AirTestSeconds([(8, 400), (6, 240)]), 1);
        var r = Run(Sample);
        var row = Row(Table(r, "Low-pressure air"), "MH2-MH3");
        Assert.Equal(813.0, row[6]);
        Assert.Equal(3.5 + 0.433 * 2.5, (double)row[4]!, 2);   // groundwater back-pressure
    }

    [Fact]
    public void AirTest_FailingReadingAndHighGroundwaterAreFlagged()
    {
        var r = Run(Sample.Replace("MH1-MH2\t8\t350\t0\t560", "MH1-MH2\t8\t350\t14\t500"));
        Assert.Contains(r.Messages, m => m.Code == "W-AT-001");
        Assert.Contains(r.Messages, m => m.Code == "W-AT-002");   // 3.5 + 0.433 × 14 = 9.56 psig > 9
        Assert.Equal("FAIL", Row(Table(r, "Low-pressure air"), "MH1-MH2")[9]);
        // 8 in. × 350 ft: A = 733 ft² > 625 → 4.08 × 122.17 / 0.9375 = 531.7 s.
        Assert.Equal(532.0, Row(Table(r, "Low-pressure air"), "MH1-MH2")[6]);
    }

    [Theory]
    [InlineData(48, 8, 20)]
    [InlineData(48, 9.5, 25)]
    [InlineData(48, 30, 74)]
    [InlineData(48, 33, 84)]
    [InlineData(60, 17, 59)]
    [InlineData(72, 4, 33)]
    [InlineData(72, 31, 129)]
    [InlineData(54, 8, 23)]
    public void Vacuum_C1244Table(double d, double depth, double t) => Assert.Equal(t, SewerAcceptanceTestTool.VacuumSeconds(d, depth), 0);

    [Fact]
    public void Vacuum_FailsFastDrop_AndFlagsOutOfTableDiameter()
    {
        var r = Run(Sample.Replace("MH2\t48\t13.2\t41", "MH2\t48\t13.2\t34").Replace("MH3\t60\t17.0", "MH3\t96\t17.0"));
        Assert.Contains(r.Messages, m => m.Code == "W-AT-004");
        Assert.Contains(r.Messages, m => m.Code == "W-AT-003");
        Assert.Equal(35.0, Row(Table(r, "Manhole vacuum"), "MH2")[4]);
        // A Required (s) column overrides the table.
        var o = Run(Sample.Replace("MH3\t60\t17.0", "MH3\t60\t17.0\t\t75"));
        Assert.Equal(75.0, Row(Table(o, "Manhole vacuum"), "MH3")[4]);
    }

    [Fact]
    public void Mandrel_FromD3034Dimensions()
    {
        // 8 in. SDR35: t = 8.400/35 = 0.240; avg ID 8.400 − 2.12 × 0.240 = 7.891; less √(0.012² + 0.0288²) = 0.0312 → 7.860; × 0.95 = 7.467.
        Assert.Equal(7.860, SewerAcceptanceTestTool.BaseId(8.400, 0.012, 0.240), 3);
        var t = Table(Run(Sample), "Deflection");
        var row = Row(t, "MH1-MH2");
        Assert.Equal(7.86, row[3]);
        Assert.Equal(7.467, row[4]);
        Assert.Equal(7.27, (double)row[6]!, 2);   // 7.5 % mandrel, about 7.28 in published tables
        Assert.Equal(0.95 * 11.420, (double)Row(t, "MH3-MH4")[4]!, 2);
        // A given base ID is used as is; 7.5 % input changes the mandrel.
        var g = Table(Run(Sample.Replace("MH1-MH2\tSDR35\t8", "MH1-MH2\tSDR35\t8\t\t\t7.665").Replace("allowed deflection = 5", "allowed deflection = 7.5")), "Deflection");
        Assert.Equal(Math.Round(0.925 * 7.665, 3), Row(g, "MH1-MH2")[4]);
        var miss = Run(Sample.Replace("MH4-MH5\tPS46 F679\t18\t18.701\t0.499", "MH4-MH5\tPS46 F679\t18"));
        Assert.Contains(miss.Messages, m => m.Code == "W-AT-005");
    }

    [Fact]
    public void Exfiltration_TenStatesAllowance()
    {
        // 100 × 18 × 360/5280 = 122.7 gpd; 2 h → 10.23 gal; 48 in. riser 12.566 ft² → 1.31 in.
        Assert.Equal(122.73, SewerAcceptanceTestTool.AllowedLeakageGpd(18, 360), 2);
        var row = Row(Table(Run(Sample), "Hydrostatic"), "MH4-MH5");
        Assert.Equal(10.2, row[5]);
        Assert.Equal(1.31, row[6]);
        Assert.Equal("PASS", row[9]);
        var bad = Run(Sample.Replace("MH4-MH5\t18\t360\t2\t3.0\t48\t8", "MH4-MH5\t18\t360\t2\t1.5\t48\t12"));
        Assert.Contains(bad.Messages, m => m.Code == "W-AT-006");
        Assert.Contains(bad.Messages, m => m.Code == "W-AT-007");
    }

    [Theory]
    [InlineData("[Air test]\nSection\tDiameter (in)\tLength (ft)\nA\t-8\t100")]
    [InlineData("[Vacuum test]\nManhole\tDiameter (in)\tDepth (ft)\nM\t48\t0")]
    [InlineData("[Exfiltration]\nSection\tDiameter (in)\tLength (ft)\tDuration (h)\nA\t8\t100\t0")]
    [InlineData("air pressure drop = 4\n[Air test]\nSection\tDiameter (in)\tLength (ft)\nA\t8\t100")]
    [InlineData("allowed deflection = 0")]
    [InlineData("")]
    public void BadInput_IsRejected(string input) => Assert.False(Run(input).Succeeded);
}
