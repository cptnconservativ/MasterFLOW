using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests;

/// <summary>Force main surge (method of characteristics pump trip) and air valve placement and sizing.</summary>
public class ForceMainSurgeTests
{
    private static readonly ForceMainSurgeTool Tool = new();
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);
    private static string Sample => Tool.SampleInput(Us);
    private static ToolResult Run(string input) => Tool.Run(input, Us);
    private static readonly List<(double Q, double H)> CurveCfs = new List<(double, double)> { (0, 95), (200, 88), (300, 82), (400, 73), (500, 61), (600, 45) }.Select(x => (x.Item1 / 448.831, x.Item2)).ToList();

    private static ForceMainSurgeTool.SurgeModel Flat(double wr2, double f = 1e-9, bool trip = true, double a = 1000)
    {
        // 4,000 ft level pipe deep below the wet well datum so the down-surge never reaches vapor.
        const int n = 40;
        var z = Enumerable.Repeat(2900.0, n + 1).ToList();
        double q0 = SanitaryLiftStationTool.Operating(1, 60, 4000, 6, 1e6, 0, CurveCfs.Select(x => (x.Q * 448.831, x.H)).ToList()) / 448.831;
        return new(4000, 6, a, f, n, z, 3300, 3360, 1, CurveCfs, q0, wr2, 1750, 0.65, 0.8, 30, [], trip);
    }

    [Fact]
    public void Sample_RunsAndFlagsColumnSeparation_AndSiIsRefused()
    {
        var r = Run(Sample);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        Assert.Contains(r.Messages, m => m.Code == "W-FS-001");
        Assert.Contains(r.Messages, m => m.Code == "W-FS-010");   // standard valves slam harder than anti-slam valves
        Assert.Equal(3, r.Charts.Count);
        Assert.Equal(3, r.Tables[1].Rows.Count);                   // two air release valves on the ascent, one combination at the summit
        Assert.False(Tool.Run(Sample, new DesignToolContext(UnitSystem.SI)).Succeeded);
    }

    [Fact]
    public void WaveSpeed_Korteweg_ByHand()
    {
        // PVC DR18: D/e = 16; √(319,000·144/1.94) = 4,866 ft/s; /√(1 + 0.7975·16) = 1,312 ft/s.
        double a = ForceMainSurgeTool.WaveSpeed(319_000, 400_000, 16);
        Assert.Equal(Math.Sqrt(319_000 * 144 / 1.94) / Math.Sqrt(1 + 319_000.0 / 400_000 * 16), a, 9);
        Assert.InRange(a, 1300, 1320);
        // Ductile iron is far stiffer: about 4,100 ft/s at D/e = 30.
        Assert.InRange(ForceMainSurgeTool.WaveSpeed(319_000, 24_000_000, 30), 4000, 4200);
    }

    [Fact]
    public void InstantStop_GivesJoukowskyDownsurge_AtThePump()
    {
        var m = Flat(wr2: 0.001);
        var r = ForceMainSurgeTool.Simulate(m);
        double v0 = m.Q0 / (Math.PI * 0.25 * 0.25);
        double joukowsky = m.WaveSpeed * v0 / 32.174;
        double drop = 3360 - r.HMin[0];
        Assert.InRange(drop / joukowsky, 0.97, 1.03);
        Assert.Empty(r.CavityNodes);
        Assert.True(r.CheckValveClose < 2 * 4000 / m.WaveSpeed);
    }

    [Fact]
    public void Inertia_SlowsTheRunDown_AndReducesTheDownsurge()
    {
        var light = ForceMainSurgeTool.Simulate(Flat(0.5));
        var heavy = ForceMainSurgeTool.Simulate(Flat(20));
        Assert.True(heavy.CheckValveClose > light.CheckValveClose);
        Assert.True(heavy.HMin[0] > light.HMin[0]);
    }

    [Fact]
    public void NoTrip_HoldsTheSteadyState()
    {
        var m = Flat(2, f: 0.02, trip: false);
        var r = ForceMainSurgeTool.Simulate(m);
        for (int i = 0; i <= m.Reaches; i++) Assert.True(r.HMax[i] - r.HMin[i] < 1e-6, $"node {i}");
    }

    [Fact]
    public void ColumnSeparation_IsCappedAtVapor()
    {
        // Pipe at the wet well level: the Joukowsky drop pulls the head far below vapor, which the model must not pass.
        var m = Flat(0.001) with { NodeElev = Enumerable.Repeat(3300.0, 41).ToList() };
        var r = ForceMainSurgeTool.Simulate(m);
        Assert.NotEmpty(r.CavityNodes);
        double floor = 3300 + 0.8 - ForceMainSurgeTool.AtmosphericHead(3300);
        Assert.All(r.HMin, h => Assert.True(h >= floor - 1e-6));
    }

    [Fact]
    public void ValvePlacement_FollowsGradeBreaks()
    {
        List<(double, double)> pr = [(0, 100), (500, 110), (1000, 115), (1500, 112), (2000, 100), (2500, 102), (3000, 104), (9000, 160)];
        var v = ForceMainSurgeTool.PlaceValves(pr, 2640, 0.001);
        Assert.Contains(v, x => x.Station == 500 && x.Kind == ForceMainSurgeTool.ValveKind.AirRelease);   // ascent flattens
        Assert.Contains(v, x => x.Station == 1000 && x.Kind == ForceMainSurgeTool.ValveKind.Combination); // summit
        Assert.Contains(v, x => x.Station == 1500 && x.Kind == ForceMainSurgeTool.ValveKind.AirVacuum);   // descent steepens
        Assert.DoesNotContain(v, x => x.Station == 2000);                                                 // low point
        // 7,500 ft from the valve at 1,500 to the end: two extra air release valves (4,000 and 6,500) keep runs under 2,640 ft.
        Assert.Equal([4000.0, 6500.0], v.Where(x => x.Reason == "long ascent").Select(x => x.Station));
        Assert.DoesNotContain(v, x => x.Station == 9000);
    }

    [Fact]
    public void AirOrifice_FlowIsContinuousAtChoking_AndInverts()
    {
        double pa = 2116.2, area = Math.PI / 4 / 144;   // 1 in. orifice
        double pc = pa / Math.Pow(2 / 2.4, 1.4 / 0.4);
        double below = ForceMainSurgeTool.AirFlow(area, pc * 0.9999, pa, pa), above = ForceMainSurgeTool.AirFlow(area, pc * 1.0001, pa, pa);
        Assert.InRange(above / below, 0.999, 1.002);
        double q = ForceMainSurgeTool.AirFlow(area, pa + 2 * 144, pa, pa);
        Assert.Equal(1.0, ForceMainSurgeTool.OrificeFor(q, pa + 2 * 144, pa, pa), 6);
        // At 2 psi the flow is close to the incompressible orifice: Cd·A·√(2Δp/ρ), ρ = p/(R·T), about 110 cfm.
        double incompressible = 0.7 * area * Math.Sqrt(2 * 2 * 144 / (pa / (1716.0 * 520)));
        Assert.InRange(q / incompressible, 0.85, 1.05);
    }

    [Fact]
    public void GravityDrain_HazenWilliams_ByHand()
    {
        // 6 in., C 120, S 0.02: V = 1.318·120·(0.125)^0.63·0.02^0.54.
        double v = 1.318 * 120 * Math.Pow(0.125, 0.63) * Math.Pow(0.02, 0.54);
        Assert.Equal(v * Math.PI * 0.25 * 0.25, ForceMainSurgeTool.GravityDrain(6, 120, 0.02), 9);
        Assert.Equal(0, ForceMainSurgeTool.GravityDrain(6, 120, -0.01));
    }

    [Fact]
    public void ThorleyInertia_IsPlausible()
    {
        double wr2 = ForceMainSurgeTool.EstimatedWr2(10, 1750);
        Assert.InRange(wr2, 1, 5);
        Assert.True(ForceMainSurgeTool.EstimatedWr2(50, 1750) > wr2);
    }

    [Fact]
    public void HeavierPipe_OrHigherClass_ChangesTheVerdict()
    {
        Assert.Contains(Run(Sample.Replace("pressure class = 235", "pressure class = 50")).Messages, m => m.Code == "W-FS-003");
        // Ductile iron raises the wave speed about threefold.
        var di = Run(Sample.Replace("pipe material = pvc", "pipe material = ductile iron").Replace("DR = 18", "wall thickness = 0.25"));
        Assert.True(di.Succeeded);
        Assert.True((double)di.Tables[0].Rows.First(x => (string)x[0]! == "Wave speed a (ft/s)")[1]! > 3500);
    }

    [Fact]
    public void BadInput_IsRefused()
    {
        Assert.Contains(Run(Sample.Replace("wet well level = 3370.0", "")).Messages, m => m.Code == "E-FS-002");
        Assert.Contains(Run(Sample.Replace("pipe material = pvc", "pipe material = clay")).Messages, m => m.Code == "E-FS-006");
        Assert.Contains(Run(Sample.Replace("DR = 18", "")).Messages, m => m.Code == "E-FS-006");
        Assert.Contains(Run(Sample.Replace("entrained air = 2", "entrained air = 2\nair valves = listed")).Messages, m => m.Code == "E-FS-005");
        Assert.Contains(Run(Sample.Replace("force main diameter = 6", "force main diameter = -6")).Messages, m => m.Code == "E-FS-005");
        Assert.Contains(Run(Sample.Replace("discharge elevation = 3412.0", "discharge elevation = 3500")).Messages, m => m.Code == "E-FS-007");
        var none = Run(Sample.Replace("entrained air = 2", "entrained air = 2\nair valves = none"));
        Assert.True(none.Succeeded);
        Assert.Empty(none.Tables[1].Rows);
        Assert.Contains(none.Messages, m => m.Code == "W-FS-005");
    }
}
