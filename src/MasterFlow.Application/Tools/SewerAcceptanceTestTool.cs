using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Acceptance tests for new gravity sanitary sewers, as Ten States Standards (2014) §33.85, §33.93–33.95 and §34.7
/// call for them (adopted by Rapid City IDCM §3.3.2; the IDCM itself sets no test criteria): low-pressure air test
/// times by ASTM F1417 (Uni-Bell UNI-B-6 form, several diameters in one section), manhole vacuum test times by ASTM
/// C1244 Table 1, go/no-go mandrel diameters for flexible pipe at the allowed deflection, and the allowed exfiltration
/// or infiltration of 100 gal per inch of diameter per mile per day. Field readings, when given, are judged pass/fail.
/// </summary>
public sealed class SewerAcceptanceTestTool : IDesignTool
{
    public string Id => "sewer-acceptance-tests";
    public string Name => "Sewer acceptance tests";
    public string Description => "Acceptance test criteria for new gravity sewers (Ten States Standards §33.85, §33.93–33.95, §34.7): low-pressure air test times by ASTM F1417 with groundwater back-pressure and mixed diameters in one section; manhole vacuum test times by ASTM C1244 Table 1; go/no-go mandrel diameters for PVC and other flexible pipe at the allowed deflection (5 %); allowed exfiltration or infiltration (100 gpd per inch-mile) for the test period and the drop it allows in a riser. Field readings are checked pass or fail.";
    public bool UsesNetwork => false;

    private const double PsiPerFtWater = 0.433, GalPerFt3 = 7.48052;

    /// <summary>
    /// F1417 shortest time (s) for the pressure to drop <paramref name="dropPsi"/> psi in a section of pipes
    /// (diameter in., length ft): T = 4.08·ΣV / (q·min(ΣA, Amax)) × drop, the general form of T = 0.085·D·K/q with
    /// K = 0.000419·D·L ≥ 1 (V ft³, A internal surface ft², q ft³/min/ft², Amax = 625 ft²).
    /// </summary>
    public static double AirTestSeconds(IEnumerable<(double DIn, double LFt)> pipes, double q = 0.0015, double maxArea = 625, double dropPsi = 1.0)
    {
        double v = 0, a = 0;
        foreach (var (d, l) in pipes) { double dFt = d / 12; v += Math.PI / 4 * dFt * dFt * l; a += Math.PI * dFt * l; }
        if (!(a > 0)) return 0;
        return 4.08 * v / (q * Math.Min(a, maxArea)) * dropPsi;
    }

    /// <summary>Length (ft) of a single diameter at which the F1417 minimum time stops governing (K = 1).</summary>
    public static double AirMinTimeLength(double dIn, double maxArea = 625) => maxArea / (Math.PI * dIn / 12);

    /// <summary>ASTM C1244 Table 1 depths (ft) and minimum times (s) for the vacuum to fall from 10 to 9 in. Hg, by manhole diameter (in.).</summary>
    public static readonly double[] VacuumDepths = [8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30];
    public static readonly IReadOnlyDictionary<int, (double[] Times, double PerTwoFt)> VacuumTable = new Dictionary<int, (double[], double)>
    {
        [48] = ([20, 25, 30, 35, 40, 45, 50, 55, 59, 64, 69, 74], 5.0),
        [60] = ([26, 33, 39, 46, 52, 59, 65, 72, 78, 85, 91, 98], 6.5),
        [72] = ([33, 41, 49, 57, 65, 73, 81, 89, 97, 105, 113, 121], 8.0),
    };

    /// <summary>C1244 time (s) for one tabulated diameter at a depth (ft): the next deeper row; past 30 ft, the per-2-ft increment for each 2 ft or part.</summary>
    public static double VacuumSeconds(int diameter, double depth)
    {
        var (times, inc) = VacuumTable[diameter];
        if (depth > 30 + 1e-9) return times[^1] + inc * Math.Ceiling((depth - 30) / 2 - 1e-9);
        for (int i = 0; i < VacuumDepths.Length; i++) if (depth <= VacuumDepths[i] + 1e-9) return times[i];
        return times[^1];
    }

