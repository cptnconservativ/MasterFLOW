using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Force main water hammer on a pump trip (power failure) by the method of characteristics, with pump run-down
/// from the rotating inertia, an ideal check valve, and column separation (discrete vapor cavity model); plus air
/// release, air/vacuum and combination valve locations along the profile (AWWA M51 practice) with their orifice
/// sizes, and a second run with the air valves in place. Ten States Standards §49.2 and §49.4.
/// </summary>
public sealed class ForceMainSurgeTool : IDesignTool
{
    public string Id => "force-main-surge";
    public string Name => "Force main surge and air valves";
    public string Description => "Water hammer in a sewage force main when the pumps trip (power failure): method-of-characteristics transient with pump run-down from the motor and impeller inertia, check valve closure on flow reversal and column separation where the pressure falls to vapor; maximum and minimum HGL envelopes against the pipe pressure class; wave speed from the pipe material and DR (Korteweg); air release, air/vacuum and combination valve locations along the profile (high points, grade breaks, long runs; AWWA M51 practice) with orifice sizes, and the surge rerun with those valves (Ten States Standards §49.2, §49.4).";
    public bool UsesNetwork => false;

    private const double G = 32.174, GammaW = 62.4, PsiPerFt = 0.4335, GpmPerCfs = 448.831;

    // ---------------------------------------------------------------- wave speed and air properties

    /// <summary>Pipe materials: elastic modulus (psi) for the wave speed.</summary>
    public static readonly IReadOnlyDictionary<string, double> Modulus = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
    {
        ["pvc"] = 400_000, ["ductile iron"] = 24_000_000, ["di"] = 24_000_000, ["steel"] = 30_000_000,
        ["hdpe"] = 130_000, ["pe"] = 130_000,
    };

    /// <summary>Korteweg wave speed (ft/s) for a thin-walled pipe with expansion joints (c1 = 1): a = √(K/ρ)/√(1 + (K/E)(D/e)). K and E in psi.</summary>
    public static double WaveSpeed(double kPsi, double ePsi, double dOverE)
        => Math.Sqrt(kPsi * 144 / 1.94) / Math.Sqrt(1 + kPsi / ePsi * dOverE);

    /// <summary>Atmospheric pressure head (ft of water) at elevation z (ft), standard atmosphere.</summary>
    public static double AtmosphericHead(double z) => 33.90 * Math.Pow(1 - 6.8754e-6 * z, 5.2559);

    /// <summary>Free-air flow (ft³/s at the local atmosphere) through an orifice of area A (ft²) from absolute pressure p1 to p2 (lb/ft²), air at 520 °R. Compressible isentropic orifice; choked when p1/p2 ≥ 1.893.</summary>
    public static double AirFlow(double area, double p1, double p2, double patm, double cd = 0.7)
    {
        const double k = 1.4, rAir = 1716, t = 520;
        if (p1 <= p2) return 0;
        double r = p2 / p1, rc = Math.Pow(2 / (k + 1), k / (k - 1));
        double mass = r <= rc
            ? cd * area * p1 * Math.Sqrt(k / (rAir * t)) * Math.Pow(2 / (k + 1), (k + 1) / (2 * (k - 1)))
            : cd * area * p1 * Math.Sqrt(2 * k / ((k - 1) * rAir * t) * (Math.Pow(r, 2 / k) - Math.Pow(r, (k + 1) / k)));
        double rhoAtm = patm / (rAir * t);
        return mass / rhoAtm;
    }

    /// <summary>Orifice diameter (in.) that passes <paramref name="qFree"/> ft³/s of free air from p1 to p2 (lb/ft² abs).</summary>
    public static double OrificeFor(double qFree, double p1, double p2, double patm, double cd = 0.7)
    {
        if (qFree <= 0) return 0;
        double unit = AirFlow(1, p1, p2, patm, cd);
        if (!(unit > 0)) return double.NaN;
        double a = qFree / unit;
        return Math.Sqrt(4 * a / Math.PI) * 12;
    }

    /// <summary>Hazen-Williams full-pipe flow (cfs) at slope s: V = 1.318·C·R^0.63·S^0.54.</summary>
    public static double GravityDrain(double dIn, double c, double s)
    {
        if (s <= 0) return 0;
        double d = dIn / 12;
        return 1.318 * c * Math.Pow(d / 4, 0.63) * Math.Pow(s, 0.54) * Math.PI * d * d / 4;
    }

    /// <summary>Thorley estimate of pump + motor WR² (lb·ft²) from the shaft power (hp) and speed (rpm).</summary>
    public static double EstimatedWr2(double hp, double rpm)
    {
        double pkw = hp * 0.7457, n = rpm / 1000;
        double ip = 0.03768 * Math.Pow(pkw / (n * n * n), 0.9556), im = 0.0043 * Math.Pow(pkw / n, 1.48);
        return (ip + im) * 23.73;   // kg·m² → lb·ft²
    }

    public static readonly double[] LargeOrifices = [0.5, 1, 2, 3, 4, 6, 8, 10, 12];
    public static readonly double[] SmallOrifices = [1.0 / 16, 3.0 / 32, 1.0 / 8, 3.0 / 16, 1.0 / 4, 5.0 / 16, 3.0 / 8, 7.0 / 16, 1.0 / 2];

    // ---------------------------------------------------------------- air valve locations

    public enum ValveKind { Combination, AirRelease, AirVacuum }

    public sealed record ValveSite(double Station, double Elevation, ValveKind Kind, string Reason);

