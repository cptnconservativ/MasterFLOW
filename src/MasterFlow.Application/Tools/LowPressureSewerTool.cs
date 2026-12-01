using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Low-pressure (grinder pump) sewer system by Rapid City IDCM §3.14.1, §3.15.7 and §3.15.8: design flows on a
/// branched pressure main by the rational method (Q = A·N + B) or the maximum-simultaneous-operation probability
/// method, main sizes that keep 2.5 ft/s at every reach, Hazen-Williams friction plus a minor loss allowance, the
/// hydraulic grade line from the discharge back to every branch end (no siphon credit past a high point), maximum
/// static and total dynamic head at the lots on each reach with the lowest elevation a grinder pump can be set, the
/// 40–50 psig operating pressure limit and the 8 gpm at 50 psig pump requirement, service line velocity (3–10 ft/s),
/// pump cycle time, storage, pipe pressure rating at pump shutoff, detention time, and the cleanouts and air
/// release valves along the main.
/// </summary>
public sealed class LowPressureSewerTool : IDesignTool
{
    public string Id => "low-pressure-sewer";
    public string Name => "Low-pressure grinder pump sewer";
    public string Description => "Low-pressure sewer served by grinder pumps (Rapid City IDCM §3.14.1, §3.15.7–3.15.8): design flow on each reach of a branched pressure main by the rational method Q = A·N + B or the maximum-simultaneous-pump probability method, main sizes that keep 2.5 ft/s, Hazen-Williams friction plus minor losses, the HGL from the discharge to every branch end, maximum static head and TDH at the lots on each reach and the lowest elevation the grinder pump can be set, 50 psig operating limit and 8 gpm at 50 psig, service line velocity 3–10 ft/s, pump cycle, storage, pressure rating at shutoff, detention time, cleanouts every 500 ft and air release valves.";
    public bool UsesNetwork => false;

    private const double GpmPerCfs = 448.831, PsiPerFt = 0.4335;

    /// <summary>Standard pressure sewer pipe: nominal (in.), inside diameter (in.), pressure rating (psi), description.</summary>
    public static readonly (double Nominal, double Id, double Rating, string Spec)[] Pipes =
    [
        (1.25, InsideD(1.660, 21), 200, "PVC ASTM D2241 SDR 21 (PC 200)"),
        (1.5, InsideD(1.900, 21), 200, "PVC ASTM D2241 SDR 21 (PC 200)"),
        (2, InsideD(2.375, 21), 200, "PVC ASTM D2241 SDR 21 (PC 200)"),
        (2.5, InsideD(2.875, 21), 200, "PVC ASTM D2241 SDR 21 (PC 200)"),
        (3, InsideD(3.500, 21), 200, "PVC ASTM D2241 SDR 21 (PC 200)"),
        (4, InsideD(4.80, 18), 235, "PVC AWWA C900 DR 18 (PC 235)"),
        (6, InsideD(6.90, 18), 235, "PVC AWWA C900 DR 18 (PC 235)"),
        (8, InsideD(9.05, 18), 235, "PVC AWWA C900 DR 18 (PC 235)"),
    ];

    private static double InsideD(double od, double sdr) => Math.Round(od - 2 * od / sdr, 3);

    /// <summary>
    /// Maximum number of grinder pumps expected to run at once among <paramref name="n"/> connected units (the
    /// probability table published for semi-positive displacement grinder pump systems): 1→1, 2–3→2, 4–9→3, 10–18→4,
    /// 19–30→5, 31–50→6, 51–80→7, 81–113→8, then one more for every 33 units.
    /// </summary>
    public static int MaxSimultaneous(int n)
    {
        if (n <= 0) return 0;
        int[] upTo = [1, 3, 9, 18, 30, 50, 80, 113];
        for (int i = 0; i < upTo.Length; i++) if (n <= upTo[i]) return i + 1;
        return 8 + (int)Math.Ceiling((n - 113) / 33.0);
    }

    /// <summary>Hazen-Williams friction (ft) for <paramref name="gpm"/> in <paramref name="lengthFt"/> of pipe with inside diameter <paramref name="idIn"/> in.</summary>
    public static double Friction(double gpm, double lengthFt, double idIn, double c) => gpm <= 0 ? 0 : PumpStationTool.HazenWilliams(gpm / GpmPerCfs, lengthFt, idIn / 12, c);