    /// <summary>C1244 time (s) at any diameter: tabulated column, linear between columns, linear beyond them (flagged by the caller).</summary>
    public static double VacuumSeconds(double diameter, double depth)
    {
        int[] cols = [48, 60, 72];
        foreach (int c in cols) if (Math.Abs(diameter - c) < 1e-6) return VacuumSeconds(c, depth);
        int lo = diameter < 60 ? 48 : 60, hi = lo == 48 ? 60 : 72;
        double tl = VacuumSeconds(lo, depth), th = VacuumSeconds(hi, depth);
        return Math.Max(0, tl + (th - tl) * (diameter - lo) / (hi - lo));
    }

    /// <summary>ASTM D3034 PVC sewer pipe: nominal (in.) → average OD (in.), OD tolerance (in.).</summary>
    public static readonly IReadOnlyDictionary<int, (double Od, double Tol)> D3034 = new Dictionary<int, (double, double)>
    {
        [4] = (4.215, 0.009), [6] = (6.275, 0.011), [8] = (8.400, 0.012), [10] = (10.500, 0.015), [12] = (12.500, 0.018), [15] = (15.300, 0.023),
    };

    /// <summary>Base inside diameter (in.) from the average OD, its tolerance and the minimum wall: average ID = OD − 2·1.06·t, less √(A² + (0.12·t)²).</summary>
    public static double BaseId(double od, double odTol, double tMin)
    {
        double avgId = od - 2 * 1.06 * tMin;
        return avgId - Math.Sqrt(odTol * odTol + Math.Pow(0.12 * tMin, 2));
    }

    /// <summary>Allowed leakage (gal/day) for a pipe: rate (gal per inch of diameter per mile per day) × D × L/5280.</summary>
    public static double AllowedLeakageGpd(double dIn, double lFt, double rate = 100) => rate * dIn * lFt / 5280;

    public string SampleInput(DesignToolContext context) => """
        # Sewer acceptance tests (Ten States Standards §33.85, §33.93-33.95, §34.7). U.S. units: in., ft, psi, s.
        # Fill only the sections you need. Measured values are optional; when given they are checked pass or fail.
        air test pressure = 3.5     # psig above any groundwater back-pressure (ASTM F1417)
        air pressure drop = 1.0     # psi timed: 1.0 or 0.5 (0.5 halves the times)
        allowed deflection = 5      # %, Ten States §33.85
        leakage allowance = 100     # gal per inch of diameter per mile per day, Ten States §33.94

        # Low-pressure air test. Rows with the same section name are tested together (main plus service lines).
        # Groundwater = height of groundwater above the pipe invert during the test.
        [Air test]
        Section	Diameter (in)	Length (ft)	Groundwater (ft)	Measured (s)
        MH1-MH2	8	350	0	560
        MH2-MH3	8	400	2.5
        MH2-MH3	6	240
        MH3-MH4	12	380	0	1320

        # Manhole vacuum test: 10 in. Hg, timed to 9 in. Hg (ASTM C1244). An optional 5th column, Required (s), overrides the table.
        [Vacuum test]
        Manhole	Diameter (in)	Depth (ft)	Measured (s)
        MH1	48	9.5	31
        MH2	48	13.2	41
        MH3	60	17.0

        # Deflection (mandrel) test, at least 30 days after final backfill.
        # Pipe: SDR35 or SDR26 (ASTM D3034, 4-15 in.), or give the OD and minimum wall, or the base ID.
        [Deflection]
        Section	Pipe	Nominal (in)	OD (in)	Min wall (in)	Base ID (in)
        MH1-MH2	SDR35	8
        MH3-MH4	SDR26	12
        MH4-MH5	PS46 F679	18	18.701	0.499

        # Hydrostatic exfiltration (or infiltration) test, Ten States §33.94: at least 2 ft of head.
        # Head = water above the pipe crown at the upper end (or groundwater above the crown for infiltration).
        [Exfiltration]
        Section	Diameter (in)	Length (ft)	Duration (h)	Head (ft)	Riser diameter (in)	Measured loss (gal)
        MH4-MH5	18	360	2	3.0	48	8
        """;

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Sewer acceptance tests";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-AT-001", "The acceptance test tool works in U.S. units (in., ft, psi); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        double p0 = p.Number("air test pressure", 3.5), drop = p.Number("air pressure drop", 1.0), q = p.Number("air loss rate", 0.0015);
        double aMax = p.Number("air max area", 625), pMax = p.Number("max test pressure", 9.0);
        double vac = p.Number("vacuum", 10), vacDrop = p.Number("vacuum drop", 1);
        double defl = p.Number("allowed deflection", 5), rate = p.Number("leakage allowance", 100), minHead = p.Number("minimum head", 2);
        if (!(p0 > 0) || !(drop > 0) || drop >= p0 || !(q > 0) || !(aMax > 0) || !(pMax > 0))
            msgs.Add(CalcMessage.Error("E-AT-002", "Air test pressure, pressure drop, loss rate and areas must be above zero, and the drop less than the test pressure."));
        if (!(defl > 0 && defl < 25) || !(rate > 0) || minHead < 0 || !(vac > 0) || !(vacDrop > 0))
            msgs.Add(CalcMessage.Error("E-AT-002", "Allowed deflection must be between 0 and 25 %, the leakage allowance and vacuum above zero, and the minimum head zero or more."));