    /// <summary>
    /// Air valve locations along a profile (station, pipe elevation), AWWA M51 practice: combination valves at high
    /// points; air release where an ascent flattens; air/vacuum where a descent steepens; along long runs, one valve every
    /// <paramref name="spacing"/> ft (air release on ascents, combination on descents and flat runs) and at both ends of a
    /// flat run. The last point (the discharge manhole) is open to the air and gets none.
    /// </summary>
    public static List<ValveSite> PlaceValves(IReadOnlyList<(double Sta, double Elev)> pr, double spacing, double flat)
    {
        var v = new List<ValveSite>();
        if (pr.Count < 2) return v;
        double S(int i) => (pr[i + 1].Elev - pr[i].Elev) / Math.Max(1e-9, pr[i + 1].Sta - pr[i].Sta);
        int Kind(double s) => s > flat ? 1 : s < -flat ? -1 : 0;
        for (int i = 1; i < pr.Count - 1; i++)
        {
            double s0 = S(i - 1), s1 = S(i);
            (int k0, int k1) = (Kind(s0), Kind(s1));
            ValveSite? site = (k0, k1) switch
            {
                (1, -1) => new(pr[i].Sta, pr[i].Elev, ValveKind.Combination, "high point"),
                (1, 0) => new(pr[i].Sta, pr[i].Elev, ValveKind.Combination, "high point, start of a flat run"),
                (0, -1) => new(pr[i].Sta, pr[i].Elev, ValveKind.Combination, "end of a flat run, start of a descent"),
                (-1, 0) => new(pr[i].Sta, pr[i].Elev, ValveKind.AirRelease, "start of a flat run"),
                (0, 1) => new(pr[i].Sta, pr[i].Elev, ValveKind.AirRelease, "end of a flat run, start of an ascent"),
                (-1, -1) when s1 < s0 - flat => new(pr[i].Sta, pr[i].Elev, ValveKind.AirVacuum, "increase in downslope"),
                (1, 1) when s1 < s0 - flat => new(pr[i].Sta, pr[i].Elev, ValveKind.AirRelease, "decrease in upslope"),
                _ => null,
            };
            if (site is not null) v.Add(site);
        }
        // Long runs between valves (and from the pump to the first valve).
        if (spacing > 0)
        {
            var known = new List<double> { pr[0].Sta };
            known.AddRange(v.Select(x => x.Station));
            known.Add(pr[^1].Sta);
            known.Sort();
            for (int j = 0; j < known.Count - 1; j++)
            {
                double a = known[j], b = known[j + 1];
                int extra = (int)Math.Ceiling((b - a) / spacing - 1e-9) - 1;
                for (int m = 1; m <= extra; m++)
                {
                    double st = a + (b - a) * m / (extra + 1);
                    double z = Interp(pr, st);
                    int seg = Math.Clamp(pr.ToList().FindLastIndex(x => x.Sta <= st), 0, pr.Count - 2);
                    double s = S(seg);
                    var kind = s > flat ? ValveKind.AirRelease : ValveKind.Combination;
                    v.Add(new(st, z, kind, s > flat ? "long ascent" : s < -flat ? "long descent" : "long flat run"));
                }
            }
        }
        return v.OrderBy(x => x.Station).ToList();
    }

    public static double Interp(IReadOnlyList<(double Sta, double Elev)> pr, double x)
    {
        if (x <= pr[0].Sta) return pr[0].Elev;
        for (int i = 1; i < pr.Count; i++) if (x <= pr[i].Sta) return pr[i - 1].Elev + (pr[i].Elev - pr[i - 1].Elev) * (x - pr[i - 1].Sta) / (pr[i].Sta - pr[i - 1].Sta);
        return pr[^1].Elev;
    }

    // ---------------------------------------------------------------- transient model

    /// <summary>Inputs of one pump-trip run. Elevations ft, flows cfs, lengths ft, D in.</summary>
    public sealed record SurgeModel(
        double Length, double DiameterIn, double WaveSpeed, double DarcyF, int Reaches,
        IReadOnlyList<double> NodeElev, double SuctionHead, double OutletHead,
        int Pumps, IReadOnlyList<(double Q, double H)> CurveCfs, double Q0, double Wr2, double Rpm, double Efficiency,
        double VaporHead, double Duration, IReadOnlyList<AirValve> AirValves, bool Trip = true, double Cd = 0.7);

    /// <summary>An air valve at a node: air enters through the inflow orifice below atmospheric pressure and leaves through the outflow orifice above it (areas ft²).</summary>
    public sealed record AirValve(int Node, double InArea, double OutArea);

    public sealed record SurgeRun(double[] HMax, double[] HMin, double[] Z, double Dt, double CheckValveClose, double StopTime,
        List<(double T, double Pump, double Mid, double Worst)> History, List<(double T, double Speed)> Speed,
        double MaxCavity, List<int> CavityNodes, int WorstNode, double MaxAir = 0);

    /// <summary>Pump head at full speed for one pump at flow q (cfs), linear beyond the last curve point.</summary>
    public static double CurveHead(IReadOnlyList<(double Q, double H)> c, double q)
    {
        if (q <= c[0].Q) return c[0].H;
        for (int i = 1; i < c.Count; i++) if (q <= c[i].Q) return c[i - 1].H + (c[i].H - c[i - 1].H) * (q - c[i - 1].Q) / (c[i].Q - c[i - 1].Q);
        var (a, b) = (c[^2], c[^1]);
        return b.H + (b.H - a.H) * (q - b.Q) / (b.Q - a.Q);
    }

