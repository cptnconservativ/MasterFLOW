using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Grease interceptors (UPC Table 1014.3.6, meal method, PDI-G101) and sand/oil separators (IPC §1003.4.2.2).</summary>
public class InterceptorSizingTests
{
    private static readonly InterceptorSizingTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input) => Tool.Run(input, Us);
    private static ToolTable Table(ToolResult r, string title) => r.Tables.First(t => t.Title.StartsWith(title));

    [Fact]
    public void Sample_RunsClean_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.DoesNotContain(r.Messages, m => m.Severity == MessageSeverity.Warning);
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    [Theory]
    [InlineData(1, 500)]
    [InlineData(8, 500)]
    [InlineData(9, 750)]
    [InlineData(35, 1000)]
    [InlineData(36, 1250)]
    [InlineData(172, 1500)]
    [InlineData(576, 5000)]
    [InlineData(2640, 15000)]
    public void UpcGravityTable(double dfu, double gal) => Assert.Equal(gal, InterceptorSizingTool.UpcVolume(dfu));

    [Fact]
    public void UpcTable_StopsAt2640() => Assert.Null(InterceptorSizingTool.UpcVolume(2641));

    [Theory]
    [InlineData(1.25, 1)]
    [InlineData(1.5, 3)]
    [InlineData(2, 4)]
    [InlineData(3, 6)]
    [InlineData(4, 8)]
    public void DfuByTrapSize(double trap, double dfu) => Assert.Equal(dfu, InterceptorSizingTool.DfuByTrap(trap));

    [Fact]
    public void Sample_ByHand()
    {
        var r = Run(Sample);
        // DFU: 4 + 2×3 + 4 + 6 + 4×4 = 36 → 1,250 gal. Meals 120 × 6 × 2.5 × (12/8) = 2,700 gal governs over the 1,000 gal minimum.
        var size = Table(r, "Grease interceptor sizing");
        Assert.Equal(1250.0, size.Rows[0][2]);
        Assert.Equal(2700.0, size.Rows[1][2]);
        Assert.Contains("2,700 gal", r.Summary[0]);
        // Fixture volume: 20×20×12×3/231 = 62.34 gal + 2 × 16×16×10/231 = 22.16 gal; × 0.75 / 1 min = 63.4 gpm → 75 gpm, 150 lb.
        double vol = 20 * 20 * 12 * 3 / 231.0 + 2 * 16 * 16 * 10 / 231.0;
        Assert.Contains($"{vol * 0.75:F1} gpm", (string)size.Rows[3][1]!);
        Assert.Equal("75 gpm, 150 lb grease", size.Rows[3][2]);
        // Oil separator: 6 + (1800 − 100)/100 = 23 ft³ = 172 gal.
        var oil = Table(r, "Sand/oil");
        Assert.Equal(Math.Round(23 * 7.48052, 0), oil.Rows[^1][2]);
    }

    [Fact]
    public void MealMethod_Factors()
    {
        static double Meals(string extra) => (double)Run("meals per peak hour = 100\n" + extra).Tables.First(t => t.Title == "Meal method").Rows[4][1]!;
        Assert.Equal(100 * 6 * 2.5 * 1, Meals("hours of operation = 8"));
        Assert.Equal(100 * 5 * 2.5 * 2, Meals("dishwasher = no\nhours of operation = 16"));
        Assert.Equal(100 * 2 * 1.5 * 1.5, Meals("single service = yes"));
        Assert.Equal(100 * 7 * 2.5 * 3, Meals("hours of operation = 24\ndisposer = yes"));
        Assert.Equal(50 * 2 * 6 * 2.5 * 1, (double)Run("seats = 50\nmeals per seat = 2").Tables.First(t => t.Title == "Meal method").Rows[4][1]!);
    }

    [Fact]
    public void OilSeparator_ByArea_AndWash()
    {
        Assert.Equal(6, InterceptorSizingTool.OilSeparatorFt3(80));
        Assert.Equal(6, InterceptorSizingTool.OilSeparatorFt3(100));
        Assert.Equal(15, InterceptorSizingTool.OilSeparatorFt3(1000));
        var r = Run("drained area = 1000\nwash flow = 40\nwash detention = 10");
        Assert.Equal(400.0, r.Tables[0].Rows[^1][2]);   // 40 gpm × 10 min governs over 15 ft³ = 112 gal
    }

    [Fact]
    public void SouthDakotaCode_IsTheDefault_AndUsesTheUpcTable()
    {
        var sd = Run(Sample.Replace("code = SD", ""));
        Assert.Contains(sd.Tables, t => t.Title.StartsWith("UPC Table"));
        Assert.Contains("South Dakota", sd.Tables.First(t => t.Title == "Grease interceptor sizing").Notes![0]);
        Assert.Equal(sd.Summary, Run(Sample.Replace("code = SD", "code = UPC")).Summary);
    }

    [Fact]
    public void Ipc_HasNoGravityTable()
    {
        var r = Run(Sample.Replace("code = SD", "code = IPC"));
        Assert.DoesNotContain(r.Tables, t => t.Title.StartsWith("UPC Table"));
        Assert.Contains("2,700 gal", r.Summary[0]);
        var noMeals = Run(Sample.Replace("code = SD", "code = IPC").Replace("meals per peak hour = 120", ""));
        Assert.Contains(noMeals.Messages, m => m.Code == "I-GI-002");
    }

    [Fact]
    public void Shortfalls_AreFlagged()
    {
        Assert.Contains(Run("provided volume = 1500\n" + Sample).Messages, m => m.Code == "W-GI-003");
        Assert.Contains(Run("provided rating = 50\n" + Sample).Messages, m => m.Code == "W-GI-003");
        Assert.Contains(Run("provided oil separator = 100\n" + Sample).Messages, m => m.Code == "W-GI-004");
        Assert.Contains(Run(Sample.Replace("disposer = no", "disposer = yes")).Messages, m => m.Code == "W-GI-005");
        Assert.Contains(Run(Sample.Replace("drain time = 1", "drain time = 0.5")).Messages, m => m.Code == "W-GI-002");
        Assert.Contains(Run("[Fixtures]\nFixture,Count,Trap (in),DFU\nFloor drain,700,2").Messages, m => m.Code == "W-GI-001");
    }

    [Fact]
    public void BadInput_IsRefused()
    {
        Assert.Contains(Run("code = SD").Messages, m => m.Code == "E-GI-002");
        Assert.Contains(Run(Sample.Replace("code = SD", "code = NSPC")).Messages, m => m.Code == "E-GI-003");
        Assert.Contains(Run(Sample.Replace("fill factor = 0.75", "fill factor = 1.5")).Messages, m => m.Code == "E-GI-003");
        Assert.Contains(Run(Sample.Replace("Mop sink	1	3", "Mop sink	1	6")).Messages, m => m.Code == "E-GI-004");
        Assert.Contains(Run(Sample.Replace("Mop sink	1	3", "Mop sink	1.5	3")).Messages, m => m.Code == "E-GI-004");
        Assert.Contains(Run(Sample.Replace("Dish machine	1	2", "Dish machine	1	2		24")).Messages, m => m.Code == "E-GI-004");
    }
}
