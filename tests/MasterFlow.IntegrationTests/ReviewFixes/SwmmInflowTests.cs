using System.Globalization;
using MasterFlow.Application.Swmm;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests.ReviewFixes;

/// <summary>Review defects 5 and 6: SWMM [INFLOWS] written so SWMM carries MasterFlow's pipe flows, and read per SWMM 5.2 Appendix D.</summary>
public class SwmmInflowTests
{
    private static NetworkPipe Pipe(string name, string from, string to, double q = double.NaN, double q2 = double.NaN, double us = 101, double ds = 100) => new()
    {
        Name = name, From = from, To = to, Rise = 1.5, Span = 1.5, Length = 100, UpstreamInvert = us, DownstreamInvert = ds, ManningN = 0.013, Discharge = q, MinorDischarge = q2,
    };

    private static NetworkStructure Node(string name, double? qin = null, double? q2 = null) => new() { Name = name, RimElevation = 110, Inflow = qin, MinorInflow = q2 };

    /// <summary>Exports, then checks that the [INFLOWS] baselines, accumulated down the network, give the solver's pipe flows.</summary>
    private static Dictionary<string, double> Export(StormNetwork net, bool minor, List<CalcMessage> msgs)
    {
        var solved = StormNetworkSolver.Solve(net);
        Assert.True(solved.Succeeded, string.Join("\n", solved.Messages.Select(m => m.Text)));
        string inp = SwmmInp.Write(net, solved, new SwmmExportOptions { Inflows = minor ? "minor" : "design" }, msgs);
        var sec = SwmmInp.Sections(inp);
        var inflows = (sec.GetValueOrDefault("INFLOWS") ?? []).ToDictionary(r => r[0], r => double.Parse(r[6], CultureInfo.InvariantCulture));
        // SWMM's steady flow in each conduit: the inflows of every node upstream of it (one outlet per node).
        double Carried(NetworkPipe p) => inflows.GetValueOrDefault(p.From) + net.Pipes.Where(x => x.To == p.From).Sum(Carried);
        foreach (var p in solved.Pipes)
            Assert.Equal(minor ? p.Pipe.MinorDischarge : p.Pipe.Discharge, Carried(net.Pipes.Single(x => x.Name == p.Pipe.Name)), 4);
        return inflows;
    }

    [Fact]
    public void Mixed_TypedPipeAndJunctionInflow_ExportsBoth()
    {
        // A→B typed 5 cfs; 2 cfs local inflow at B; B→Outfall accumulates: MasterFlow solves 5 and 7 cfs.
        var net = new StormNetwork
        {
            Pipes = [Pipe("A-B", "A", "B", q: 5, us: 102, ds: 101), Pipe("B-O", "B", "O")],
            Structures = [Node("A"), Node("B", 2), Node("O")],
        };
        var msgs = new List<CalcMessage>();
        var inflows = Export(net, false, msgs);
        Assert.Equal(5, inflows["A"], 9);
        Assert.Equal(2, inflows["B"], 9);
        Assert.Equal(2, inflows.Count);
        Assert.DoesNotContain(msgs, m => m.Severity == MessageSeverity.Warning && m.Code.StartsWith("W-SW"));
    }

    [Fact]
    public void PipeOnly_JunctionOnly_AndConfluence()
    {
        // pipe-only: typed flows on every pipe, including a confluence at C
        var pipes = new StormNetwork
        {
            Pipes = [Pipe("A-C", "A", "C", q: 4, us: 102, ds: 101), Pipe("B-C", "B", "C", q: 3, us: 102, ds: 101), Pipe("C-O", "C", "O", q: 9)],
            Structures = [Node("A"), Node("B"), Node("C"), Node("O")],
        };
        var i1 = Export(pipes, false, []);
        Assert.Equal((4, 3, 2), (i1["A"], i1["B"], i1["C"]));
        // junction-only, with a confluence
        var juncs = pipes with { Pipes = pipes.Pipes.Select(p => p with { Discharge = double.NaN }).ToList(), Structures = [Node("A", 4), Node("B", 3), Node("C", 2), Node("O")] };
        var i2 = Export(juncs, false, []);
        Assert.Equal((4, 3, 2), (i2["A"], i2["B"], i2["C"]));
        // mixed at a confluence: A-C typed, B by inflow, C local inflow, C-O accumulated
        var mixed = juncs with { Pipes = [pipes.Pipes[0], pipes.Pipes[1] with { Discharge = double.NaN }, pipes.Pipes[2] with { Discharge = double.NaN }], Structures = [Node("A"), Node("B", 3), Node("C", 2), Node("O")] };
        var i3 = Export(mixed, false, []);
        Assert.Equal((4, 3, 2), (i3["A"], i3["B"], i3["C"]));
    }

