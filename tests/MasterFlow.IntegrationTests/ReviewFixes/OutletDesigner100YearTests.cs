using MasterFlow.Application.Tools;
using MasterFlow.Domain;

namespace MasterFlow.IntegrationTests.ReviewFixes;

/// <summary>Review defect 2: checks labeled 100-yr need an actual 100-yr event; the spillway uses the unattenuated 100-yr peak.</summary>
public class OutletDesigner100YearTests
{
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);

    private static string TenYearOnly()
    {
        string s = new OutletDesignerTool().SampleInput(Us);
        return s.Replace("2\torifice\t\t \t0.6\n", "").Replace("100\tweir\t\t \t3.0\n", "");
    }

    private static IReadOnlyList<object?> Check(ToolResult r, string item) => r.Tables.Single(t => t.Title == "Criteria checks").Rows.Single(x => (string)x[0]! == item);

    [Fact]
    public void TenYearOnly_ReturnsItsResults_AndMarks100YearChecksNotEvaluated()
    {
        string input = TenYearOnly();
        Assert.DoesNotContain("100\tweir", input);
        var r = new OutletDesignerTool().Run(input, Us);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var rows = r.Tables.Single(t => t.Title == "Routing results").Rows;
        Assert.Equal("10-yr", Assert.Single(rows)[0]);
        Assert.True((double)rows[0][2]! <= (double)rows[0][3]! * 1.005);
        Assert.Equal("OK", Check(r, "10-yr release")[3]);
        foreach (var item in new[] { "Freeboard, 100-yr", "Freeboard, spillway", "Drain time" })
        {
            var c = Check(r, item);
            Assert.Equal("Not evaluated", c[3]);
            Assert.Null(c[2]);
        }
        Assert.Contains(r.Messages, m => m.Code == "W-OD-009");
    }

    [Fact]
    public void With100Year_ChecksAreEvaluated_AndSpillwayUsesTheTcPeak()
    {
        var tool = new OutletDesignerTool();
        var r = tool.Run(tool.SampleInput(Us), Us);
        Assert.True(r.Succeeded);
        Assert.IsType<double>(Check(r, "Freeboard, 100-yr")[2]);
        Assert.IsType<double>(Check(r, "Drain time")[2]);
        var sp = Check(r, "Freeboard, spillway");
        // 30 ac, C100 0.70, tc 15 min: Q = 0.70 · i100(15) · 30, the largest 100-yr inflow (no pond storage).
        double q = 0.70 * RapidCityRational.Intensity(100, 15) * 30;
        Assert.Contains($"{q:F2} cfs", (string)sp[1]!);
        Assert.Contains("Td = tc = 15 min", (string)sp[1]!);
        Assert.DoesNotContain(r.Messages, m => m.Code == "W-OD-009");
        // the routed 100-yr peak inflow (critical duration) is smaller than the Td = tc peak
        var row100 = r.Tables.Single(t => t.Title == "Routing results").Rows.Single(x => (string)x[0]! == "100-yr");
        Assert.True((double)row100[1]! <= q + 1e-9);
    }
}
