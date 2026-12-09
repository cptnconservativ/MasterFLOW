using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;
using MasterFlow.Reporting;

namespace MasterFlow.IntegrationTests;

/// <summary>Pipe report by storm (pipe-storm-report): every pipe with the 2-, 10- and 100-yr results side by side (D-940).</summary>
public class PipeStormReportTests
{
    private static readonly PipeStormReportTool Tool = new();
    private static DesignToolContext Ctx(StormNetwork? n = null, IReadOnlyDictionary<string, string>? inputs = null)
    {
        n ??= NetworkOutputTests.NetA();
        return new DesignToolContext(n.Units, n, StormNetworkSolver.Solve(n)) { ToolInputs = inputs ?? new Dictionary<string, string>() };
    }

    private const string TableInput = """
        flows = table
        [Pipe flows]
        Pipe	2-yr	10-yr	100-yr
        P1	11	20	34
        P2	6.5	12	20
        P3	4.4	8	13
        """;

    private static ToolTable PipeTable(ToolResult r, string pipe) => r.Tables.Single(t => t.Title.StartsWith($"Pipe {pipe}:"));
    private static object? Cell(ToolTable t, string row, int col) => t.Rows.Single(x => (string)x[0]! == row)[col];

    [Fact]
    public void TableFlows_EveryPipeHasItsOwnTable_WithTheStormsSideBySide_MatchingTheSolver()
    {
        var r = Tool.Run(TableInput, Ctx());
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Equal(["Value", "Units", "2-yr", "10-yr (design)", "100-yr", "Criterion"], PipeTable(r, "P1").Headers);
        Assert.Equal(3, r.Tables.Count(t => t.Title.StartsWith("Pipe ")));
        Assert.Contains(r.Tables, t => t.Title == "Summary by pipe");
        Assert.Contains(r.Tables, t => t.Title == "HGL by structure");
        // the 10-yr column is NetA as typed (20/12/8 cfs): the same numbers as the Storm networks solver
        var direct = StormNetworkSolver.Solve(NetworkOutputTests.NetA());
        var p1 = PipeTable(r, "P1");
        Assert.Equal(20.0, Cell(p1, "Discharge Q", 3));
        Assert.Equal(Math.Round(direct.Pipe("P1")!.HglUp, 2), Cell(p1, "HGL, upstream end", 3));
        Assert.Equal(Math.Round(direct.Pipe("P1")!.EglDown, 2), Cell(p1, "EGL, downstream end", 3));
        Assert.Equal(Math.Round(direct.Structure("MH-2")!.HglClearance!.Value, 2), Cell(p1, "Rim − HGL at MH-2", 3));
        // more flow, higher HGL and velocity
        Assert.True((double)Cell(p1, "HGL, upstream end", 4)! > (double)Cell(p1, "HGL, upstream end", 2)!);
        Assert.True((double)Cell(p1, "Velocity, upstream end", 4)! > (double)Cell(p1, "Velocity, upstream end", 2)!);
        Assert.Equal(Cell(p1, "Full-flow capacity (Manning)", 2), Cell(p1, "Full-flow capacity (Manning)", 4));
        Assert.Equal(4, r.Summary.Count);
        Assert.Equal(2, r.Charts.Count);
    }

    [Fact]
    public void RationalFlows_RouteTheProjectsRationalInput_OncePerStorm()
    {
        var ctx0 = Ctx();
        var rational = new RationalMethodTool();
        string input = rational.SampleInput(ctx0);
        var ctx = Ctx(inputs: new Dictionary<string, string> { [PipeStormReportTool.RationalId] = input });
        var r = Tool.Run("storms = 2, 10, 100\nflows = rational", ctx);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var tenYr = rational.Run(input.Replace("design storm = 10", "design storm = 10").Replace("minor storm = 2", "minor storm = 10"), ctx0).UpdatedNetwork!;
        var p1 = PipeTable(r, "P1");
        Assert.Equal(Math.Round(tenYr.Pipes.Single(x => x.Name == "P1").Discharge, 2), Cell(p1, "Discharge Q", 3));
        double q2 = (double)Cell(p1, "Discharge Q", 2)!, q10 = (double)Cell(p1, "Discharge Q", 3)!, q100 = (double)Cell(p1, "Discharge Q", 4)!;
        Assert.True(q2 < q10 && q10 < q100, $"{q2} {q10} {q100}");
        Assert.Contains(r.Messages, m => m.Code == "I-PS-001");

        // the same input pasted in the report itself
        var pasted = Tool.Run($"flows = rational\n[Rational input]\n{input}\n[End rational input]\n", Ctx());
        Assert.True(pasted.Succeeded, string.Join("\n", pasted.Messages.Select(m => m.Text)));
        Assert.Equal(q100, Cell(PipeTable(pasted, "P1"), "Discharge Q", 4));
    }

    [Fact]
    public void StructureInflows_Accumulate_AndBlankPipeQ_CarriesTheSumUpstream()
    {
        var r = Tool.Run("""
            [Structure inflows]
            Structure	2-yr	100-yr
            CB-3	3	9
            CB-4	2	6
            MH-2	1	2
            """, Ctx());
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var p1 = PipeTable(r, "P1");
        Assert.Equal(["Value", "Units", "2-yr", "100-yr", "Criterion"], p1.Headers);
        Assert.Equal(6.0, Cell(p1, "Discharge Q", 2));
        Assert.Equal(17.0, Cell(p1, "Discharge Q", 3));
    }