    /// <summary>Method of characteristics, one uniform pipe, pump(s) with check valve upstream, fixed head downstream, discrete vapor cavities.</summary>
    public static SurgeRun Simulate(SurgeModel m)
    {
        int n = m.Reaches;
        double d = m.DiameterIn / 12, area = Math.PI * d * d / 4, dx = m.Length / n, dt = dx / m.WaveSpeed;
        double b = m.WaveSpeed / (G * area), r = m.DarcyF * dx / (2 * G * d * area * area);
        var z = m.NodeElev.ToArray();
        var h = new double[n + 1]; var qu = new double[n + 1]; var qd = new double[n + 1]; var vc = new double[n + 1];
        for (int i = 0; i <= n; i++) { h[i] = m.OutletHead + r * m.Q0 * m.Q0 * (n - i); qu[i] = qd[i] = m.Q0; }
        var hMax = (double[])h.Clone(); var hMin = (double[])h.Clone();
        var air = m.AirValves.Where(x => x.Node > 0 && x.Node < n).GroupBy(x => x.Node).ToDictionary(g => g.Key, g => g.First());
        var hFloor = new double[n + 1];
        for (int i = 0; i <= n; i++) hFloor[i] = z[i] + m.VaporHead - AtmosphericHead(z[i]);
        var ma = new double[n + 1];   // air mass (slug) in the pocket at an air valve; vc holds its volume there
        const double RT = 1716.0 * 520;
        double maxAir = 0;
        // Pump: rated per-pump flow and power, torque scales as α²·P(q/α)/ω0 with a floor of 40 % of rated power at shut-off.
        double q0p = m.Q0 / m.Pumps, h0p = CurveHead(m.CurveCfs, q0p);
        double omega0 = 2 * Math.PI * m.Rpm / 60, pRated = GammaW * q0p * h0p / m.Efficiency;
        double inertia = m.Wr2 / G;   // slug·ft²
        double Power(double q) => Math.Max(0.4 * pRated, GammaW * Math.Max(0, q) * CurveHead(m.CurveCfs, Math.Max(0, q)) / m.Efficiency);
        double alpha = 1; bool closed = false; double tClose = double.NaN, tStop = double.NaN;
        int steps = (int)Math.Ceiling(m.Duration / dt);
        int every = Math.Max(1, steps / 400);
        int mid = n / 2;
        var hist = new List<(double, double, double, int)>();
        var speed = new List<(double, double)>();
        double maxCav = 0; var cavNodes = new HashSet<int>();
        var hn = new double[n + 1]; var qun = new double[n + 1]; var qdn = new double[n + 1]; var vcn = new double[n + 1];
        var histRaw = new List<(double T, double[] H)>();
        for (int s = 1; s <= steps; s++)
        {
            double t = s * dt;
            // Interior nodes.
            for (int i = 1; i < n; i++)
            {
                double cp = h[i - 1] + b * qd[i - 1] - r * qd[i - 1] * Math.Abs(qd[i - 1]);
                double cm = h[i + 1] - b * qu[i + 1] + r * qu[i + 1] * Math.Abs(qu[i + 1]);
                double hp = 0.5 * (cp + cm);
                if (air.TryGetValue(i, out var av))
                {
                    double ha = AtmosphericHead(z[i]), patm = ha * GammaW;
                    if (ma[i] <= 0 && hp >= z[i]) { hn[i] = hp; qun[i] = qdn[i] = (cp - cm) / (2 * b); vcn[i] = 0; ma[i] = 0; continue; }
                    double pOld = Math.Max(1, (h[i] - z[i] + ha) * GammaW);
                    double rhoAtm = patm / RT;
                    double mdot = pOld < patm ? rhoAtm * AirFlow(av.InArea, patm, pOld, patm, m.Cd) : -rhoAtm * AirFlow(av.OutArea, pOld, patm, patm, m.Cd);
                    double mNew = Math.Max(0, ma[i] + dt * mdot);
                    double vcOld = vc[i], dq = qd[i] - qu[i];
                    double Vol(double hh) => vcOld + 0.5 * dt * ((2 * hh - cp - cm) / b + dq);
                    if (mNew <= 1e-15)
                    {
                        hn[i] = Math.Max(hp, hFloor[i]); qun[i] = qdn[i] = (cp - cm) / (2 * b); vcn[i] = 0; ma[i] = 0; continue;
                    }
                    double lo = Math.Max(0.5 * (cp + cm) - 0.5 * b * (2 * vcOld / dt + dq), z[i] - ha + 1e-6), hi = Math.Max(lo + 1, hp + 10);
                    double Gf(double hh) => (hh - z[i] + ha) * GammaW * Vol(hh) - mNew * RT;
                    for (int k = 0; k < 60 && Gf(hi) < 0; k++) hi += 2 * (hi - lo) + 10;
                    for (int k = 0; k < 80; k++) { double mm = 0.5 * (lo + hi); if (Gf(mm) < 0) lo = mm; else hi = mm; }
                    double hh = 0.5 * (lo + hi), vol = Math.Max(0, Vol(hh));
                    hn[i] = hh; qun[i] = (cp - hh) / b; qdn[i] = (hh - cm) / b; vcn[i] = vol; ma[i] = vol > 0 ? mNew : 0;
                    maxAir = Math.Max(maxAir, vol);
                    continue;
                }
                if (vc[i] <= 0 && hp >= hFloor[i])
                { hn[i] = hp; qun[i] = qdn[i] = (cp - cm) / (2 * b); vcn[i] = 0; }
                else
                {
                    hp = hFloor[i];
                    double qin = (cp - hp) / b, qout = (hp - cm) / b;
                    double v = vc[i] + 0.5 * dt * ((qout - qin) + (qd[i] - qu[i]));
                    if (v <= 0)
                    {
                        // Cavity collapses: the column rejoins (but the head cannot fall below vapor).
                        hp = 0.5 * (cp + cm);
                        if (hp < hFloor[i]) { hp = hFloor[i]; hn[i] = hp; qun[i] = (cp - hp) / b; qdn[i] = (hp - cm) / b; vcn[i] = 0; }
                        else { hn[i] = hp; qun[i] = qdn[i] = (cp - cm) / (2 * b); vcn[i] = 0; }
                    }
                    else
                    {
                        hn[i] = hp; qun[i] = qin; qdn[i] = qout; vcn[i] = v;
                        cavNodes.Add(i); maxCav = Math.Max(maxCav, v);
                    }
                }
            }
            // Downstream fixed head.
            {
                double cp = h[n - 1] + b * qd[n - 1] - r * qd[n - 1] * Math.Abs(qd[n - 1]);
                hn[n] = m.OutletHead; qun[n] = qdn[n] = (cp - m.OutletHead) / b;
            }
            // Pump end.
            {
                double cm = h[1] - b * qu[1] + r * qu[1] * Math.Abs(qu[1]);
                double qp = 0;
                if (!m.Trip) { qp = m.Q0; }
                else if (!closed)
                {
                    double F(double q) => m.SuctionHead + alpha * alpha * CurveHead(m.CurveCfs, q / m.Pumps / Math.Max(alpha, 1e-6)) - cm - b * q;
                    if (alpha <= 1e-4 || F(0) <= 0) { closed = true; tClose = t; }
                    else
                    {
                        double lo = 0, hi = Math.Max(m.Q0 * 2, 1e-3);
                        for (int k = 0; k < 30 && F(hi) > 0; k++) hi *= 2;
                        for (int k = 0; k < 60; k++) { double mm = 0.5 * (lo + hi); if (F(mm) > 0) lo = mm; else hi = mm; }
                        qp = 0.5 * (lo + hi);
                    }
                }
                if (closed)
                {
                    // Closed check valve: a vapor cavity can open at the pump discharge (inflow 0, outflow from C−).
                    if (vc[0] <= 0 && cm >= hFloor[0]) { hn[0] = cm; qun[0] = qdn[0] = 0; vcn[0] = 0; }
                    else
                    {
                        double hp0 = hFloor[0], qout = (hp0 - cm) / b;
                        double v = vc[0] + 0.5 * dt * (qout + qd[0]);
                        if (v <= 0) { hn[0] = Math.Max(cm, hFloor[0]); qun[0] = qdn[0] = 0; vcn[0] = 0; }
                        else { hn[0] = hp0; qun[0] = 0; qdn[0] = qout; vcn[0] = v; cavNodes.Add(0); maxCav = Math.Max(maxCav, v); }
                    }
                }
                else
                {
                    double hp = Math.Max(cm + b * qp, hFloor[0]);
                    hn[0] = hp; qun[0] = qdn[0] = qp; vcn[0] = 0;
                }
                if (m.Trip && !closed)
                {
                    double qa = qp / m.Pumps / Math.Max(alpha, 1e-6);
                    double torque = alpha * alpha * Power(qa) / omega0;
                    alpha = Math.Max(0, alpha - torque / (inertia * omega0) * dt);
                    if (alpha <= 0 && double.IsNaN(tStop)) tStop = t;
                }
            }
            (h, hn) = (hn, h); (qu, qun) = (qun, qu); (qd, qdn) = (qdn, qd); (vc, vcn) = (vcn, vc);
            for (int i = 0; i <= n; i++) { if (h[i] > hMax[i]) hMax[i] = h[i]; if (h[i] < hMin[i]) hMin[i] = h[i]; }
            if (s % every == 0 || s == steps) { histRaw.Add((t, (double[])h.Clone())); speed.Add((t, alpha * m.Rpm)); }
        }
        // Worst node for the history: lowest minimum pressure head.
        int worst = Enumerable.Range(1, Math.Max(1, n - 1)).OrderBy(i => hMin[i] - z[i]).First();
        double H0(int i) => m.OutletHead + r * m.Q0 * m.Q0 * (n - i);
        var history = new List<(double, double, double, double)> { (0, H0(0), H0(mid), H0(worst)) };
        history.AddRange(histRaw.Select(x => (x.T, x.H[0], x.H[mid], x.H[worst])));
        speed.Insert(0, (0, m.Rpm));
        return new SurgeRun(hMax, hMin, z, dt, tClose, tStop, history, speed, maxCav, cavNodes.OrderBy(i => i).ToList(), worst, maxAir);
    }

