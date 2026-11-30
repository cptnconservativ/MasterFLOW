using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Low-pressure grinder pump sewer (IDCM §3.14.1, §3.15.7–3.15.8): flows, sizes, HGL, lot heads, services, checks.</summary>
public class LowPressureSewerTests
{
    private static readonly LowPressureSewerTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input) => Tool.Run(input, Us);
    private static IReadOnlyList<object?> Row(ToolResult r, int table, string reach) => r.Tables[table].Rows.First(x => (string)x[0]! == reach);

    private const string Line = """
        discharge elevation = 100
        C = 140
        minor loss allowance = 0
        service length = 0
        pump flow = 15
        shutoff head = 185
        [Reaches]
        Reach	Downstream	Length (ft)	Up elev (ft)	Down elev (ft)	Lots	Pump elev (ft)	Size (in)
        R-1	R-2	1000	90	95	10	85
        R-2		1000	95	100	10	90
        """;

    [Fact]
    public void Sample_RunsWithOnlyTheDetentionWarning_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Equal(["W-LP-011"], r.Messages.Where(m => m.Severity == MessageSeverity.Warning).Select(m => m.Code));
        Assert.Single(r.Charts);
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(9, 3)]
    [InlineData(18, 4)]
    [InlineData(30, 5)]
    [InlineData(50, 6)]
    [InlineData(80, 7)]
    [InlineData(113, 8)]
    [InlineData(114, 9)]
    [InlineData(146, 9)]
    [InlineData(147, 10)]
    public void ProbabilityTable(int n, int pumps) => Assert.Equal(pumps, LowPressureSewerTool.MaxSimultaneous(n));

    [Fact]
    public void RationalFlow_Accumulates_AndSizesKeepTwoAndAHalfFeetPerSecond()
    {
        var r = Run(Sample);
        // A-1 6 lots, A-2 8 → 14, B-1 10, M-1 4 + 24 = 28, M-2 9 + 28 = 37: Q = 0.5N + 20.
        Assert.Equal(23.0, Row(r, 0, "A-1")[5]);
        Assert.Equal(27.0, Row(r, 0, "A-2")[5]);
        Assert.Equal(34.0, Row(r, 0, "M-1")[5]);
        Assert.Equal(38.5, Row(r, 0, "M-2")[5]);
        // 23 gpm in 2 in. SDR 21 (2.149 in. ID) is 2.03 ft/s, too slow; 1.5 in. (1.719 in.) is 3.18 ft/s.
        Assert.Equal(1.5, Row(r, 0, "A-1")[6]);
        Assert.Equal(3.18, Row(r, 0, "A-1")[8]);
        // 34 gpm: 2.5 in. (2.601 in.) gives 2.05 ft/s; 2 in. gives 3.01.
        Assert.Equal(2.0, Row(r, 0, "M-1")[6]);
        Assert.Equal(3.01, Row(r, 0, "M-1")[8]);
    }

    [Fact]
    public void Hgl_AndLotHead_ByHand()
    {
        // Rational: R-1 Q = 25 gpm, R-2 Q = 30 gpm, both 2 in. SDR 21 given (2.149 in. ID).
        var r = Run(Line.Replace("10	85", "10	85	2").Replace("10	90", "10	90	2"));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        double id = 2.149 / 12;
        double Hw(double gpm) => 4.73 * 1000 * Math.Pow(gpm / 448.831, 1.852) / (Math.Pow(140, 1.852) * Math.Pow(id, 4.87));
        double hgl2 = 100 + Hw(30), hgl1 = hgl2 + Hw(25);
        Assert.Equal(Math.Round(hgl2, 2), Row(r, 0, "R-2")[10]);
        Assert.Equal(Math.Round(hgl1, 2), Row(r, 0, "R-1")[10]);
        // Lowest unit on R-1 at 85 ft, no service loss: TDH = HGL − 85; static = 100 − 85.
        Assert.Equal(Math.Round(hgl1 - 85, 1), Row(r, 1, "R-1")[4]);
        Assert.Equal(15.0, Row(r, 1, "R-1")[3]);
        Assert.Equal(Math.Round(hgl1 - 50 / 0.4335, 2), Row(r, 1, "R-1")[8]);
    }

    [Fact]
    public void ProbabilityMethod_UsesPumpsAtOnceTimesPumpFlow()
    {
        var r = Run(Line.Replace("discharge elevation", "method = probability\ndischarge elevation"));
        // R-1: 10 units → 4 pumps × 15 gpm = 60; R-2: 20 → 5 × 15 = 75.
        Assert.Equal(60.0, Row(r, 0, "R-1")[5]);
        Assert.Equal(75.0, Row(r, 0, "R-2")[5]);
    }

    [Fact]
    public void HighPoint_GetsAnAirValve_AndNoSiphonCredit()
    {
        // R-2 starts at a high point 130 ft, above the HGL the discharge would give.
        var r = Run(Line.Replace("1000	95	100	10	90", "1000	130	100	10	90").Replace("1000	90	95	10	85", "1000	90	130	10	85"));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.True((double)Row(r, 0, "R-2")[10]! >= 130);
        Assert.Contains(r.Tables[3].Rows, x => (string)x[0]! == "R-2" && ((string)x[2]!).StartsWith("Air release"));
        Assert.Equal(45.0, Row(r, 1, "R-1")[3]);   // static to the high point: 130 − 85
    }

    [Fact]
    public void Checks_AreFlagged()
    {
        // Slow main.
        Assert.Contains(Run(Line.Replace("10	85", "10	85	3")).Messages, m => m.Code == "W-LP-001");
        // A deep unit works above 50 psig.
        Assert.Contains(Run(Line.Replace("10	85", "10	-60")).Messages, m => m.Code == "W-LP-002");
        // A weak pump: 6 gpm at 50 psig.
        var weak = Sample.Replace("115.5	14", "115.5	6").Replace("140	8", "140	4");
        Assert.Contains(Run(weak).Messages, m => m.Code == "W-LP-005");
        // Pump cycle over 3 h: 50 gal pump down at 265 gpd.
        Assert.Contains(Run(Sample.Replace("pump down volume = 15", "pump down volume = 50")).Messages, m => m.Code == "W-LP-009");
        Assert.Contains(Run(Sample.Replace("net storage = 70", "net storage = 40")).Messages, m => m.Code == "W-LP-010");
        Assert.Contains(Run(Sample.Replace("overflow tank = 500", "overflow tank = 300")).Messages, m => m.Code == "W-LP-010");
        // Service: 15 gpm in 1.25 in. (1.502 in. ID) = 2.7 ft/s, below 3.
        Assert.Contains(Run(Line).Messages, m => m.Code == "W-LP-008");
        // Main smaller downstream.
        Assert.Contains(Run(Line.Replace("10	85", "10	85	3").Replace("10	90", "10	90	2")).Messages, m => m.Code == "W-LP-007");
    }

    [Fact]
    public void Cleanouts_EveryFiveHundredFeet()
    {
        var r = Run(Line);
        Assert.Contains(r.Tables[3].Rows, x => (string)x[0]! == "R-1" && ((string)x[2]!).StartsWith("1 in-line cleanout"));
        var longer = Run(Line.Replace("R-1	R-2	1000", "R-1	R-2	1600"));
        Assert.Contains(longer.Tables[3].Rows, x => (string)x[0]! == "R-1" && ((string)x[2]!).StartsWith("3 in-line cleanout"));
    }

    [Fact]
    public void BadInput_IsRefused()
    {
        Assert.Contains(Run(Line.Replace("discharge elevation = 100", "")).Messages, m => m.Code == "E-LP-002");
        Assert.Contains(Run(Line.Replace("R-1	R-2", "R-1	R-9")).Messages, m => m.Code == "E-LP-004");
        Assert.Contains(Run(Line.Replace("R-2		1000", "R-2	R-1	1000")).Messages, m => m.Code == "E-LP-004");
        Assert.Contains(Run(Line.Replace("R-1	R-2	1000", "R-1	R-2	-5")).Messages, m => m.Code == "E-LP-004");
        Assert.Contains(Run(Line.Replace("10	85", "2.5	85")).Messages, m => m.Code == "E-LP-004");
        Assert.Contains(Run(Line.Replace("pump flow = 15", "")).Messages, m => m.Code == "E-LP-005");
        Assert.Contains(Run(Line.Replace("C = 140", "C = -1")).Messages, m => m.Code == "E-LP-003");
        Assert.Contains(Run(Line.Replace("discharge elevation", "method = guess\ndischarge elevation")).Messages, m => m.Code == "E-LP-003");
    }
}