    /// <summary>Velocity (ft/s) of <paramref name="gpm"/> in a pipe of inside diameter <paramref name="idIn"/> in.</summary>
    public static double Velocity(double gpm, double idIn) => gpm / GpmPerCfs / (Math.PI * Math.Pow(idIn / 12, 2) / 4);

    /// <summary>Pump flow (gpm) at <paramref name="head"/> ft by straight lines between curve points; 0 above the last point.</summary>
    public static double CurveFlow(IReadOnlyList<(double H, double Q)> curve, double head)
    {
        if (head <= curve[0].H) return curve[0].Q;
        for (int i = 1; i < curve.Count; i++)
            if (head <= curve[i].H) return curve[i - 1].Q + (curve[i].Q - curve[i - 1].Q) * (head - curve[i - 1].H) / (curve[i].H - curve[i - 1].H);
        return 0;
    }

    public string SampleInput(DesignToolContext context) => """
        # Low-pressure grinder pump sewer (Rapid City IDCM §3.14.1, §3.15.7, §3.15.8). U.S. units: ft, in., gpm, psi.
        # Reaches: Downstream = the reach the flow goes to (blank for the reach at the discharge). Elevations are the
        # main at each end; split a reach at every high point. Lots = grinder pump units connected along the reach.
        # Pump elev = pump-off level of the lowest unit on the reach (blank: main elevation minus "pump below main").
        method = rational           # rational (Q = A·N + B) or probability (maximum pumps running at once)
        A = 0.5                     # gpm per unit, rational method
        B = 20                      # gpm, rational method
        persons per unit = 2.65     # IDCM §3.12.2
        per capita flow = 100       # gpd per person (IDCM §3.15.7 pump cycle basis)
        discharge elevation = 3478.0   # ft, where the main discharges (gravity manhole, above the water)
        C = 130                     # Hazen-Williams (conservative; new PVC is about 150)
        minor loss allowance = 10   # % added to friction for valves and fittings
        min velocity = 2.5          # ft/s at design flow (IDCM §3.14.1 4a)
        service length = 120        # ft, pump to the main (longest service)
        service size = 1.25         # in. nominal, PVC D2241 PC 200
        pump down volume = 15       # gal per pump cycle
        net storage = 70            # gal in each unit (IDCM minimum 50)
        overflow tank = 500         # gal, system emergency overflow tank (IDCM minimum 500)

        [Pump curve]
        Head (ft)	Flow (gpm)
        0	32
        40	28
        80	21
        115.5	14
        140	8
        160	0

        [Reaches]
        Reach	Downstream	Length (ft)	Up elev (ft)	Down elev (ft)	Lots	Pump elev (ft)	Size (in)
        A-1	A-2	450	3462.0	3458.5	6	3458.0
        A-2	M-1	520	3458.5	3466.0	8	3455.0
        B-1	M-1	600	3452.0	3466.0	10	3449.0
        M-1	M-2	480	3466.0	3471.5	4	3463.0
        M-2		650	3471.5	3474.0	9	3468.0
        """;

    private sealed class Reach
    {
        public required string Name { get; init; }
        public string? Down;
        public Reach? DownReach;
        public required double L, ElUp, ElDn;
        public int Lots;
        public double? PumpEl, Size, GivenId;
        public int N;                   // units upstream, this reach included
        public double Q, Qavg, D, IdIn, Rating, V, Hf, HglUp, HglDn, Tdh, Static, PumpQ, VServ, Pmax, Pshut, MinPumpEl, Detention, DetToOutlet;
        public string Spec = "";
        public bool Summit;
        public List<Reach> Up = [];
    }

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Low-pressure grinder pump sewer";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-LP-001", "The low-pressure sewer tool works in U.S. units (ft, in., gpm, psi); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        string method = (p.Text("method") ?? "rational").ToLowerInvariant();
        bool prob = method.StartsWith("prob");
        if (!prob && !method.StartsWith("rat")) msgs.Add(CalcMessage.Error("E-LP-003", $"method \"{p.Text("method")}\" is not rational or probability."));
        double a = p.Number("A", 0.5), b = p.Number("B", 20), persons = p.Number("persons per unit", 2.65), gpcd = p.Number("per capita flow", 100);
        double? dischargeEl = p.OptionalNumber("discharge elevation");
        double dischargePsi = p.Number("discharge pressure", 0), c = p.Number("C", 130), minor = p.Number("minor loss allowance", 10) / 100;
        double vMin = p.Number("min velocity", 2.5), servL = p.Number("service length", 100), servSize = p.Number("service size", 1.25);
        double? servId = p.OptionalNumber("service ID");
        double pumpBelow = p.Number("pump below main", 3), pdv = p.Number("pump down volume", 15), maxPsi = p.Number("max operating pressure", 50);
        double minPumpQ = p.Number("min pump flow", 8), cleanout = p.Number("cleanout spacing", 500), detLimit = p.Number("detention limit", 90);
        double? storage = p.OptionalNumber("net storage"), overflow = p.OptionalNumber("overflow tank"), pumpFlow = p.OptionalNumber("pump flow"), shutoff = p.OptionalNumber("shutoff head");
        double minMain = p.Number("min main ID", 1.25);