    // ---------------------------------------------------------------- tool

    public string SampleInput(DesignToolContext context) => """
        # Force main surge on a pump trip, and air valves. U.S. units: gpm, ft, in., psi.
        # Same keys as the lift station tool where they overlap; paste its pump curve and profile.
        pumps running = 1           # pumps that trip together (power failure)
        wet well level = 3370.0     # suction level at the trip (pump off gives the largest static head)
        discharge elevation = 3412.0
        force main diameter = 6     # in. inside
        hazen C = 120
        minor K = 6.5
        pipe material = pvc         # pvc, ductile iron, hdpe or steel; or give wave speed = … ft/s
        DR = 18                     # dimension ratio (or wall thickness = … in.)
        pressure class = 235        # psi
        surge allowance = 0         # psi allowed above the class for occasional surge (enter the pipe standard's value)
        rated speed = 1750          # rpm
        efficiency = 0.65
        # WR2 = 3.5                 # lb·ft², pump + motor + shaft (from the maker); blank = Thorley estimate
        valve spacing = 2640        # ft, longest run between air valves (AWWA M51: ¼ to ½ mile)
        vacuum differential = 2     # psi across an air/vacuum valve while it admits air
        exhaust differential = 2    # psi across it while the line fills
        entrained air = 2           # % of the pump flow, released by air release valves

        [Pump curve]
        Q (gpm)	Head (ft)
        0	95
        200	88
        300	82
        400	73
        500	61
        600	45

        [Force main profile]
        Station (ft)	Pipe elevation (ft)
        0	3366
        60	3374
        900	3390
        1800	3399
        2200	3396
        2600	3404
        """;

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Force main surge and air valves";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-FS-001", "The force main surge tool works in U.S. units (gpm, ft, in., psi); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        double? Need(string key, string what)
        {
            var v = p.OptionalNumber(key, what);
            if (v is null && !p.Has(key)) msgs.Add(CalcMessage.Error("E-FS-002", $"Give {what} ({key} = …)."));
            return v;
        }
        int pumps = (int)Math.Round(p.Number("pumps running", 1));
        double? hs = Need("wet well level", "the wet well level at the trip"), hd = Need("discharge elevation", "the force main discharge elevation");
        double? dIn = Need("force main diameter", "the force main inside diameter");
        double? lenIn = p.OptionalNumber("force main length");
        double c = p.Number("hazen C", 120), k = p.Number("minor K", 0), eff = p.Number("efficiency", 0.65), rpm = p.Number("rated speed", 1750);
        double? wr2In = p.OptionalNumber("WR2"), aIn = p.OptionalNumber("wave speed"), dr = p.OptionalNumber("DR"), wall = p.OptionalNumber("wall thickness");
        string material = p.Text("pipe material") ?? "pvc";
        double? eIn = p.OptionalNumber("modulus");
        double kw = p.Number("water bulk modulus", 319_000);
        double pClass = p.Number("pressure class", 0), allowance = p.Number("surge allowance", 0);
        double hv = p.Number("vapor pressure head", 0.8);
        double spacing = p.Number("valve spacing", 2640), flat = p.Number("flat slope", 0.001);
        double dpVac = p.Number("vacuum differential", 2), dpEx = p.Number("exhaust differential", 2), airPct = p.Number("entrained air", 2);
        double cd = p.Number("orifice coefficient", 0.7);
        int reaches = (int)Math.Round(p.Number("reaches", 0));
        double? durIn = p.OptionalNumber("duration");
        string valvesMode = (p.Text("air valves") ?? "auto").Trim().ToLowerInvariant();
        bool antiSlam = p.Flag("anti slam", true);
        double? exhaustIn = p.OptionalNumber("exhaust orifice");

        var curve = new List<(double Q, double H)>();
        foreach (var row in p.Rows("Pump curve"))
        {
            double? q = p.Cell(row, 0, "Q", "pump curve"), h = p.Cell(row, 1, "head", "pump curve");
            if (q is null || h is null || q < 0) { msgs.Add(CalcMessage.Error("E-FS-003", "Each [Pump curve] row needs Q (gpm, zero or more) and head (ft).")); continue; }
            curve.Add((q.Value, h.Value));
        }
        curve.Sort((x, y) => x.Q.CompareTo(y.Q));
        if (curve.Count < 2) msgs.Add(CalcMessage.Error("E-FS-003", "Give at least two points under [Pump curve] (Q gpm, head ft)."));
        else if (curve.Zip(curve.Skip(1)).Any(t => t.Second.H > t.First.H + 1e-9 || t.Second.Q <= t.First.Q))
            msgs.Add(CalcMessage.Error("E-FS-003", "The pump curve must have rising Q and falling head."));
        var profile = new List<(double Sta, double Elev)>();
        foreach (var row in p.Rows("Force main profile"))
        {
            double? s = p.Cell(row, 0, "station", "profile"), e = p.Cell(row, 1, "elevation", "profile");
            if (s is null || e is null) { msgs.Add(CalcMessage.Error("E-FS-004", "Each [Force main profile] row needs a station and a pipe elevation.")); continue; }
            profile.Add((s.Value, e.Value));
        }
        profile.Sort((x, y) => x.Sta.CompareTo(y.Sta));
        if (profile.Zip(profile.Skip(1)).Any(t => t.Second.Sta <= t.First.Sta)) msgs.Add(CalcMessage.Error("E-FS-004", "Profile stations must increase."));
        var userValves = new List<double>();
        foreach (var row in p.Rows("Air valves"))
        {
            double? s = p.Cell(row, 0, "station", "air valve");
            if (s is null) { msgs.Add(CalcMessage.Error("E-FS-004", "Each [Air valves] row needs a station.")); continue; }
            userValves.Add(s.Value);
        }