    [Fact]
    public void MinimumVelocity_IsCheckedOnlyAtTheMinimumVelocityStorm()
    {
        var r = Tool.Run("""
            [Pipe flows]
            Pipe	2-yr	10-yr
            P1	0.3	20
            P2	0.2	12
            P3	0.1	8
            """, Ctx());
        Assert.True(r.Succeeded);
        var p3 = PipeTable(r, "P3");
        Assert.Contains("V < 2.5", (string)Cell(p3, "Checks", 2)!);
        Assert.DoesNotContain("V < 2.5", (string)Cell(p3, "Checks", 3)!);
        Assert.Contains(r.Messages, m => m.Code == "W-PS-002" && m.Text.StartsWith("2-yr"));

        var at10 = Tool.Run("minimum velocity storm = 10\n[Pipe flows]\nPipe\t2-yr\t10-yr\nP1\t0.3\t20\nP2\t0.2\t12\nP3\t0.1\t8", Ctx());
        Assert.DoesNotContain("V < 2.5", (string)Cell(PipeTable(at10, "P3"), "Checks", 2)!);
    }

    [Fact]
    public void TailwaterPerStorm_RaisesThatStormsOutfallOnly()
    {
        var baseRun = Tool.Run(TableInput, Ctx());
        var high = Tool.Run(TableInput + "\n[Tailwater]\nStorm\tTailwater\n100-yr\t103.8\n", Ctx());
        Assert.True(high.Succeeded);
        var b = PipeTable(baseRun, "P1"); var h = PipeTable(high, "P1");
        Assert.Equal(Cell(b, "HGL, downstream end", 2), Cell(h, "HGL, downstream end", 2));
        Assert.Equal(103.8, Cell(h, "HGL, downstream end", 4));
    }

    [Fact]
    public void NetworkFlows_UseTheNetworksMinorAndDesignFlows()
    {
        var n = NetworkOutputTests.NetA() with { MinorStormName = "2-yr", Pipes = NetworkOutputTests.NetA().Pipes.Select(x => x with { MinorDischarge = x.Discharge / 2 }).ToList() };
        var r = Tool.Run("flows = network\ndesign storm = 10", Ctx(n));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var p1 = PipeTable(r, "P1");
        Assert.Equal(["Value", "Units", "2-yr", "10-yr (design)", "Criterion"], p1.Headers);
        Assert.Equal(10.0, Cell(p1, "Discharge Q", 2));
        Assert.Equal(20.0, Cell(p1, "Discharge Q", 3));
    }

    [Fact]
    public void SiUnits_TableFlows()
    {
        var n = NetworkOutputTests.NetA() with { Units = UnitSystem.SI, Criteria = new NetworkCriteria() };
        var r = Tool.Run("[Pipe flows]\nPipe\t2-yr\t100-yr\nP1\t0.3\t0.9\nP2\t0.2\t0.5\nP3\t0.1\t0.3", Ctx(n));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Contains("m³/s", PipeTable(r, "P1").Rows[0][1]!.ToString());
        Assert.Contains("mm", PipeTable(r, "P1").Title);
    }

    [Theory]
    [InlineData("[Pipe flows]\nPipe\t2-yr\nP9\t3", "E-PS-009")]
    [InlineData("[Pipe flows]\nPipe\tbig\nP1\t3", "E-PS-003")]
    [InlineData("[Pipe flows]\nPipe\t2-yr\nP1\t-3", "E-PS-010")]
    [InlineData("flows = rational", "E-PS-004")]
    [InlineData("flows = guess", "E-PS-002")]
    [InlineData("storms = 2, ten", "E-PS-003")]
    [InlineData("flows = table", "E-PS-006")]
    [InlineData("[Pipe flows]\nPipe\t2-yr\nP1\t3\n[Tailwater]\nStorm\tTailwater\n2-yr\thigh", "E-PS-007")]
    public void BadInput_IsReported(string input, string code)
    {
        var r = Tool.Run(input, Ctx());
        Assert.False(r.Succeeded);
        Assert.Contains(r.Messages, m => m.Code == code);
    }

    [Fact]
    public void NoNetwork_IsAnError()
    {
        var r = Tool.Run(TableInput, new DesignToolContext(UnitSystem.USCustomary));
        Assert.Contains(r.Messages, m => m.Code == "E-PS-001");
    }

    [Fact]
    public void Exports_HtmlPdfAndWorkbook_CarryEveryPipeTable()
    {
        var r = Tool.Run(TableInput, Ctx());
        var info = new ProjectInfo { Name = "P" };
        string html = ToolReport.ToHtml(info, r, TableInput, "test");
        Assert.Contains("Pipe P2: CB-3 → MH-2", html);
        Assert.Contains("10-yr (design)", html);
        Assert.True(ToolReport.ToPdf(info, r, TableInput).Length > 1000);
        var sheets = ToolReport.ToSheets(r);
        Assert.Equal(r.Tables.Count + 1, sheets.Count);
        Assert.True(XlsxWriter.ToBytes(sheets).Length > 500);
    }

    [Fact]
    public void Sample_UsesTheNetworksFlows_OrTheRationalInputWhenTheProjectHasOne()
    {
        var s = Tool.SampleInput(Ctx());
        Assert.Contains("flows = table", s);
        Assert.Contains("P1\t12\t20\t32", s);
        var withRational = Ctx(inputs: new Dictionary<string, string> { [PipeStormReportTool.RationalId] = "x" });
        Assert.Contains("flows = rational", Tool.SampleInput(withRational));
    }
}