        var air = new List<(string Sec, double D, double L, double Gw, double? Meas)>();
        foreach (var r in p.Rows("Air test"))
        {
            string sec = Label(r, "Air section", air.Count);
            double? d = p.Cell(r, 1, "diameter", sec), l = p.Cell(r, 2, "length", sec), gw = p.Cell(r, 3, "groundwater", sec), m = p.Cell(r, 4, "measured time", sec);
            if (d is not > 0 || l is not > 0 || gw is < 0 || m is < 0) { msgs.Add(CalcMessage.Error("E-AT-003", $"Air test {sec}: diameter and length must be above zero, groundwater and measured time zero or more.")); continue; }
            air.Add((sec, d.Value, l.Value, gw ?? 0, m));
        }
        var vacRows = new List<(string Mh, double D, double H, double? Req, double? Meas)>();
        foreach (var r in p.Rows("Vacuum test"))
        {
            string mh = Label(r, "Manhole", vacRows.Count);
            double? d = p.Cell(r, 1, "diameter", mh), h = p.Cell(r, 2, "depth", mh), m = p.Cell(r, 3, "measured time", mh), req = p.Cell(r, 4, "required time", mh);
            if (d is not > 0 || h is not > 0 || m is < 0 || req is <= 0) { msgs.Add(CalcMessage.Error("E-AT-003", $"Vacuum test {mh}: diameter and depth must be above zero, measured time zero or more.")); continue; }
            vacRows.Add((mh, d.Value, h.Value, req, m));
        }
        var deflRows = new List<(string Sec, string Pipe, double Nom, double? Od, double? T, double? Base)>();
        foreach (var r in p.Rows("Deflection"))
        {
            string sec = Label(r, "Section", deflRows.Count);
            string pipe = r.Length > 1 ? r[1].Trim() : "";
            double? nom = p.Cell(r, 2, "nominal diameter", sec), od = p.Cell(r, 3, "OD", sec), t = p.Cell(r, 4, "minimum wall", sec), b = p.Cell(r, 5, "base ID", sec);
            if (nom is not > 0 || od is <= 0 || t is <= 0 || b is <= 0) { msgs.Add(CalcMessage.Error("E-AT-003", $"Deflection {sec}: nominal diameter, OD, wall and base ID must be above zero.")); continue; }
            deflRows.Add((sec, pipe, nom.Value, od, t, b));
        }
        var exf = new List<(string Sec, double D, double L, double Hrs, double? Head, double? Riser, double? Meas)>();
        foreach (var r in p.Rows("Exfiltration"))
        {
            string sec = Label(r, "Section", exf.Count);
            double? d = p.Cell(r, 1, "diameter", sec), l = p.Cell(r, 2, "length", sec), h = p.Cell(r, 3, "duration", sec), hd = p.Cell(r, 4, "head", sec), rs = p.Cell(r, 5, "riser diameter", sec), m = p.Cell(r, 6, "measured loss", sec);
            if (d is not > 0 || l is not > 0 || h is <= 0 || hd is < 0 || rs is <= 0 || m is < 0) { msgs.Add(CalcMessage.Error("E-AT-003", $"Exfiltration {sec}: diameter, length, duration and riser must be above zero; head and loss zero or more.")); continue; }
            exf.Add((sec, d.Value, l.Value, h ?? 24, hd, rs, m));
        }
        if (air.Count + vacRows.Count + deflRows.Count + exf.Count == 0 && !msgs.Any(m => m.Severity == MessageSeverity.Error))
            msgs.Add(CalcMessage.Error("E-AT-004", "Give at least one of [Air test], [Vacuum test], [Deflection] or [Exfiltration]."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        var summary = new List<string>();
        var tables = new List<ToolTable>();
        int fails = 0;

        // ---- Low-pressure air test (ASTM F1417) ----
        if (air.Count > 0)
        {
            var rows = new List<IReadOnlyList<object?>>();
            foreach (var g in air.GroupBy(a => a.Sec, StringComparer.OrdinalIgnoreCase))
            {
                var pipes = g.Select(a => (a.D, a.L)).ToList();
                double t = AirTestSeconds(pipes, q, aMax, drop);
                double gw = g.Max(a => a.Gw);
                double pTest = p0 + PsiPerFtWater * gw;
                double area = pipes.Sum(x => Math.PI * x.D / 12 * x.L), len = pipes.Sum(x => x.L);
                double? meas = g.Select(a => a.Meas).FirstOrDefault(m => m is not null);
                string result = meas is { } mt ? (mt + 1e-9 >= t ? "PASS" : "FAIL") : "";
                if (result == "FAIL") { fails++; msgs.Add(CalcMessage.Warning("W-AT-001", $"Air test {g.Key}: the pressure fell {drop:G3} psi in {Clock(meas!.Value)}, faster than the {Clock(t)} allowed (ASTM F1417); the section fails. Find the leak, repair and retest.")); }
                if (pTest > pMax + 1e-9)
                    msgs.Add(CalcMessage.Warning("W-AT-002", $"Air test {g.Key}: {gw:G3} ft of groundwater raises the test pressure to {pTest:F1} psig, above {pMax:G3} psig; use a hydrostatic infiltration test instead (Ten States §33.93 asks that groundwater be considered)."));
                string desc = string.Join(" + ", g.Select(a => $"{a.D:G3} in. × {a.L:G4} ft"));
                rows.Add([g.Key, desc, R(len, 0), R(area, 0), R(pTest, 2), R(pTest - drop, 2), R(t, 0), Clock(t), meas is { } m2 ? R(m2, 0) : null, result]);
            }
            int n = rows.Count;
            summary.Add($"Air test (ASTM F1417): {n} section(s); hold {p0:G3} psig (plus 0.433 psi per ft of groundwater) and time a {drop:G3} psi drop against the times listed.");
            var refRows = new List<IReadOnlyList<object?>>();
            foreach (double d in new double[] { 4, 6, 8, 10, 12, 15, 18, 21, 24, 27, 30, 36 })
            {
                double tMin = AirTestSeconds([(d, 1)], q, aMax, drop);
                double lMin = AirMinTimeLength(d, aMax);
                double perFt = AirTestSeconds([(d, 10 * lMin)], q, aMax, drop) / (10 * lMin);
                refRows.Add([d, Clock(tMin), R(lMin, 0), R(perFt, 3)]);
            }
            tables.Add(new ToolTable("Low-pressure air test (ASTM F1417)", ["Section", "Pipes", "Length (ft)", "Surface area (ft²)", "Start pressure (psig)", "End pressure (psig)", "Minimum time (s)", "Minimum time (min:s)", "Measured (s)", "Result"], rows,
                [$"T = 4.08·ΣV / ({q:G3} ft³/min/ft² × min(ΣA, {aMax:G3} ft²)) × {drop:G3} psi, the general form of F1417's T = 0.085·D·K/q with K = 0.000419·D·L, not less than 1 (D in., L ft).",
                 "Groundwater back-pressure: 0.433 psi per ft of groundwater above the invert is added to the start pressure. The section passes if the drop takes at least the minimum time.",
                 "F1417 is the Ten States §33.95 method for plastic, composite and ductile iron pipe; clay (ASTM C828) and concrete (C924, or C1103 joint testing at 27 in. and larger) follow their own standards."]));
            tables.Add(new ToolTable($"F1417 reference times for a {drop:G3} psi drop", ["Diameter (in)", "Minimum time (min:s)", "Length for minimum time (ft)", "Time for longer length (s/ft)"], refRows,
                ["Lines longer than the minimum-time length take (s/ft) × length."]));
        }

        // ---- Manhole vacuum test (ASTM C1244) ----
        if (vacRows.Count > 0)
        {
            var rows = new List<IReadOnlyList<object?>>();
            foreach (var v in vacRows)
            {
                double req = v.Req ?? VacuumSeconds(v.D, v.H);
                if (v.Req is null && (v.D < 48 - 1e-9 || v.D > 72 + 1e-9))
                    msgs.Add(CalcMessage.Warning("W-AT-003", $"Vacuum test {v.Mh}: the built-in ASTM C1244 table covers 48–72 in. manholes; the {v.D:G3} in. time ({req:F0} s) is extrapolated. Give the time from C1244 in a Required (s) column."));
                double depthRow = v.H > 30 ? 30 + 2 * Math.Ceiling((v.H - 30) / 2 - 1e-9) : VacuumDepths.First(x => v.H <= x + 1e-9);
                string result = v.Meas is { } m ? (m + 1e-9 >= req ? "PASS" : "FAIL") : "";
                if (result == "FAIL") { fails++; msgs.Add(CalcMessage.Warning("W-AT-004", $"Vacuum test {v.Mh}: the vacuum fell to {vac - vacDrop:G3} in. Hg in {v.Meas:F0} s, under the {req:F0} s required (ASTM C1244); repair and retest.")); }
                rows.Add([v.Mh, v.D, v.H, depthRow, R(req, 0), v.Meas is { } m2 ? R(m2, 0) : null, result]);
            }
            summary.Add($"Manhole vacuum test (ASTM C1244): {vacRows.Count} manhole(s); draw {vac:G3} in. Hg, close the valve and time the fall to {vac - vacDrop:G3} in. Hg.");
            tables.Add(new ToolTable("Manhole vacuum test (ASTM C1244)", ["Manhole", "Diameter (in)", "Depth (ft)", "Table depth (ft)", "Minimum time (s)", "Measured (s)", "Result"], rows,
                ["ASTM C1244 Table 1: depths between rows use the next deeper row; past 30 ft the table's increment is added for each 2 ft or part. Test before backfill where the specification allows; plug pipes and brace the plugs.",
                 "Diameters between 48, 60 and 72 in. are interpolated; outside that range the time is extrapolated (W-AT-003)."]));
        }

        // ---- Deflection (mandrel) ----
        if (deflRows.Count > 0)
        {
            var rows = new List<IReadOnlyList<object?>>();
            foreach (var x in deflRows)
            {
                double? baseId = x.Base; string how;
                if (baseId is not null) how = "given";
                else
                {
                    double? od = x.Od, t = x.T, tol = null;
                    string pipe = x.Pipe.ToUpperInvariant().Replace(" ", "");
                    int nomKey = (int)Math.Round(x.Nom);
                    double? sdr = pipe.Contains("SDR35") ? 35 : pipe.Contains("SDR26") ? 26 : null;
                    if (D3034.TryGetValue(nomKey, out var dd) && Math.Abs(x.Nom - nomKey) < 0.01)
                    {
                        od ??= dd.Od; tol = dd.Tol;
                        if (t is null && sdr is { } s) t = Math.Round(dd.Od / s, 3);
                    }
                    if (od is null || t is null)
                    {
                        msgs.Add(CalcMessage.Warning("W-AT-005", $"Deflection {x.Sec}: give the OD and minimum wall, or the base ID, for \"{x.Pipe}\" {x.Nom:G3} in. (the built-in sizes are ASTM D3034 SDR35 and SDR26, 4–15 in.)."));
                        rows.Add([x.Sec, x.Pipe, x.Nom, null, null, null, null, "missing"]); continue;
                    }
                    tol ??= 0.0015 * od.Value;
                    baseId = BaseId(od.Value, tol.Value, t.Value);
                    how = $"OD {od:F3} − 2·1.06·{t:F3}, less tolerance";
                }
                double mandrel = (1 - defl / 100) * baseId.Value;
                rows.Add([x.Sec, x.Pipe, x.Nom, R(baseId.Value, 3), R(mandrel, 3), R(mandrel, 2), R((1 - 0.075) * baseId.Value, 3), how]);
            }
            summary.Add($"Mandrel test: {deflRows.Count} section(s) at {defl:G3} % deflection; pull the go/no-go mandrel by hand at least 30 days after final backfill (Ten States §33.85).");
            tables.Add(new ToolTable($"Deflection (mandrel) test, {defl:G3} %", ["Section", "Pipe", "Nominal (in)", "Base ID (in)", $"Mandrel OD at {defl:G3} % (in)", "Mandrel OD, rounded (in)", "Mandrel at 7.5 % (in)", "Base ID from"], rows,
                [$"Mandrel OD = (1 − {defl:G3} %) × base ID. Base ID = average ID − √(A² + (0.12·t)²), average ID = OD − 2 × 1.06 × minimum wall (the ASTM D3034 / F679 basis); use the pipe maker's mandrel table where it differs.",
                 "Ten States §33.85: flexible pipe, at least 30 days after final backfill, no pipe over 5 % deflection, pulled without mechanical pulling devices. A rigid mandrel with an odd number of legs (9 or more) and a contact length at least the nominal diameter is common specification practice."]));
        }

        // ---- Exfiltration / infiltration ----
        if (exf.Count > 0)
        {
            var rows = new List<IReadOnlyList<object?>>();
            foreach (var e in exf)
            {
                double gpd = AllowedLeakageGpd(e.D, e.L, rate);
                double allowGal = gpd * e.Hrs / 24;
                double? dropIn = e.Riser is { } rd ? allowGal / GalPerFt3 / (Math.PI / 4 * Math.Pow(rd / 12, 2)) * 12 : null;
                if (e.Head is { } hd && hd < minHead - 1e-9)
                    msgs.Add(CalcMessage.Warning("W-AT-006", $"Exfiltration {e.Sec}: {hd:G3} ft of head is less than the {minHead:G3} ft minimum positive head (Ten States §33.94)."));
                string result = e.Meas is { } m ? (m <= allowGal + 1e-9 ? "PASS" : "FAIL") : "";
                if (result == "FAIL") { fails++; msgs.Add(CalcMessage.Warning("W-AT-007", $"Exfiltration {e.Sec}: {e.Meas:G4} gal lost in {e.Hrs:G3} h is more than the {allowGal:F1} gal allowed ({rate:G3} gpd/in-mi)." )); }
                rows.Add([e.Sec, e.D, e.L, R(gpd, 1), e.Hrs, R(allowGal, 1), dropIn is { } di ? R(di, 2) : null, e.Head, e.Meas, result]);
            }
            summary.Add($"Exfiltration/infiltration: {exf.Count} section(s) at {rate:G3} gal per inch-mile per day with at least {minHead:G3} ft of head (Ten States §33.94).");
            tables.Add(new ToolTable("Hydrostatic exfiltration or infiltration test", ["Section", "Diameter (in)", "Length (ft)", "Allowed (gal/day)", "Duration (h)", "Allowed in test (gal)", "Allowed drop in riser (in)", "Head (ft)", "Measured (gal)", "Result"], rows,
                [$"Allowed = {rate:G3} gal × D (in.) × L (mi) per day, prorated to the test duration (Ten States §33.94, any section of the system). The riser drop is the allowed volume over the riser (or manhole) area; manhole leakage is not separately allowed here."]));
        }

        if (fails > 0) summary.Add($"{fails} test(s) FAILED; see the messages.");
        else if (tables.Count > 0 && (air.Any(a => a.Meas is not null) || vacRows.Any(v => v.Meas is not null) || exf.Any(e => e.Meas is not null))) summary.Add("Every measured test passes.");
        msgs.Add(CalcMessage.Info("I-AT-001", "Rapid City IDCM §3.12 sets no acceptance test criteria; it adopts Ten States Standards (§3.3.2), which calls for leakage testing (§33.93: water or low-pressure air, considering groundwater), deflection testing of flexible pipe (§33.85) and manhole watertightness testing (§34.7). The City's standard specifications govern where they differ."));
        msgs.Add(CalcMessage.Info("I-AT-002", "ASTM C1244 Table 1 times are built in for 48, 60 and 72 in. manholes; check them against the edition your specification cites, or give the times in a Required (s) column."));
        return new ToolResult(title, summary, tables, msgs);
    }

    private static string Label(string[] r, string what, int i) => r.Length > 0 && r[0].Length > 0 ? r[0] : $"{what} {i + 1}";

    /// <summary>Seconds as min:s, rounded up to the next second.</summary>
    public static string Clock(double s) { int t = (int)Math.Ceiling(s - 1e-6); return $"{t / 60}:{t % 60:00}"; }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