        if (dischargeEl is null) msgs.Add(CalcMessage.Error("E-LP-002", "Give the elevation where the main discharges (discharge elevation = …)."));
        if (!(a >= 0) || !(b >= 0) || !(persons > 0) || !(gpcd > 0) || !(c > 0) || minor < 0 || !(vMin > 0) || !(servL >= 0) || !(servSize > 0) || servId is <= 0 || pumpBelow < 0 || !(pdv > 0)
            || !(maxPsi > 0) || minPumpQ < 0 || !(cleanout > 0) || !(detLimit > 0) || storage is < 0 || overflow is < 0 || pumpFlow is <= 0 || shutoff is <= 0 || dischargePsi < 0 || !(minMain > 0))
            msgs.Add(CalcMessage.Error("E-LP-003", "C, velocity, persons, per capita flow, pump down volume, pressure, spacing and pump flow must be above zero; A, B, minor losses, lengths and storage zero or more."));

        // Pump curve, or a constant flow.
        var curve = new List<(double H, double Q)>();
        foreach (var r in p.Rows("Pump curve"))
        {
            double? h = p.Cell(r, 0, "head", "Pump curve"), q = p.Cell(r, 1, "flow", "Pump curve");
            if (h is null || q is null) continue;
            curve.Add((h.Value, q.Value));
        }
        if (curve.Count > 0)
        {
            if (curve.Count < 2 || curve.Any(x => x.H < 0 || x.Q < 0) || curve.Zip(curve.Skip(1)).Any(z => z.Second.H <= z.First.H || z.Second.Q > z.First.Q))
                msgs.Add(CalcMessage.Error("E-LP-005", "The pump curve needs two or more points with head rising and flow not rising, all zero or more."));
        }
        else if (pumpFlow is null) msgs.Add(CalcMessage.Error("E-LP-005", "Give the grinder pump curve under [Pump curve] (Head (ft), Flow (gpm)), or a constant pump flow (pump flow = … gpm) and shutoff head."));
        else curve = [(0, pumpFlow.Value), (shutoff ?? 185, pumpFlow.Value), ((shutoff ?? 185) + 1e-6, 0)];

