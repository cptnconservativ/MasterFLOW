using MasterFlow.Application.Tools;
using MasterFlow.Domain;

namespace MasterFlow.IntegrationTests.ReviewFixes;

/// <summary>Review defect 10: resampling an entered hydrograph to the routing step must keep its volume and timing in the pond solver.</summary>
public class HydrographVolumeTests
{
    private const double G = 32.174;

    /// <summary>A pond that never releases (outlet far above the top): the storage at the end is the routed inflow volume.</summary>
    private static Pond Bucket() => new([(0, 100000), (100, 100000)], [new PondOutlet("never", "weir", 1000, 1, 0, 3)], G, true);

    private static double SolverVolume(IReadOnlyList<(double, double)> pts, double dtMin)
    {
        var steps = new List<RouteStep>();
        Bucket().Route(Hydrograph.Sample(pts, dtMin), dtMin * 60, drainLimitHours: 0.1, steps: steps);
        return steps[^1].Storage;
    }

    [Fact]
    public void OffGridEndpoint_KeepsTheEnteredVolume()
    {
        var pts = new List<(double, double)> { (0, 0), (4, 10), (5, 0) };
        Assert.Equal(1500, Hydrograph.Volume(pts), 9);
        // Before the fix: ordinates 0, 5, 10, 0 at 0, 2, 4, 6 min → 1,800 ft³ routed.
        Assert.Equal([0, 5, 10, 0], Hydrograph.Resample(pts, 2));
        Assert.Equal(1800, Hydrograph.Volume(Hydrograph.Resample(pts, 2), 120), 9);   // the ordinates alone stretch the end
        var s = Hydrograph.Sample(pts, 2);
        Assert.Equal(1500, s.StepVolumes.Sum(), 9);
        Assert.Equal([300, 900, 300], s.StepVolumes.Select(v => Math.Round(v, 9)));  // 0–2, 2–4, 4–5 min
        Assert.Equal(1500, SolverVolume(pts, 2), 6);
        Assert.Equal(10, s.Peak);
    }

    [Fact]
    public void OffGridInteriorPeak_KeepsVolumeAndPeak()
    {
        var pts = new List<(double, double)> { (0, 0), (3, 12), (8, 0) };
        double v = Hydrograph.Volume(pts);                // 0.5 · 12 · 8 · 60 = 2,880
        Assert.Equal(2880, v, 9);
        var s = Hydrograph.Sample(pts, 2);
        Assert.Equal(v, s.StepVolumes.Sum(), 9);
        Assert.Equal(v, SolverVolume(pts, 2), 6);
        Assert.Equal(12, s.Peak);                         // the entered peak is kept for reporting
        Assert.Equal(3, s.PeakTimeMin);
        Assert.True(s.Ordinates.Max() < 12);              // no ordinate is scaled up to fake the volume
        Assert.Equal(8, s.Ordinates[1], 9);               // 2 min: plain interpolation, 12 · 2/3
    }

    [Fact]
    public void AlignedHydrograph_RoutesExactlyAsBefore()
    {
        var pts = new List<(double, double)> { (0, 0), (30, 120), (90, 0) };
        var s = Hydrograph.Sample(pts, 1);
        var hyd = Hydrograph.Resample(pts, 1);
        Assert.Equal(hyd, s.Ordinates);
        var pond = Pond.FromBasin(new BasinGeometry(100, 100, 50, 4, 106), [new PondOutlet("Low", "orifice", 100, 0.5, 0, 0.6), new PondOutlet("Spill", "spillway", 105, 20, 4, 2.6)], G, true);
        var a = pond.Route(hyd, 60); var b = pond.Route(s, 60);
        Assert.Equal(a.PeakOutflow, b.PeakOutflow, 9);
        Assert.Equal(a.PeakWse, b.PeakWse, 9);
        Assert.Equal(Hydrograph.Volume(pts), SolverVolume(pts, 1), 6);
    }

    [Fact]
    public void DetentionTool_RoutesTheEnteredVolume()
    {
        string input = """
            inflow = hydrograph
            time step = 2
            [Stage storage]
            Elevation (ft)	Area (ft²)
            0	1000
            100	1000
            [Outlets]
            Name	Type	Invert (ft)	Size (ft)	Height (ft)	C
            Tiny	orifice	99	0.01		0.6
            [Inflow hydrograph]
            Time (min)	2-yr (cfs)
            0	0
            4	10
            5	0
            """;
        var r = new DetentionTool().Run(input, new DesignToolContext(UnitSystem.USCustomary));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages));
        var row = r.Tables[0].Rows.Single();
        Assert.Equal(1500 / 43560.0, (double)row[5]!, 9);   // storage used = entered volume, not 1,800 ft³
        Assert.DoesNotContain(r.Messages, m => m.Code == "W-DT-015");
    }

    [Fact]
    public void OutletDesigner_RoutesTheEnteredVolume()
    {
        // A pond far larger than the inflow: the 100-yr weir is sized so the stored volume equals the entered volume.
        string input = """
            time step = 2
            allowable Q100 = 0.5
            [Stage storage]
            Elevation (ft)	Area (ft²)
            100	1000
            110	1000
            [Stages]
            Storm	Type	Invert (ft)	Height (ft)	C
            100	weir	100	 	3.0
            [Inflow hydrograph]
            Time (min)	100-yr (cfs)
            0	0
            4	10
            5	0
            """;
        var r = new OutletDesignerTool().Run(input, new DesignToolContext(UnitSystem.USCustomary));
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var row = r.Tables.Single(t => t.Title == "Routing results").Rows.Single();
        Assert.Equal(10, (double)row[1]!, 9);                    // the entered peak
        Assert.True((double)row[5]! * 43560 < 1500 + 1e-6);      // stored volume cannot exceed the entered volume
    }
}