    [Fact]
    public void MinorFlows_AreDerivedTheSameWay()
    {
        var net = new StormNetwork
        {
            Pipes = [Pipe("A-B", "A", "B", q: 5, q2: 2.5, us: 102, ds: 101), Pipe("B-O", "B", "O")],
            Structures = [Node("A"), Node("B", 2, 1), Node("O")],
        };
        var i = Export(net, true, []);
        Assert.Equal(2.5, i["A"], 9);
        Assert.Equal(1, i["B"], 9);
    }

    [Fact]
    public void InconsistentInputs_AreFlagged()
    {
        // B has a 2 cfs inflow, but B→O is typed at 4 cfs while 5 enters: SWMM cannot remove flow.
        var net = new StormNetwork
        {
            Pipes = [Pipe("A-B", "A", "B", q: 5, us: 102, ds: 101), Pipe("B-O", "B", "O", q: 4)],
            Structures = [Node("A", 1), Node("B", 2), Node("O")],
        };
        var msgs = new List<CalcMessage>();
        var solved = StormNetworkSolver.Solve(net);
        SwmmInp.Write(net, solved, new SwmmExportOptions(), msgs);
        Assert.Contains(msgs, m => m.Code == "W-SW-005" && m.Text.Contains("B"));
        Assert.Contains(msgs, m => m.Code == "W-SW-026" && m.Text.Contains("A"));   // A's 1 cfs is overridden by the typed 5 cfs
    }

    private const string Series = """
        [OPTIONS]
        FLOW_UNITS CFS
        [JUNCTIONS]
        J1 100 6
        [OUTFALLS]
        O1 98 FREE NO
        [CONDUITS]
        C1 J1 O1 100 0.013 0 0
        [XSECTIONS]
        C1 CIRCULAR 1.5 0 0 0 1
        [TIMESERIES]
        HYD 0:00 0
        HYD 0:30 10
        HYD 1:00 0
        [INFLOWS]
        """;

    private static (double Q, List<CalcMessage> Msgs) Import(string inflowRow)
    {
        var msgs = new List<CalcMessage>();
        var n = SwmmInp.Read(Series + "\n" + inflowRow + "\n", new StormNetwork(), msgs)!;
        return (n.Structures.Single(s => s.Name == "J1").Inflow ?? 0, msgs);
    }

    [Fact]
    public void Import_UsesSfactorNotMfactor()
    {
        var (q, msgs) = Import("J1 FLOW HYD FLOW 1.0 0.5 2");
        Assert.Equal(7, q, 9);                                   // 2 + 0.5 × 10, not 12
        var m = Assert.Single(msgs, x => x.Code == "I-SW-011");
        Assert.Contains("Sfactor 0.5", m.Text);
        Assert.Contains("= 7", m.Text);
    }

    [Fact]
    public void Import_OmittedScaleFactor_DefaultsToOne()
    {
        var (q, msgs) = Import("J1 FLOW HYD");
        Assert.Equal(10, q, 9);
        Assert.Contains(msgs, x => x.Code == "I-SW-011" && x.Text.Contains("Sfactor 1 (default)"));
        Assert.Equal(10, Import("J1 FLOW HYD FLOW 1.0").Q, 9);        // Mfactor only, no Sfactor: still 1.0
    }

    [Fact]
    public void Import_ExplicitZeroScaleFactor_DropsTheSeries()
    {
        var (q, msgs) = Import("J1 FLOW HYD FLOW 1.0 0 2");
        Assert.Equal(2, q, 9);
        Assert.Contains(msgs, x => x.Code == "I-SW-011" && x.Text.Contains("Sfactor 0 ") && x.Text.Contains("= 2"));
    }

    [Fact]
    public void Import_NonUnitMfactor_IsIgnoredForFlow_AndSaidSo()
    {
        var (q, msgs) = Import("J1 FLOW HYD FLOW 3.0 1.0 0");
        Assert.Equal(10, q, 9);
        Assert.Contains(msgs, x => x.Code == "I-SW-016");
    }
}