        // Reaches.
        var reaches = new List<Reach>();
        foreach (var r in p.Rows("Reaches"))
        {
            string name = r.Length > 0 && r[0].Length > 0 ? r[0] : $"Reach {reaches.Count + 1}";
            string? down = r.Length > 1 && r[1].Trim().Length > 0 && !r[1].Trim().Equals("outlet", StringComparison.OrdinalIgnoreCase) ? r[1].Trim() : null;
            double? l = p.Cell(r, 2, "length", name), up = p.Cell(r, 3, "up elev", name), dn = p.Cell(r, 4, "down elev", name), lots = p.Cell(r, 5, "lots", name);
            double? pe = p.Cell(r, 6, "pump elev", name), size = p.Cell(r, 7, "size", name), id = p.Cell(r, 8, "ID", name);
            if (l is not > 0 || up is null || dn is null) { msgs.Add(CalcMessage.Error("E-LP-004", $"{name}: give a length above zero and both elevations.")); continue; }
            if (lots is < 0 || (lots is { } lt && lt != Math.Floor(lt))) { msgs.Add(CalcMessage.Error("E-LP-004", $"{name}: lots must be a whole number, zero or more.")); continue; }
            if (size is <= 0 || id is <= 0) { msgs.Add(CalcMessage.Error("E-LP-004", $"{name}: size and ID must be above zero.")); continue; }
            if (size is { } sz && id is null && !Pipes.Any(x => Math.Abs(x.Nominal - sz) < 1e-9)) { msgs.Add(CalcMessage.Error("E-LP-004", $"{name}: {sz:G3} in. is not a listed size ({string.Join(", ", Pipes.Select(x => x.Nominal.ToString("G3")))}); give its ID too.")); continue; }
            reaches.Add(new Reach { Name = name, Down = down, L = l.Value, ElUp = up.Value, ElDn = dn.Value, Lots = (int)(lots ?? 0), PumpEl = pe, Size = size, GivenId = id });
        }
        if (reaches.Count == 0 && !msgs.Any(m => m.Code == "E-LP-004")) msgs.Add(CalcMessage.Error("E-LP-004", "Give the pressure main under [Reaches]: Reach, Downstream, Length (ft), Up elev (ft), Down elev (ft), Lots, Pump elev (ft), Size (in)."));
        var byName = new Dictionary<string, Reach>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reaches)
            if (!byName.TryAdd(r.Name, r)) msgs.Add(CalcMessage.Error("E-LP-004", $"Reach {r.Name} is listed twice."));
        foreach (var r in reaches)
        {
            if (r.Down is null) continue;
            if (!byName.TryGetValue(r.Down, out var d)) { msgs.Add(CalcMessage.Error("E-LP-004", $"{r.Name}: downstream reach {r.Down} is not listed.")); continue; }
            r.DownReach = d; d.Up.Add(r);
        }
        var outlets = reaches.Where(r => r.Down is null).ToList();
        if (reaches.Count > 0 && outlets.Count != 1) msgs.Add(CalcMessage.Error("E-LP-004", $"The main must have exactly one reach at the discharge (blank Downstream); {outlets.Count} found."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        // Order upstream → downstream; a loop leaves reaches unordered.
        var order = new List<Reach>();
        var pending = reaches.ToDictionary(r => r, r => r.Up.Count);
        var ready = new Queue<Reach>(reaches.Where(r => r.Up.Count == 0));
        while (ready.Count > 0)
        {
            var r = ready.Dequeue(); order.Add(r);
            if (r.DownReach is { } d && --pending[d] == 0) ready.Enqueue(d);
        }
        if (order.Count != reaches.Count) return new(title, [], [], [CalcMessage.Error("E-LP-004", "The reaches form a loop; a low-pressure main must be a branched (tree) system.")]);
        if (reaches.Sum(r => r.Lots) == 0) return new(title, [], [], [CalcMessage.Error("E-LP-004", "No lots are connected; give the grinder pump units on each reach under Lots.")]);

        double unitGpd = persons * gpcd;
        foreach (var r in order) r.N = r.Lots + r.Up.Sum(u => u.N);
        var outlet = outlets[0];
        double servIdIn = servId ?? Pipes.FirstOrDefault(x => Math.Abs(x.Nominal - servSize) < 1e-9).Id;
        if (servIdIn <= 0) servIdIn = servSize;

        // Per-pump flow for the probability method: the curve flow at the mean lot TDH (iterated with the hydraulics).
        double qPump = CurveFlow(curve, 0);
        for (int pass = 0; pass < 8; pass++)
        {
            foreach (var r in order)
            {
                r.Q = r.N == 0 ? 0 : prob ? MaxSimultaneous(r.N) * qPump : a * r.N + b;
                r.Qavg = r.N * unitGpd / 1440;
                // Size: given, or the largest listed size that keeps the minimum velocity (least friction), never smaller than upstream.
                double upMin = r.Up.Count == 0 ? 0 : r.Up.Max(u => u.IdIn);
                if (r.GivenId is { } gi) { r.IdIn = gi; r.D = r.Size ?? gi; r.Rating = double.NaN; r.Spec = "given ID"; }
                else if (r.Size is { } gs) { var pp = Pipes.First(x => Math.Abs(x.Nominal - gs) < 1e-9); (r.D, r.IdIn, r.Rating, r.Spec) = (pp.Nominal, pp.Id, pp.Rating, pp.Spec); }
                else
                {
                    var cand = Pipes.Where(x => x.Id >= minMain - 1e-9 && x.Id >= upMin - 1e-9).ToList();
                    if (cand.Count == 0) cand = [Pipes[^1]];
                    var pick = cand.LastOrDefault(x => Velocity(r.Q, x.Id) >= vMin - 1e-9);
                    if (pick.Nominal == 0) pick = cand[0];
                    (r.D, r.IdIn, r.Rating, r.Spec) = (pick.Nominal, pick.Id, pick.Rating, pick.Spec);
                }
                r.V = Velocity(r.Q, r.IdIn);
                r.Hf = Friction(r.Q, r.L, r.IdIn, c) * (1 + minor);
            }
            // HGL from the discharge back up every branch; a main never runs below its own pipe (no siphon credit).
            foreach (var r in Enumerable.Reverse(order))
            {
                double downHgl = r.DownReach is { } d ? d.HglUp : dischargeEl!.Value + dischargePsi / PsiPerFt;
                r.HglDn = Math.Max(downHgl, r.ElDn);
                r.HglUp = Math.Max(r.HglDn + r.Hf, r.ElUp);
            }
            double sumQ = 0; int nLots = 0;
            foreach (var r in order.Where(r => r.Lots > 0))
            {
                double pe = r.PumpEl ?? r.ElUp - pumpBelow;
                double tdh = r.HglUp - pe;
                for (int k = 0; k < 6; k++)
                {
                    double qq = CurveFlow(curve, tdh);
                    tdh = r.HglUp - pe + Friction(qq, servL, servIdIn, c) * (1 + minor);
                }
                r.Tdh = tdh; r.PumpQ = CurveFlow(curve, tdh);
                sumQ += r.PumpQ * r.Lots; nLots += r.Lots;
            }
            double next = nLots > 0 ? sumQ / nLots : qPump;
            if (!prob || Math.Abs(next - qPump) < 1e-4) break;
            qPump = next;
        }

        // Lots: static head, pressures, minimum pump elevation, services.
        double curveMaxH = curve[^1].Q <= 0 ? curve[^1].H : curve.Max(x => x.H);
        double shutH = shutoff ?? curveMaxH;
        double maxPsiFt = maxPsi / PsiPerFt;
        // At shutoff (flow stopped downstream) the highest pump can lift the whole main to its elevation + shutoff head.
        double shutHgl = order.Where(r => r.Lots > 0).Max(r => r.PumpEl ?? r.ElUp - pumpBelow) + shutH;
        foreach (var r in order)
        {
            double pe = r.PumpEl ?? r.ElUp - pumpBelow;
            double highest = dischargeEl!.Value;
            for (var x = r; x is not null; x = x.DownReach) highest = Math.Max(highest, Math.Max(x.ElUp, x.ElDn));
            r.Static = highest - pe;
            double servLoss = Friction(r.PumpQ, servL, servIdIn, c) * (1 + minor);
            r.MinPumpEl = r.HglUp + servLoss - maxPsiFt;
            r.VServ = Velocity(r.PumpQ, servIdIn);
            r.Pmax = Math.Max(r.HglUp - r.ElUp, r.HglDn - r.ElDn) * PsiPerFt;
            r.Pshut = (shutHgl - Math.Min(r.ElUp, r.ElDn)) * PsiPerFt;
            double volGal = Math.PI * Math.Pow(r.IdIn / 12, 2) / 4 * r.L * 7.4805;
            r.Detention = r.Qavg > 0 ? volGal / r.Qavg / 60 : double.PositiveInfinity;
        }
        foreach (var r in Enumerable.Reverse(order)) r.DetToOutlet = r.Detention + (r.DownReach?.DetToOutlet ?? 0);
        // High points: a node above the next node downstream and not below any node upstream.
        foreach (var r in order) r.Summit = r.ElUp > r.ElDn + 1e-9 && r.Up.All(u => u.ElUp <= r.ElUp + 1e-9) && r.Up.Count > 0;

        // Checks.
        foreach (var r in order)
        {
            if (r.N > 0 && r.V < vMin - 1e-9)
                msgs.Add(CalcMessage.Warning("W-LP-001", $"{r.Name}: {r.V:F2} ft/s at the {r.Q:F1} gpm design flow is below {vMin:G3} ft/s (IDCM §3.14.1 4a scouring velocity){(r.GivenId is null && r.Size is null ? " even in the smallest size allowed" : "")}; use a smaller main or add a flushing connection."));
            if (r.IdIn < 1.25 - 1e-9) msgs.Add(CalcMessage.Warning("W-LP-006", $"{r.Name}: {r.IdIn:F3} in. ID is below the 1¼ in. minimum (IDCM §3.14.1 4a)."));
            if (r.Up.Any(u => u.IdIn > r.IdIn + 1e-9)) msgs.Add(CalcMessage.Warning("W-LP-007", $"{r.Name}: the main gets smaller downstream ({r.IdIn:F3} in. below a {r.Up.Max(u => u.IdIn):F3} in. reach upstream)."));
            if (r.Pmax > maxPsi + 1e-9) msgs.Add(CalcMessage.Warning("W-LP-003", $"{r.Name}: operating pressure {r.Pmax:F1} psig exceeds {maxPsi:G3} psig (IDCM §3.14.1 4c: 40 to 50 psig for any appreciable period); enlarge the main downstream or lower the high points."));
            if (double.IsFinite(r.Rating) && r.Pshut > r.Rating + 1e-9) msgs.Add(CalcMessage.Warning("W-LP-004", $"{r.Name}: at pump shutoff the pressure can reach {r.Pshut:F0} psi, above the {r.Rating:G3} psi rating of {r.Spec}."));
            if (r.Lots == 0) continue;
            if (r.Tdh > curveMaxH - 1e-9 || r.PumpQ <= 0) msgs.Add(CalcMessage.Warning("W-LP-002", $"{r.Name}: TDH {r.Tdh:F1} ft is beyond the pump curve; the lowest unit on this reach cannot pump. Raise it above {r.MinPumpEl:F2} ft or enlarge the main."));
            else if ((r.PumpEl ?? r.ElUp - pumpBelow) < r.MinPumpEl - 1e-9)
                msgs.Add(CalcMessage.Warning("W-LP-002", $"{r.Name}: the lowest unit (pump at {r.PumpEl ?? r.ElUp - pumpBelow:F2} ft) works against {(r.Tdh) * PsiPerFt:F1} psig, above {maxPsi:G3} psig; set it no lower than {r.MinPumpEl:F2} ft."));
            if (r.VServ < 3 - 1e-9 || r.VServ > 10 + 1e-9)
                msgs.Add(CalcMessage.Warning("W-LP-008", $"{r.Name}: service line velocity {r.VServ:F2} ft/s at {r.PumpQ:F1} gpm is outside 3–10 ft/s (IDCM §3.15.8 item 4); {(r.VServ < 3 ? "use a pump that delivers more at this head or a smaller service ID" : "use a larger service")}."));
        }
        double q50 = CurveFlow(curve, maxPsiFt);
        if (q50 < minPumpQ - 1e-9) msgs.Add(CalcMessage.Warning("W-LP-005", $"The pump delivers {q50:F1} gpm at {maxPsi:G3} psig ({maxPsiFt:F1} ft); IDCM §3.14.1 4c requires at least {minPumpQ:G3} gpm if heads rise temporarily to 50 psig."));
        double qIn = unitGpd / 1440;
        double qRun = order.Where(r => r.Lots > 0).Min(r => r.PumpQ);
        double fill = pdv / qIn, run = qRun > qIn ? pdv / (qRun - qIn) : double.PositiveInfinity, cycle = fill + run;
        if (cycle > 180 + 1e-9) msgs.Add(CalcMessage.Warning("W-LP-009", $"Pump cycle {cycle / 60:F1} h at {unitGpd:F0} gpd per unit exceeds 3 h (IDCM §3.15.7 item 6); reduce the pump down volume below {180 * qIn * (qRun - qIn) / qRun:F1} gal."));
        if (storage is { } st && st < 50 - 1e-9) msgs.Add(CalcMessage.Warning("W-LP-010", $"Net storage {st:G4} gal per unit is below the 50 gal minimum (IDCM §3.14.1 4d)."));
        if (overflow is { } ov && ov < 500 - 1e-9) msgs.Add(CalcMessage.Warning("W-LP-010", $"Emergency overflow tank {ov:G4} gal is below the 500 gal minimum (IDCM §3.14.1 4m)."));
        double detMax = order.Max(r => r.DetToOutlet);
        if (detMax * 60 > detLimit + 1e-9)
            msgs.Add(CalcMessage.Warning("W-LP-011", $"Detention in the main reaches {detMax:F1} h at average flow (over {detLimit:G3} min): septic wastewater reaches the discharge; protect the discharge manhole and the sewer below it from H2S (lining or coating) and consider odor control."));
        if (storage is null) msgs.Add(CalcMessage.Info("I-LP-004", "Net storage per unit not given; IDCM §3.14.1 4d requires at least 50 gal."));
        msgs.Add(CalcMessage.Info("I-LP-001", "IDCM §3.14.1: Council authorization first; SDDENR Recommended Design Criteria Ch. III §R governs, as supplemented; a duplex packaged unit per lot from one maker for the system, with dual check valves, alarms and an inside control panel; unit hatch 1 ft below the lowest served floor; accessible backwater valve; 6 ft of cover over mains and services; record the design parameters for each lot."));
        msgs.Add(CalcMessage.Info("I-LP-002", "IDCM §3.14.1 4i and §3.15.8: each service gets a full-diameter quarter-turn plug valve (or resilient-seated gate valve) and curb box marked \"S\" in the right-of-way 1 to 7 ft from the property line; services PVC ASTM D2241 PC 200, 1¼ in. minimum."));
        msgs.Add(CalcMessage.Info("I-LP-003", $"Design flow: {(prob ? "probability method, maximum pumps running at once × the mean pump flow at the lots' TDH" : $"rational method Q = {a:G3}·N + {b:G3} gpm (EPA 625/1-91/024)")}. HGL from the discharge up; a reach never runs below its own pipe, so past a high point the line may run part full and gets no siphon credit."));

        // Appurtenances along the main.
        var app = new List<IReadOnlyList<object?>>();
        foreach (var r in order)
        {
            if (r.Up.Count == 0) app.Add([r.Name, "upstream end", "Flushing connection / cleanout at the end of the branch" + (r.ElUp > r.ElDn ? ", with an air release valve (high end)" : "")]);
            int extra = (int)Math.Ceiling(r.L / cleanout - 1e-9) - 1;
            if (extra > 0) app.Add([r.Name, $"every {r.L / (extra + 1):F0} ft", $"{extra} in-line cleanout connection{(extra > 1 ? "s" : "")} ({cleanout:G3} ft maximum, IDCM §3.14.1 4b)"]);
            if (r.Summit) app.Add([r.Name, "upstream end", $"Air release valve at the high point {r.ElUp:F2} ft"]);
            if (r.Up.Count > 1) app.Add([r.Name, "upstream end", $"Junction of {string.Join(", ", r.Up.Select(u => u.Name))}: isolation valve on each branch"]);
        }
        app.Add([outlet.Name, "discharge", $"Discharge into the gravity manhole at {dischargeEl:F2} ft with a cleanout connection; protect the manhole from H2S"]);

        var rows = order.Select(r => (IReadOnlyList<object?>)[r.Name, r.Down ?? "discharge", r.L, r.Lots, r.N, R(r.Q, 1), r.D, R(r.IdIn, 3), R(r.V, 2), R(r.Hf, 2),
            R(r.HglUp, 2), R(r.HglDn, 2), R(r.Pmax, 1), r.V >= vMin - 1e-9 && r.Pmax <= maxPsi + 1e-9 ? "OK" : "CHECK"]).ToList();
        var lotRows = order.Where(r => r.Lots > 0).Select(r => (IReadOnlyList<object?>)[r.Name, r.Lots, R(r.PumpEl ?? r.ElUp - pumpBelow, 2), R(r.Static, 1), R(r.Tdh, 1),
            R(r.Tdh * PsiPerFt, 1), R(r.PumpQ, 1), R(r.VServ, 2), R(r.MinPumpEl, 2)]).ToList();
        var pipes = order.Select(r => (IReadOnlyList<object?>)[r.Name, r.Spec, double.IsFinite(r.Rating) ? r.Rating : "—", R(r.Pshut, 0), R(r.Qavg, 2), R(r.Detention * 60, 0), R(r.DetToOutlet, 2)]).ToList();
        var flowRows = new List<IReadOnlyList<object?>>();
        foreach (int n in new[] { 1, 2, 5, 10, 20, 30, 50, 80, 100, 150, 200, 300 }.Where(n => n <= Math.Max(10, outlet.N * 2)))
            flowRows.Add([n, R(a * n + b, 1), MaxSimultaneous(n), R(MaxSimultaneous(n) * qPump, 1)]);

        var tables = new List<ToolTable>
        {
            new("Pressure main", ["Reach", "To", "Length (ft)", "Lots", "Units upstream", "Design Q (gpm)", "Size (in)", "ID (in)", "V (ft/s)", "Friction + minor (ft)", "HGL up (ft)", "HGL down (ft)", "Max pressure (psig)", "Status"], rows,
                [$"Hazen-Williams C = {c:G3}, minor losses {minor * 100:G3} % of friction. Design flow {(prob ? $"= pumps running at once × {qPump:F1} gpm" : $"= {a:G3}·N + {b:G3} gpm")}; sizes keep {vMin:G3} ft/s."]),
            new("Lots on each reach (lowest unit)", ["Reach", "Lots", "Pump elev (ft)", "Max static head (ft)", "TDH (ft)", "Discharge pressure (psig)", "Pump flow (gpm)", "Service V (ft/s)", "Lowest pump elevation (ft)"], lotRows,
                [$"Service {servL:G4} ft of {servIdIn:F3} in. ID. Lowest pump elevation = HGL at the connection + service loss − {maxPsi:G3} psig ({maxPsiFt:F1} ft), IDCM §3.14.1 items 2 and 4e. Units higher on the reach see less head."]),
            new("Pipe rating and detention", ["Reach", "Pipe", "Rating (psi)", "Pressure at pump shutoff (psi)", "Average flow (gpm)", "Detention in reach (min)", "Detention to discharge (h)"], pipes,
                [$"Shutoff pressure = highest pump + shutoff head {shutH:G4} ft ({shutHgl:F1} ft) − lowest pipe elevation of the reach. Average flow {unitGpd:F0} gpd per unit ({persons:G3} persons × {gpcd:G3} gpcd)."]),
            new("Cleanouts, valves and air release", ["Reach", "Where", "Item"], app),
            new("Design flow by number of units", ["Units", "Rational Q = A·N + B (gpm)", "Pumps at once", "Probability Q (gpm)"], flowRows),
        };

        // Profile along the longest path to the discharge.
        var start = order.Where(r => r.Up.Count == 0).OrderByDescending(r => { double s = 0; for (var x = r; x is not null; x = x.DownReach) s += x.L; return s; }).First();
        var pipePts = new List<(double, double)>(); var hglPts = new List<(double, double)>();
        double sta = 0;
        for (var x = start; x is not null; x = x.DownReach)
        {
            pipePts.Add((sta, x.ElUp)); hglPts.Add((sta, R(x.HglUp, 2)));
            sta += x.L;
            pipePts.Add((sta, x.ElDn)); hglPts.Add((sta, R(x.HglDn, 2)));
        }
        var chart = new ToolChart($"Pressure main profile from {start.Name} to the discharge", "Distance (ft)", "Elevation (ft)",
            [new ChartSeries("Main", pipePts), new ChartSeries("HGL at design flow", hglPts, Dashed: true)], [new ChartLine("Discharge", dischargeEl!.Value)]);

        var worst = order.Where(r => r.Lots > 0).OrderByDescending(r => r.Tdh).First();
        var summary = new List<string>
        {
            $"{outlet.N} grinder pump units on {order.Count} reaches ({order.Sum(r => r.L):N0} ft of main). Design flow at the discharge {outlet.Q:F1} gpm ({(prob ? "probability" : "rational")} method); average {outlet.Qavg:F1} gpm.",
            $"Mains {string.Join(", ", order.Select(r => r.D).Distinct().OrderBy(d => d).Select(d => d.ToString("G3") + " in."))}; lowest velocity {order.Where(r => r.N > 0).Min(r => r.V):F2} ft/s against {vMin:G3} ft/s — {(order.Where(r => r.N > 0).All(r => r.V >= vMin - 1e-9) ? "OK" : "LOW")}.",
            $"Highest TDH {worst.Tdh:F1} ft ({worst.Tdh * PsiPerFt:F1} psig) at the lowest unit on {worst.Name}; pumps deliver {worst.PumpQ:F1} gpm there and {q50:F1} gpm at {maxPsi:G3} psig (need {minPumpQ:G3}) — {(q50 >= minPumpQ - 1e-9 && order.All(r => r.Lots == 0 || r.Tdh * PsiPerFt <= maxPsi + 1e-9) ? "OK" : "CHECK")}.",
            $"Pump cycle {cycle:F0} min at average flow ({pdv:G3} gal pump down) against 180 min; storage {(storage is { } s2 ? $"{s2:G4} gal = {s2 / qIn / 60:F1} h of average flow per unit" : "not given")}; detention in the main up to {detMax:F1} h.",
        };
        return new ToolResult(title, summary, tables, msgs) { Charts = [chart] };
    }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