        if (profile.Count < 2 && lenIn is null) msgs.Add(CalcMessage.Error("E-FS-002", "Give the force main profile (two or more stations) or the force main length."));
        if (pumps < 1) msgs.Add(CalcMessage.Error("E-FS-005", "pumps running must be 1 or more."));
        if (dIn is <= 0 || !(c > 0) || !(eff > 0 && eff <= 1) || !(rpm > 0) || k < 0 || wr2In is <= 0 || aIn is <= 0 || lenIn is <= 0 || !(kw > 0) || eIn is <= 0 || exhaustIn is <= 0)
            msgs.Add(CalcMessage.Error("E-FS-005", "Diameter, length, C, speed, WR², wave speed and moduli must be above zero, efficiency 0–1, K zero or more."));
        if (dr is <= 2 || wall is <= 0) msgs.Add(CalcMessage.Error("E-FS-005", "DR must be above 2 and the wall thickness above zero."));
        if (!(spacing >= 0) || !(dpVac > 0) || !(dpEx > 0) || !(airPct >= 0) || !(cd > 0 && cd <= 1) || !(hv >= 0)) msgs.Add(CalcMessage.Error("E-FS-005", "Valve spacing, differentials, entrained air and vapor head must be positive (orifice coefficient 0–1)."));
        if (valvesMode is not ("auto" or "none" or "listed")) msgs.Add(CalcMessage.Error("E-FS-005", "air valves must be auto, listed or none."));
        if (valvesMode == "listed" && userValves.Count == 0) msgs.Add(CalcMessage.Error("E-FS-005", "air valves = listed needs stations under [Air valves]."));
        double ePsi = eIn ?? (Modulus.TryGetValue(material.Trim(), out var em) ? em : double.NaN);
        if (aIn is null && double.IsNaN(ePsi)) msgs.Add(CalcMessage.Error("E-FS-006", $"Pipe material \"{material}\" is not pvc, ductile iron, hdpe or steel; give modulus = … psi or wave speed = … ft/s."));
        if (aIn is null && dr is null && wall is null) msgs.Add(CalcMessage.Error("E-FS-006", "Give DR or wall thickness (in.) for the wave speed, or the wave speed itself."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        double D = dIn!.Value;
        if (profile.Count < 2) profile = [(0, hs!.Value), (lenIn!.Value, hd!.Value)];
        double L = lenIn ?? profile[^1].Sta - profile[0].Sta;
        if (lenIn is { } li && Math.Abs(li - (profile[^1].Sta - profile[0].Sta)) > 1)
            msgs.Add(CalcMessage.Info("I-FS-004", $"The force main length {li:F0} ft differs from the profile's {profile[^1].Sta - profile[0].Sta:F0} ft; stations are scaled to the length."));
        double scale = L / (profile[^1].Sta - profile[0].Sta);
        var pr = profile.Select(x => (Sta: (x.Sta - profile[0].Sta) * scale, x.Elev)).ToList();

        // Wave speed.
        double dOverE = dr is { } drv ? drv - 2 : D / wall!.Value;
        double a = aIn ?? WaveSpeed(kw, ePsi, dOverE);
        string aNote = aIn is not null ? $"a = {a:F0} ft/s (given)" : $"a = √(K/ρ)/√(1 + (K/E)(D/e)) = {a:F0} ft/s, K = {kw:N0} psi, E = {ePsi:N0} psi ({material}), D/e = {dOverE:G4}";

        // Steady state.
        double hiPoint = pr.Max(x => x.Elev);
        double outlet = Math.Max(hd!.Value, hiPoint);
        if (hiPoint > hd.Value + 1e-9) msgs.Add(CalcMessage.Warning("W-FS-006", $"The force main rises to {hiPoint:F2} ft, above the discharge ({hd.Value:F2}); the model holds the line full to that high point (no siphon credit). The line beyond it may run partly full and needs a combination valve at the summit."));
        double stat = outlet - hs!.Value;
        double q0gpm = SanitaryLiftStationTool.Operating(pumps, stat, L, D, c, k, curve);
        if (q0gpm <= 0) { msgs.Add(CalcMessage.Error("E-FS-007", $"The pumps' shut-off head {curve[0].H:F1} ft does not exceed the static head {stat:F1} ft: no flow to trip.")); return new(title, [], [], msgs); }
        double area = Math.PI * Math.Pow(D / 12, 2) / 4, q0 = q0gpm / GpmPerCfs, v0 = q0 / area;
        double hf = SanitaryLiftStationTool.FrictionGpm(q0gpm, L, D, c) + k * v0 * v0 / (2 * G);
        double f = hf * 2 * G * (D / 12) / (L * v0 * v0);
        double tdh = stat + hf;
        double bhpEach = q0gpm / pumps * tdh / (3960 * eff);
        double wr2 = wr2In ?? EstimatedWr2(bhpEach, rpm);
        if (wr2In is null) msgs.Add(CalcMessage.Info("I-FS-001", $"WR² = {wr2:F2} lb·ft² per pump (pump + motor) estimated from {bhpEach:F1} hp at {rpm:F0} rpm by Thorley's correlations; enter the maker's WR² for the final design (a smaller WR² gives a faster run-down and a larger down-surge)."));

        // Valves.
        var sites = valvesMode switch
        {
            "none" => [],
            "listed" => userValves.Select(s => new ValveSite(s * scale - profile[0].Sta * scale, Interp(pr, s * scale - profile[0].Sta * scale), ValveKind.Combination, "listed")).ToList(),
            _ => PlaceValves(pr, spacing, flat),
        };
        if (valvesMode == "auto")
            foreach (var s in userValves)
            {
                double st = (s - profile[0].Sta) * scale;
                if (!sites.Any(x => Math.Abs(x.Station - st) < 1)) sites.Add(new(st, Interp(pr, st), ValveKind.Combination, "listed"));
            }
        sites = sites.Where(x => x.Station > 1e-6 && x.Station < L - 1e-6).OrderBy(x => x.Station).ToList();

        // Valve schedule and sizing.
        double patmAt(double z) => AtmosphericHead(z) * GammaW;   // lb/ft²
        double qFill = q0;   // filling at the pumping rate
        var vRows = new List<IReadOnlyList<object?>>();
        var sized = new List<(ValveSite Site, double Large, double Small)>();
        foreach (var sv in sites)
        {
            int seg = Math.Clamp(pr.FindLastIndex(x => x.Sta <= sv.Station + 1e-9), 0, pr.Count - 2);
            // Steepest downslope next to the valve drains the pipe (pipe break or column separation): inflow of air.
            double sDown = 0;
            for (int j = Math.Max(0, seg - 1); j <= Math.Min(pr.Count - 2, seg + 1); j++)
                sDown = Math.Max(sDown, Math.Abs((pr[j + 1].Elev - pr[j].Elev) / (pr[j + 1].Sta - pr[j].Sta)));
            double qDrain = GravityDrain(D, c, sDown);
            double pa = patmAt(sv.Elevation);
            double inflow = sv.Kind == ValveKind.AirRelease ? double.NaN : OrificeFor(qDrain, pa, pa - dpVac * 144, pa, cd);
            double exhaust = sv.Kind == ValveKind.AirRelease ? double.NaN : OrificeFor(qFill, pa + dpEx * 144, pa, pa, cd);
            double large = sv.Kind == ValveKind.AirRelease ? double.NaN : Math.Max(inflow, exhaust);
            double largeNom = double.IsNaN(large) ? double.NaN : LargeOrifices.FirstOrDefault(x => x >= large - 1e-9, double.NaN);
            double pOp = Math.Max(0, outlet + hf * (L - sv.Station) / L - sv.Elevation) * GammaW;   // lb/ft² gauge
            double small = sv.Kind == ValveKind.AirVacuum ? double.NaN : OrificeFor(airPct / 100 * q0, pa + pOp, pa, pa, cd);
            double smallNom = double.IsNaN(small) ? double.NaN : SmallOrifices.FirstOrDefault(x => x >= small - 1e-9, double.NaN);
            string kind = sv.Kind switch { ValveKind.AirRelease => "Air release", ValveKind.AirVacuum => "Air/vacuum", _ => "Combination" };
            vRows.Add([R(sv.Station + profile[0].Sta, 0), R(sv.Elevation, 2), kind + " (wastewater)", sv.Reason, R(pOp / 144, 1), R(qDrain * 60, 0), R(inflow, 2), R(exhaust, 2), double.IsNaN(largeNom) ? (double.IsNaN(large) ? null : "over 12") : largeNom, R(small, 3), double.IsNaN(smallNom) ? (double.IsNaN(small) ? null : "over 1/2") : Frac(smallNom)]);
            sized.Add((sv, double.IsNaN(largeNom) ? large : largeNom, double.IsNaN(smallNom) ? small : smallNom));
            if (!double.IsNaN(large) && double.IsNaN(largeNom)) msgs.Add(CalcMessage.Warning("W-FS-009", $"The air/vacuum orifice at station {sv.Station + profile[0].Sta:F0} needs {large:F1} in., more than a 12 in. valve; use two valves."));
        }

        // Grid.
        int n = reaches > 0 ? Math.Clamp(reaches, 4, 2000) : Math.Clamp((int)Math.Ceiling(L / 50), 20, 200);
        var zNodes = Enumerable.Range(0, n + 1).Select(i => Interp(pr, L * i / n)).ToList();
        double dur = durIn ?? Math.Max(60, 20 * L / a);
        if (dur / (L / n / a) > 400_000) { dur = 400_000 * L / n / a; msgs.Add(CalcMessage.Info("I-FS-004", $"The run is limited to {dur:F0} s (400,000 time steps).")); }
        var curveCfs = curve.Select(x => (x.Q / GpmPerCfs, x.H)).ToList();
        SurgeModel Model(IReadOnlyList<AirValve> valves) => new(L, D, a, f, n, zNodes, hs.Value, outlet, pumps, curveCfs, q0, wr2, rpm, eff, hv, dur, valves, Cd: cd);
        var bare = Simulate(Model([]));
        // Air/vacuum and combination valves admit air through the large orifice; air release valves (small orifice only) do
        // not. Two runs: a standard valve expels the air through the large orifice, an anti-slam valve through the small one.
        double OrA(double din) => Math.PI * din * din / 4 / 144;
        var admit = sized.Where(x => x.Site.Kind != ValveKind.AirRelease && double.IsFinite(x.Large)).ToList();
        List<AirValve> Valves(bool slow) => admit.Select(x => new AirValve((int)Math.Round(x.Site.Station / L * n), OrA(x.Large),
            OrA(exhaustIn ?? (slow ? (double.IsFinite(x.Small) ? x.Small : SmallOrifices[^1]) : x.Large)))).ToList();
        var std = admit.Count > 0 ? Simulate(Model(Valves(false))) : null;
        var slow = admit.Count > 0 && exhaustIn is null ? Simulate(Model(Valves(true))) : null;
        var with = antiSlam && slow is not null ? slow : std;
        string withName = with is null ? "" : with == slow ? "anti-slam air valves" : exhaustIn is not null ? $"air valves ({exhaustIn:G3} in. exhaust)" : "standard air valves";

        double hJ = a * v0 / G;
        double tCrit = 2 * L / a;
        double Psi(double ft) => ft * PsiPerFt;
        double maxP(SurgeRun r) => Enumerable.Range(0, n + 1).Max(i => Psi(r.HMax[i] - r.Z[i]));
        double minP(SurgeRun r) => Enumerable.Range(0, n + 1).Min(i => Psi(r.HMin[i] - r.Z[i]));
        int maxAt(SurgeRun r) => Enumerable.Range(0, n + 1).OrderByDescending(i => r.HMax[i] - r.Z[i]).First();
        double steadyMax = Enumerable.Range(0, n + 1).Max(i => Psi(outlet + hf * (n - i) / n - zNodes[i]));
        double limit = pClass + allowance;
        var gov = with ?? bare;

        var summary = new List<string>
        {
            $"Steady: {pumps} pump{(pumps > 1 ? "s" : "")} at {q0gpm:F0} gpm, {v0:F2} ft/s, TDH {tdh:F1} ft; wave speed {a:F0} ft/s, 2L/a = {tCrit:F1} s; Joukowsky a·V/g = {hJ:F0} ft ({Psi(hJ):F0} psi).",
            $"Pump trip: check valve closes at {bare.CheckValveClose:F1} s ({(bare.CheckValveClose < tCrit ? "inside" : "after")} 2L/a), WR² {wr2:F2} lb·ft² per pump.",
            $"Without air valves: maximum {maxP(bare):F0} psi, minimum {minP(bare):F1} psi; " + (bare.CavityNodes.Count > 0 ? $"COLUMN SEPARATION from station {L * bare.CavityNodes[0] / n + profile[0].Sta:F0} to {L * bare.CavityNodes[^1] / n + profile[0].Sta:F0}." : "no column separation."),
        };
        string Run1(SurgeRun r) => $"maximum {maxP(r):F0} psi, minimum {minP(r):F1} psi; " + (r.CavityNodes.Count > 0 ? $"vapor cavities from station {L * r.CavityNodes[0] / n + profile[0].Sta:F0} to {L * r.CavityNodes[^1] / n + profile[0].Sta:F0}." : "no vapor cavities.");
        if (std is not null) summary.Add($"With {admit.Count} air/vacuum or combination valve{(admit.Count > 1 ? "s" : "")}, standard (air out through the large orifice): " + Run1(std));
        if (slow is not null) summary.Add("Same valves, anti-slam (air out through the small orifice): " + Run1(slow));
        if (pClass > 0) summary.Add($"Against the {pClass:G4} psi class{(allowance > 0 ? $" + {allowance:G4} psi surge allowance" : "")}: {(maxP(gov) <= limit + 1e-9 ? "OK" : "EXCEEDED")}.");

        if (bare.CavityNodes.Count > 0)
            msgs.Add(CalcMessage.Warning("W-FS-001", $"Without air valves the pressure falls to vapor and the water column separates between stations {L * bare.CavityNodes[0] / n:F0} and {L * bare.CavityNodes[^1] / n:F0} (largest cavity {bare.MaxCavity * 7.4805:F1} gal); the rejoining column raises the pressure to {maxP(bare):F0} psi. Air/vacuum valves at the high points, a surge tank or a flywheel are needed (Ten States §49.2, §49.4)."));
        if (with is not null && with.CavityNodes.Count > 0)
            msgs.Add(CalcMessage.Warning("W-FS-002", $"With the {withName} vapor cavities still form between stations {L * with.CavityNodes[0] / n + profile[0].Sta:F0} and {L * with.CavityNodes[^1] / n + profile[0].Sta:F0}; air valves at high points do not stop the down-surge near the pump. Consider a flywheel (more WR²), a hydropneumatic surge tank or a surge anticipating valve."));
        if (std is not null && slow is not null && maxP(std) > maxP(slow) + 5)
            msgs.Add(CalcMessage.Warning("W-FS-010", $"With standard air valves the air escapes fast and the columns rejoin at up to {maxP(std):F0} psi, against {maxP(slow):F0} psi when the exhaust is throttled: specify anti-slam (surge-check) combination valves for sewage."));
        if (pClass > 0 && maxP(gov) > limit + 1e-9)
            msgs.Add(CalcMessage.Warning("W-FS-003", $"Transient pressure {maxP(gov):F0} psi at station {L * maxAt(gov) / n:F0} exceeds the {limit:G4} psi allowed (class{(allowance > 0 ? " + surge allowance" : "")}): use a surge anticipating or relief valve, a hydropneumatic tank, a controlled (slow-closing) check valve or a heavier class (Ten States §49.4; confirm with a full transient analysis)."));
        if (pClass > 0 && steadyMax > pClass) msgs.Add(CalcMessage.Warning("W-FS-004", $"The steady operating pressure {steadyMax:F0} psi exceeds the {pClass:G4} psi class."));
        if (minP(gov) < -1e-6 && sites.Count == 0)
            msgs.Add(CalcMessage.Warning("W-FS-005", $"The pressure falls below atmospheric (minimum {minP(gov):F1} psi) and no air valves are modeled; check the pipe for full vacuum (Ten States §49.2: vacuum relief valves may be necessary)."));
        if (v0 < 2 - 1e-9) msgs.Add(CalcMessage.Warning("W-FS-007", $"Force main velocity {v0:F2} ft/s is below the 2 ft/s cleansing velocity (Ten States §49.1)."));
        if (v0 > 8 + 1e-9) msgs.Add(CalcMessage.Warning("W-FS-007", $"Force main velocity {v0:F2} ft/s exceeds the 8 ft/s recommended maximum (Ten States §49.1)."));
        // Steady HGL below the pipe anywhere: negative pressure in normal operation.
        for (int i = 1; i < n; i++)
            if (outlet + hf * (n - i) / n < zNodes[i] - 1e-6) { msgs.Add(CalcMessage.Warning("W-FS-008", $"The steady HGL is below the pipe at station {L * i / n:F0}: negative pressure in normal operation; lower the pipe or raise the outlet.")); break; }

        if (sites.Count > 0)
            msgs.Add(CalcMessage.Info("I-FS-002", "Air valve locations follow AWWA M51 practice (high points, grade breaks, long runs) and Ten States §49.2 (air relief at high points; vacuum relief where negative pressure can occur). Use valves made for sewage (long body, back-flushing), in a vented vault. Large orifices pass the pipe's gravity drain flow at the vacuum differential and the filling flow at the exhaust differential; small orifices release the entrained air at the operating pressure. Check the selected valve against the maker's flow curves."));

        msgs.Add(CalcMessage.Info("I-FS-003", $"Method of characteristics, {n} reaches, Δt = {bare.Dt:F3} s, {dur:F0} s run; friction as a constant Darcy f = {f:F4} equal to the Hazen-Williams + minor losses at the steady flow; ideal check valve (closes on reverse flow, no slam); vapor head {hv:G3} ft absolute; air valves admit air through the large orifice and expel it through the {(exhaustIn is not null ? $"{exhaustIn:G3} in. exhaust orifice" : antiSlam ? "small orifice (anti slam)" : "large orifice")}, isothermal air pocket; air release valves are not modeled in the transient; the discharge manhole holds a fixed head. Pump start-up, check valve slam and air trapped during normal pumping are not modeled."));

        // Tables.
        var envRows = new List<IReadOnlyList<object?>>();
        for (int i = 0; i <= n; i++)
        {
            double st = L * i / n;
            envRows.Add([R(st + profile[0].Sta, 0), R(zNodes[i], 2), R(outlet + hf * (n - i) / n, 2), R(bare.HMax[i], 2), R(bare.HMin[i], 2), R(Psi(bare.HMax[i] - zNodes[i]), 1), R(Psi(bare.HMin[i] - zNodes[i]), 1),
                with is null ? null : R(with.HMax[i], 2), with is null ? null : R(with.HMin[i], 2), with is null ? null : R(Psi(with.HMax[i] - zNodes[i]), 1), with is null ? null : R(Psi(with.HMin[i] - zNodes[i]), 1)]);
        }
        List<IReadOnlyList<object?>> keyRows =
        [
            ["Steady flow (gpm)", R(q0gpm, 0)], ["Velocity (ft/s)", R(v0, 2)], ["TDH (ft)", R(tdh, 2)], ["Static head (ft)", R(stat, 2)],
            ["Wave speed a (ft/s)", R(a, 0)], ["2L/a (s)", R(tCrit, 2)], ["Joukowsky ΔH = a·V/g (ft)", R(hJ, 1)], ["Joukowsky (psi)", R(Psi(hJ), 1)],
            ["Static + Joukowsky at the pump (psi)", R(Psi(stat + hJ), 0)],
            ["WR² per pump (lb·ft²)", R(wr2, 2)], ["Check valve closes (s)", R(bare.CheckValveClose, 2)],
            ["Max pressure, no valves (psi)", R(maxP(bare), 1)], ["Min pressure, no valves (psi)", R(minP(bare), 1)],
            ["Largest vapor cavity, no valves (gal)", R(bare.MaxCavity * 7.4805, 2)],
        ];
        if (std is not null) { keyRows.Add(["Max pressure, standard air valves (psi)", R(maxP(std), 1)]); keyRows.Add(["Min pressure, standard air valves (psi)", R(minP(std), 1)]); }
        if (slow is not null) { keyRows.Add(["Max pressure, anti-slam air valves (psi)", R(maxP(slow), 1)]); keyRows.Add(["Min pressure, anti-slam air valves (psi)", R(minP(slow), 1)]); keyRows.Add(["Largest air pocket, anti-slam (ft³)", R(slow.MaxAir, 2)]); }
        if (pClass > 0) keyRows.Add(["Allowed (class + surge allowance, psi)", R(limit, 0)]);
        var tables = new List<ToolTable>
        {
            new("Surge summary", ["Item", "Value"], keyRows, [aNote + ".", $"Pump trip of {pumps} pump{(pumps > 1 ? "s" : "")} from the wet well at {hs.Value:F2} ft to the outlet head {outlet:F2} ft."]),
            new("Air valve schedule", ["Station (ft)", "Pipe elev. (ft)", "Valve", "Reason", "Operating pressure (psi)", "Drain air inflow (cfm)", "Inflow orifice (in.)", "Exhaust orifice (in.)", "Large orifice (in.)", "Small orifice req. (in.)", "Small orifice (in.)"], vRows,
                [$"Inflow: gravity drain of the pipe on the steepest adjacent downslope (Hazen-Williams full pipe) at {dpVac:G3} psi vacuum; exhaust: filling at {qFill * GpmPerCfs:F0} gpm at {dpEx:G3} psi; small orifice: {airPct:G3} % free air at the operating pressure. Compressible orifice flow, Cd = {cd:G2}.",
                 sites.Count == 0 ? "No air valves." : $"Valve spacing limit {spacing:F0} ft on long runs; flat is |S| ≤ {flat:G3}."]),
            new("HGL envelopes", ["Station (ft)", "Pipe (ft)", "Steady HGL (ft)", "Max HGL, no valves (ft)", "Min HGL, no valves (ft)", "Max p, no valves (psi)", "Min p, no valves (psi)", "Max HGL, with valves (ft)", "Min HGL, with valves (ft)", "Max p, with valves (psi)", "Min p, with valves (psi)"], envRows,
                ["Pressures are gauge at the pipe elevation given in the profile (enter the pipe centerline or crown).", with is null ? "No air valves admit air." : $"\"With valves\" columns: {withName} (anti slam = {(antiSlam ? "yes" : "no")})."]),
        };

        var envSeries = new List<ChartSeries>
        {
            new("Pipe", pr.Select(x => (x.Sta + profile[0].Sta, x.Elev)).ToList()),
            new("Steady HGL", [(profile[0].Sta, outlet + hf), (L + profile[0].Sta, outlet)], Dashed: true),
            new("Max HGL, no valves", Enumerable.Range(0, n + 1).Select(i => (L * i / n + profile[0].Sta, R(bare.HMax[i], 2))).ToList()),
            new("Min HGL, no valves", Enumerable.Range(0, n + 1).Select(i => (L * i / n + profile[0].Sta, R(bare.HMin[i], 2))).ToList()),
        };
        if (with is not null)
        {
            envSeries.Add(new($"Max HGL, {withName}", Enumerable.Range(0, n + 1).Select(i => (L * i / n + profile[0].Sta, R(with.HMax[i], 2))).ToList(), Dashed: true));
            envSeries.Add(new($"Min HGL, {withName}", Enumerable.Range(0, n + 1).Select(i => (L * i / n + profile[0].Sta, R(with.HMin[i], 2))).ToList(), Dashed: true));
            envSeries.Add(new("Air valves", sites.Select(x => (x.Station + profile[0].Sta, x.Elevation)).ToList(), MarkersOnly: true));
        }
        if (pClass > 0) envSeries.Add(new("Pressure class at the pipe", Enumerable.Range(0, n + 1).Select(i => (L * i / n + profile[0].Sta, R(zNodes[i] + limit / PsiPerFt, 2))).ToList(), Dashed: true));
        var charts = new List<ToolChart>
        {
            new("Force main profile and transient HGL envelopes", "Station (ft)", "Elevation (ft)", envSeries),
            new("Head after the pump trip (no air valves)", "Time (s)", "HGL (ft)",
            [
                new("At the pump", bare.History.Select(x => (R(x.T, 3), R(x.Pump, 2))).ToList()),
                new($"Mid-length (sta {L / 2 + profile[0].Sta:F0})", bare.History.Select(x => (R(x.T, 3), R(x.Mid, 2))).ToList()),
                new($"Lowest pressure (sta {L * bare.WorstNode / n + profile[0].Sta:F0})", bare.History.Select(x => (R(x.T, 3), R(x.Worst, 2))).ToList(), Dashed: true),
            ]),
            new("Pump run-down", "Time (s)", "Speed (rpm)", [new("Speed", bare.Speed.Where(x => double.IsNaN(bare.CheckValveClose) || x.T <= bare.CheckValveClose * 1.5 + 1).Select(x => (R(x.T, 3), R(x.Speed, 0))).ToList())]),
        };
        return new ToolResult(title, summary, tables, msgs) { Charts = charts };
    }

    private static string Frac(double x)
    {
        int s = (int)Math.Round(x * 32);
        int g = Gcd(s, 32);
        return $"{s / g}/{32 / g}";
    }
    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
