using System.Globalization;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Water main and sewer separation and crossing checker (D-800..D-804). Every water main is checked against every
/// sanitary sewer, force main and (optionally) storm sewer: 10 ft horizontal edge to edge where they run side by side,
/// 18 in. vertical outside to outside where they cross with the water main preferably above (Ten States Standards for
/// Wastewater Facilities §38.31–38.33 and Recommended Standards for Water Works §8.8, adopted by Rapid City IDCM
/// §3.9.12 and §3.12.13 through SDDENR), no water pipe in contact with a sewer manhole, and the IDCM §3.15.1 water and
/// sewer service separation. Each failure comes with the fixes that would cure it, worked out for that spot: how far
/// to raise or lower which pipe, whether the water main still meets the IDCM §3.9.10 bury limits afterwards, the
/// re-graded sewer slope, and the IDCM §3.12.13 low-strength concrete encasement (or Ten States §38.33 pressure pipe)
/// length when no move works. Sewers come from the project's sanitary sewer design and its pipe networks (Civil 3D
/// LandXML), or are entered as polylines with the water mains.
/// </summary>
public sealed class WaterSewerSeparationTool : IDesignTool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public string Id => "water-sewer-separation";
    public string Name => "Water main and sewer separation and crossings";
    public string Description => "Checks water mains against sanitary sewers, force mains and storm sewers by Ten States Standards (§38.3; Water Works §8.8) as Rapid City IDCM §3.9.12 and §3.12.13 adopt them: 10 ft horizontal, 18 in. vertical at crossings with the water main above, no water pipe touching a sewer manhole, and the IDCM §3.15.1 service line separation. Sewers come from the project's sanitary design and Civil 3D (LandXML) pipe networks or are entered as polylines. Every failure gets worked fixes: raise or lower which pipe by how much (with the IDCM water main bury check and the re-graded sewer slope), the Ten States separate-trench allowance, or the encasement length.";
    public bool UsesNetwork => true;

    public enum Kind { Water, Sanitary, ForceMain, Storm }

    /// <summary>Ductile iron (AWWA C151) and PVC C900 outside diameters by nominal size (in.); they share ODs.</summary>
    public static readonly IReadOnlyDictionary<double, double> WaterOd = new Dictionary<double, double>
    {
        [3] = 3.96, [4] = 4.80, [6] = 6.90, [8] = 9.05, [10] = 11.10, [12] = 13.20, [14] = 15.30, [16] = 17.40, [18] = 19.50,
        [20] = 21.60, [24] = 25.80, [30] = 32.00, [36] = 38.30, [42] = 44.50, [48] = 50.80,
    };

    /// <summary>PVC gravity sewer outside diameters by nominal size (in.): ASTM D3034 (4–15 in.) and F679 (18–27 in.).</summary>
    public static readonly IReadOnlyDictionary<double, double> SewerOd = new Dictionary<double, double>
    {
        [4] = 4.215, [6] = 6.275, [8] = 8.40, [10] = 10.50, [12] = 12.50, [15] = 15.30, [18] = 18.701, [21] = 22.047, [24] = 24.803, [27] = 28.073,
    };

    /// <summary>Outside diameter (in.) of a pipe of nominal size <paramref name="d"/> in.: the tables above, RCP wall B for storm and large sewers.</summary>
    public static double OutsideDiameter(Kind kind, double d)
    {
        bool Near(IReadOnlyDictionary<double, double> t, out double od)
        {
            foreach (var (k, v) in t) if (Math.Abs(k - d) < 0.26) { od = v; return true; }
            od = 0; return false;
        }
        switch (kind)
        {
            case Kind.Water or Kind.ForceMain:
                return Near(WaterOd, out var w) ? w : d * 1.06 + 0.5;
            case Kind.Sanitary:
                if (Near(SewerOd, out var s)) return s;
                break;
        }
        return d + 2 * (d / 12 + 1);   // RCP ASTM C76 wall B
    }

    /// <summary>IDCM §3.9.10 minimum bury (ft, finished grade to top of pipe) for a water main of nominal size <paramref name="d"/> in.; the maximum is 15 ft.</summary>
    public static double MinBury(double d) => d <= 12 + 1e-9 ? 6.0 : d < 20 - 1e-9 ? 5.5 : 5.0;
    public const double MaxBury = 15.0;

    public string SampleInput(DesignToolContext context) => """
        # Water main and sewer separation (Ten States Standards §38.3 / Water Works §8.8, adopted by Rapid City IDCM §3.9.12
        # and §3.12.13). U.S. units: ft, in. Distances are edge to edge (outside of pipe).
        horizontal separation = 10     # ft, water main to sewer where they do not cross
        vertical separation = 18       # in., outside of water main to outside of sewer at a crossing
        manhole separation = 10        # ft, water main to sewer manhole wall (a water pipe may never touch one)
        water pipe length = 20         # ft, the full length of water pipe centered on each crossing (PVC C900 20 ft, ductile iron 18 ft)
        encasement each side = 10      # ft each side of the crossing, measured perpendicular to the water main (Ten States §38.33)
        manhole OD = 5                 # ft, sanitary manhole outside (48 in. inside plus walls)
        include sanitary design = yes  # the project's sanitary sewer design (its manholes need Northing/Easting)
        include networks = yes         # the project's pipe networks (e.g. Civil 3D LandXML), typed by name or under [Networks]
        include storm = yes            # water mains against storm sewers too (Water Works §8.8.2)

        # Lines: one vertex per row; consecutive rows with the same Name form a line. Type: water, sanitary, force main or
        # storm. Size is the nominal diameter (in.); OD is looked up (ductile iron / C900 for water and force mains, PVC
        # D3034/F679 for sanitary, RCP for storm) unless given. Elev is the invert unless Ref says top or center.
        # Ground (finished grade) is optional; without it the water main bury is estimated from the sewer manhole rims.
        [Lines]
        Name	Type	Size (in.)	Northing	Easting	Elev	Ref	Ground
        WM-1	water	8	1000.00	1000.00	3404.30	top	3410.80
        WM-1	water	8	1000.00	1600.00	3402.90	top	3409.20
        WM-2	water	8	1060.00	1180.00	3403.90	top	3410.40
        WM-2	water	8	1060.00	1420.00	3402.40	top	3408.80
        SS-A	sanitary	8	1300.00	1100.00	3401.80	invert	3410.20
        SS-A	sanitary	8	1052.00	1150.00	3400.90	invert	3410.10
        SS-A	sanitary	8	1052.00	1450.00	3399.70	invert	3408.70
        SS-A	sanitary	8	700.00	1450.00	3398.30	invert	3407.90
        FM-1	force main	6	900.00	1250.00	3405.60	invert	3411.00
        FM-1	force main	6	1200.00	1250.00	3405.20	invert	3410.60
        ST-1	storm	18	1150.00	1520.00	3402.10	invert	3409.40
        ST-1	storm	18	850.00	1520.00	3401.20	invert	3408.40

        # Water and sewer service lines (IDCM §3.15.1 item 3): separate trenches 10 ft apart; in rock only, an exception may
        # be asked for with the sewer service 18 in. below and 12 in. beside the water service, or the water service in a casing.
        [Services]
        Lot	Horizontal (ft)	Sewer below water (in.)	Rock	Water casing
        Lot 1	10	0	no	no
        Lot 2	4	24	yes	no
        Lot 3	3	6	no	no
        """;

    private sealed record Pt(double N, double E, double Z, double? Ground);   // Z = centerline
    private sealed record Line(string Name, Kind Kind, double SizeIn, double OdFt, List<Pt> Pts, string Source);
    private sealed record Hole(string Name, string Source, double N, double E, double OdFt);
    private sealed record Finding(string Kind, string Water, string Sewer, double N, double E, string Rule, double Actual, double Short, string Fix, string Reference);

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Water main and sewer separation";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-WS-001", "The separation checker works in U.S. units (ft, in.) as Ten States Standards and the Rapid City IDCM are written; switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        double hReq = p.Number("horizontal separation", 10), vReqIn = p.Number("vertical separation", 18), mhReq = p.Number("manhole separation", hReq);
        double pipeLen = p.Number("water pipe length", 20), encEach = p.Number("encasement each side", 10), mhOd = p.Number("manhole OD", 5);
        bool useDesign = p.Flag("include sanitary design", true), useNets = p.Flag("include networks", true), useStorm = p.Flag("include storm", true);
        if (!(hReq >= 0) || !(vReqIn >= 0) || !(mhReq >= 0) || !(pipeLen > 0) || !(encEach >= 0) || !(mhOd > 0))
            msgs.Add(CalcMessage.Error("E-WS-002", "Separations and the encasement length must be zero or more; the water pipe length and manhole OD above zero."));
        double vReq = vReqIn / 12;

        var lines = new List<Line>();
        var holes = new List<Hole>();
        var sources = new List<string>();

        // ---- the project's sanitary sewer design
        var coords = new Dictionary<string, (double N, double E)>(StringComparer.OrdinalIgnoreCase);
        var mh = p.Header("Manholes").Select(h => h.Trim().ToLowerInvariant()).ToList();
        int mN = mh.FindIndex(h => h == "n" || h.StartsWith("north")), mE = mh.FindIndex(h => h == "e" || h.StartsWith("east"));
        foreach (var r in p.Rows("Manholes"))
        {
            if (r.Length == 0 || r[0].Length == 0) continue;
            if (p.Cell(r, mN < 0 ? 1 : mN, "Northing", r[0]) is { } n && p.Cell(r, mE < 0 ? 2 : mE, "Easting", r[0]) is { } e) coords[r[0]] = (n, e);
        }
        var designNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (useDesign && SanitaryFlowDesign.FromProject(context) is { } fp)
        {
            if (fp.Design is not { } sd)
                msgs.Add(CalcMessage.Warning("W-WS-001", "The project's sanitary sewer design has errors and was left out; fix it in the Sanitary sewer network design tool, or enter the sewers under [Lines]."));
            else
            {
                int skipped = 0;
                (double N, double E)? Xy(string name) => coords.TryGetValue(name, out var c) ? c : sd.Manhole(name) is { Northing: { } n, Easting: { } e } ? (n, e) : null;
                double? Rim(string name) => sd.Manhole(name)?.Rim;
                foreach (var x in sd.Pipes)
                {
                    if (Xy(x.From) is not { } a || Xy(x.To) is not { } b) { skipped++; continue; }
                    double odIn = OutsideDiameter(Kind.Sanitary, x.DiameterIn), half = x.DiameterIn / 24;
                    lines.Add(new($"{x.Name} ({x.From}–{x.To})", Kind.Sanitary, x.DiameterIn, odIn / 12, [new(a.N, a.E, x.UpInvert + half, Rim(x.From)), new(b.N, b.E, x.DownInvert + half, Rim(x.To))], "sanitary design"));
                }
                foreach (var m in sd.Manholes)
                    if (Xy(m.Name) is { } c) holes.Add(new(m.Name, "sanitary design", c.N, c.E, mhOd));
                if (skipped > 0) msgs.Add(CalcMessage.Warning("W-WS-002", $"{skipped} sanitary sewer(s) of the project design left out: their manholes have no Northing/Easting. Give them under [Manholes] (Name, Northing, Easting)."));
                sources.Add($"sanitary design ({sd.Pipes.Count - skipped} sewers)");
                if (context.Network is { } sel && sd.Pipes.All(x => sel.Pipes.Any(q => q.Name == x.Name))) designNets.Add(sel.Name);
            }
        }

        // ---- the project's pipe networks (Civil 3D LandXML imports and storm networks)
        var typed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in p.Rows("Networks")) if (r.Length >= 2 && r[0].Length > 0) typed[r[0]] = r[1].Trim().ToLowerInvariant();
        if (useNets)
        {
            var nets = context.Networks.Select(n => n.Network).ToList();
            if (nets.Count == 0 && context.Network is not null) nets.Add(context.Network);
            foreach (var net in nets.DistinctBy(n => n.Name))
            {
                string t = typed.TryGetValue(net.Name, out var tt) ? tt : Guess(net.Name);
                Kind? kind = ParseKind(t);
                if (kind is null) continue;   // "skip"
                if (kind == Kind.Sanitary && designNets.Contains(net.Name)) continue;   // already in from the sanitary design
                if (kind == Kind.Storm && !useStorm) continue;
                int skipped = 0, used = 0;
                foreach (var pipe in net.Pipes)
                {
                    var a = net.Structures.FirstOrDefault(s => s.Name == pipe.From); var b = net.Structures.FirstOrDefault(s => s.Name == pipe.To);
                    if (a?.Northing is not { } an || a.Easting is not { } ae || b?.Northing is not { } bn || b.Easting is not { } be) { skipped++; continue; }
                    double size = Math.Max(pipe.Rise, pipe.Span) * 12, rise = pipe.Rise;
                    double odIn = OutsideDiameter(kind.Value, size);
                    lines.Add(new($"{net.Name} {pipe.Name}", kind.Value, size, odIn / 12, [new(an, ae, pipe.UpstreamInvert + rise / 2, a.RimElevation), new(bn, be, pipe.DownstreamInvert + rise / 2, b.RimElevation)], net.Name));
                    used++;
                }
                if (kind is Kind.Sanitary or Kind.Storm)
                    foreach (var s in net.Structures.Where(s => s.Northing is not null && s.Easting is not null))
                        holes.Add(new($"{net.Name} {s.Name}", net.Name, s.Northing!.Value, s.Easting!.Value, kind == Kind.Sanitary ? mhOd : 4));
                if (skipped > 0) msgs.Add(CalcMessage.Warning("W-WS-002", $"{net.Name}: {skipped} pipe(s) left out because their structures have no Northing/Easting."));
                if (used > 0) sources.Add($"{net.Name} ({KindName(kind.Value)}, {used} pipes)");
            }
        }

        // ---- entered lines
        var lh = p.Header("Lines").Select(h => h.Trim().ToLowerInvariant()).ToList();
        int L(params string[] n) => lh.FindIndex(h => n.Any(x => h == x)) is var i && i >= 0 ? i : lh.FindIndex(h => n.Any(x => x.Length > 2 && h.StartsWith(x, StringComparison.Ordinal)));
        int cName = L("name"), cType = L("type"), cSize = L("size", "diameter"), cOd = L("od"), cN = L("northing", "n"), cE = L("easting", "e"), cZ = L("elev", "z", "elevation"), cRef = L("ref"), cG = L("ground", "grade");
        var lrows = p.Rows("Lines");
        if (lrows.Count > 0 && (cName < 0 || cType < 0 || cN < 0 || cE < 0 || cZ < 0))
            return ToolResult.Failed(title, CalcMessage.Error("E-WS-003", "[Lines] needs a header row: Name, Type, Size (in.), Northing, Easting, Elev, Ref, Ground."));
        Line? cur = null; int row = 0;
        foreach (var r in lrows)
        {
            row++;
            string G(int k) => k >= 0 && k < r.Length ? r[k].Trim() : "";
            double? Num(int k, string what, bool need)
            {
                if (G(k).Length == 0) { if (need) msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: give the {what}.")); return null; }
                if (ToolInput.TryNumber(G(k), out var v)) return v;
                msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: {what} \"{G(k)}\" is not a number.")); return null;
            }
            string name = G(cName);
            if (name.Length == 0) { msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: every row needs a Name.")); continue; }
            Kind? kind = ParseKind(G(cType).ToLowerInvariant());
            if (kind is null) { msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: type \"{G(cType)}\" is not water, sanitary, force main or storm.")); continue; }
            double? size = Num(cSize, "Size (nominal diameter, in.)", cOd < 0 || G(cOd).Length == 0), od = Num(cOd, "OD", false);
            double? n = Num(cN, "Northing", true), e = Num(cE, "Easting", true), z = Num(cZ, "Elev", true), g = Num(cG, "Ground", false);
            if (size is <= 0 || od is <= 0) { msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: Size and OD must be above zero.")); continue; }
            if (n is null || e is null || z is null || (size is null && od is null)) continue;
            double nominal = size ?? od!.Value, odFt = (od ?? OutsideDiameter(kind.Value, nominal)) / 12;
            if (odFt * 12 < nominal - 1e-9) { msgs.Add(CalcMessage.Error("E-WS-004", $"[Lines] row {row}: the OD is smaller than the nominal size.")); continue; }
            string rf = G(cRef).ToLowerInvariant();
            double center = rf.StartsWith('c') ? z.Value : rf.StartsWith('t') ? z.Value - odFt / 2 : z.Value + nominal / 24;
            if (cur is null || cur.Name != name || cur.Kind != kind)
            {
                if (lines.Any(l => l.Name == name && l.Source == "entered")) msgs.Add(CalcMessage.Warning("W-WS-003", $"[Lines] {name}: its rows are not together; the later rows start a second line."));
                cur = new(name, kind.Value, nominal, odFt, [], "entered"); lines.Add(cur);
            }
            cur.Pts.Add(new(n.Value, e.Value, center, g));
        }
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);
        foreach (var l in lines.Where(l => l.Pts.Count < 2).ToList()) { msgs.Add(CalcMessage.Warning("W-WS-003", $"{l.Name} has one vertex; a line needs two or more.")); lines.Remove(l); }
        if (!useStorm) lines.RemoveAll(l => l.Kind == Kind.Storm);
        if (lines.Any(l => l.Source == "entered")) sources.Add($"entered lines ({lines.Count(l => l.Source == "entered")})");

        var water = lines.Where(l => l.Kind == Kind.Water).ToList();
        var sewers = lines.Where(l => l.Kind != Kind.Water).ToList();
        var services = CheckServices(p, msgs);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);
        if (water.Count == 0 && services.Count == 0)
            return ToolResult.Failed(title, CalcMessage.Error("E-WS-005", "No water mains to check: enter them under [Lines] with Type water, or type a project network as water under [Networks]."));
        if (water.Count > 0 && sewers.Count == 0)
            msgs.Add(CalcMessage.Warning("W-WS-004", "No sewers to check against: design the sanitary sewers (with manhole coordinates), import a sewer network, or enter sewers under [Lines]."));

        // ---- crossings and side-by-side runs
        var findings = new List<Finding>();
        var crossRows = new List<IReadOnlyList<object?>>();
        var crossPts = new List<(Line W, Line S, double N, double E)>();
        int crossings = 0, crossingsOk = 0;
        foreach (var w in water)
            foreach (var s in sewers)
                for (int i = 0; i + 1 < w.Pts.Count; i++)
                    for (int j = 0; j + 1 < s.Pts.Count; j++)
                    {
                        var (a0, a1, b0, b1) = (w.Pts[i], w.Pts[i + 1], s.Pts[j], s.Pts[j + 1]);
                        if (Cross(a0, a1, b0, b1) is not { } x) continue;
                        crossings++;
                        double n = a0.N + (a1.N - a0.N) * x.T, e = a0.E + (a1.E - a0.E) * x.T;
                        if (crossPts.Any(c => c.W == w && c.S == s && Math.Abs(c.N - n) < 0.01 && Math.Abs(c.E - e) < 0.01)) { crossings--; continue; }   // at a shared vertex
                        crossPts.Add((w, s, n, e));
                        double zw = a0.Z + (a1.Z - a0.Z) * x.T, zs = b0.Z + (b1.Z - b0.Z) * x.U;
                        double wTop = zw + w.OdFt / 2, wBot = zw - w.OdFt / 2, sTop = zs + s.OdFt / 2, sBot = zs - s.OdFt / 2;
                        bool above = zw >= zs;
                        double clear = above ? wBot - sTop : sBot - wTop;
                        double ang = Angle(a0, a1, b0, b1), sin = Math.Max(Math.Sin(ang * Math.PI / 180), 0.05);
                        double? ground = GroundAt(a0, a1, x.T) ?? GroundAt(b0, b1, x.U);
                        double jointEdge = pipeLen / 2 * Math.Sin(ang * Math.PI / 180) - s.OdFt / 2;
                        double encLen = 2 * encEach / sin + w.OdFt / sin;
                        string status; string fix = "";
                        string refText = s.Kind == Kind.ForceMain ? "Ten States §38.32 (force mains as for sewers); IDCM §3.12.13" : s.Kind == Kind.Storm ? "Ten States Water Works §8.8.3; IDCM §3.9.12" : "Ten States §38.32; IDCM §3.12.13";
                        if (clear >= vReq - 1e-9)
                        {
                            status = above ? "OK" : "OK, water below (above preferred)";
                            crossingsOk++;
                            if (!above && s.Kind != Kind.Storm)
                                findings.Add(new("WATER BELOW", w.Name, s.Name, n, e, "water main preferably above the sewer", clear, 0,
                                    $"meets {vReqIn:0} in. with the water main below; give the sewer structural support over the water main, or raise {w.Name} {sTop + vReq - wBot:0.00} ft to cross above{BuryNote(w, ground, wTop + (sTop + vReq - wBot))}", refText));
                        }
                        else
                        {
                            double need = vReq - clear;
                            status = clear < 0 ? "CLASH" : above ? "SHORT" : "SHORT, water below";
                            var options = new List<string>();
                            if (above)
                            {
                                options.Add($"raise {w.Name} {need:0.00} ft{BuryNote(w, ground, wTop + need)}");
                                options.Add(LowerSewer(s, j, x.U, need));
                            }
                            else
                            {
                                options.Add($"lower {w.Name} {need:0.00} ft{BuryNote(w, ground, wTop - need)}");
                                double over = sTop + vReq - wBot;
                                options.Add($"or take {w.Name} over the sewer: raise it {over:0.00} ft{BuryNote(w, ground, wTop + over)}");
                            }
                            options.Add($"or, where neither works, encase one main in low-strength concrete (IDCM §3.12.13) {encLen:0} ft along {s.Name} ({encEach:0.#} ft each side measured perpendicular to the water main, Ten States §38.33), or build the sewer of water main pipe pressure tested for watertightness (§38.33)");
                            fix = string.Join("; ", options);
                            findings.Add(new(clear < 0 ? "CLASH" : above ? "VERTICAL" : "VERTICAL, WATER BELOW", w.Name, s.Name, n, e, $"{vReqIn:0} in. ({vReq:0.00} ft) outside to outside", clear, need, fix, refText));
                        }
                        crossRows.Add([crossings, w.Name, s.Name, KindName(s.Kind), R(n, 2), R(e, 2), R(ang, 0), R(wBot, 2), R(wTop, 2), R(sTop, 2), R(sBot, 2), R(clear, 2), status,
                            ground is { } gg ? R(gg - wTop, 2) : null, R(jointEdge, 1)]);
                        if (ang < 45 - 1e-9)
                            msgs.Add(CalcMessage.Info("I-WS-003", $"{w.Name} crosses {s.Name} at {ang:0}°: at that skew the joints of a {pipeLen:0.#} ft length centered on the crossing are only {Math.Max(0, jointEdge):0.0} ft from the sewer; cross closer to a right angle where you can (IDCM §3.12.3 asks utilities to cross water mains at right angles)."));
                    }

        // Side by side: least plan distance between lines that do not cross there, worst spot per pair of lines.
        foreach (var w in water)
            foreach (var s in sewers)
            {
                Finding? worst = null; double run = 0;
                double reach = hReq + w.OdFt / 2 + s.OdFt / 2;
                for (int i = 0; i + 1 < w.Pts.Count; i++)
                    for (int j = 0; j + 1 < s.Pts.Count; j++)
                    {
                        var (a0, a1, b0, b1) = (w.Pts[i], w.Pts[i + 1], s.Pts[j], s.Pts[j + 1]);
                        if (Cross(a0, a1, b0, b1) is not null) continue;
                        var near = crossPts.Where(c => c.W == w && c.S == s).Select(c => (c.N, c.E)).ToList();
                        // Closest spot outside the reach of a crossing of the same two lines (there the pipes must come close and the crossing check governs).
                        if (Closest(a0, a1, b0, b1, near, reach) is not { } cl) continue;
                        var (dist, tA, tB) = cl;
                        double edge = dist - w.OdFt / 2 - s.OdFt / 2;
                        if (edge >= hReq - 1e-9) continue;
                        double n = a0.N + (a1.N - a0.N) * tA, e = a0.E + (a1.E - a0.E) * tA;
                        run += RunWithin(a0, a1, b0, b1, reach, near, reach);
                        if (worst is not null && edge >= worst.Actual) continue;
                        double zw = a0.Z + (a1.Z - a0.Z) * tA, zs = b0.Z + (b1.Z - b0.Z) * tB;
                        double wBot = zw - w.OdFt / 2, wTop = zw + w.OdFt / 2, sTop = zs + s.OdFt / 2;
                        double? ground = GroundAt(a0, a1, tA) ?? GroundAt(b0, b1, tB);
                        double vert = wBot - sTop;
                        string fix = $"move the lines {hReq - edge:0.00} ft further apart";
                        if (s.Kind == Kind.ForceMain)
                            fix += $"; a force main needs the full {hReq:0.#} ft (the separate-trench allowance is for gravity sewers); otherwise build it of water main pipe pressure tested (Ten States §38.33)";
                        else
                        {
                            fix += vert >= vReq - 1e-9
                                ? $"; or, with the approving authority's OK, keep {w.Name} in a separate trench or on an undisturbed earth shelf: its bottom is already {vert:0.00} ft above the sewer top (needs {vReq:0.00} ft, Ten States §38.31)"
                                : $"; or, with the approving authority's OK, a separate trench or undisturbed shelf with the water main bottom {vReq:0.00} ft above the sewer top: raise {w.Name} {vReq - vert:0.00} ft{BuryNote(w, ground, wTop + vReq - vert)} (Ten States §38.31)";
                            fix += "; otherwise build the sewer of water main pipe pressure tested for watertightness over the close run (Ten States §38.33)";
                        }
                        worst = new("HORIZONTAL", w.Name, s.Name, n, e, $"{hReq:0.#} ft apart", edge, hReq - edge, fix,
                            s.Kind == Kind.Storm ? "Ten States Water Works §8.8.2; IDCM §3.9.12" : "Ten States §38.31, §38.33; IDCM §3.12.13");
                    }
                if (worst is not null) findings.Add(worst with { Fix = worst.Fix + (run > 0 ? $"; close for about {run:0} ft" : "") });
            }

        // Manholes: no water pipe may pass through or touch a sewer manhole; the manhole is kept the sewer's distance away.
        foreach (var h in holes)
            foreach (var w in water)
            {
                double best = double.MaxValue; double bn = 0, be = 0;
                for (int i = 0; i + 1 < w.Pts.Count; i++)
                {
                    var (d, t) = PointToSeg(h.N, h.E, w.Pts[i], w.Pts[i + 1]);
                    double edge = d - h.OdFt / 2 - w.OdFt / 2;
                    if (edge < best) { best = edge; bn = w.Pts[i].N + (w.Pts[i + 1].N - w.Pts[i].N) * t; be = w.Pts[i].E + (w.Pts[i + 1].E - w.Pts[i].E) * t; }
                }
                if (best >= mhReq - 1e-9) continue;
                bool storm = sewers.Any(s => s.Source == h.Source && s.Kind == Kind.Storm);
                if (best < 0)
                    findings.Add(new("THROUGH MANHOLE", w.Name, h.Name, bn, be, "no contact with a manhole", best, mhReq - best, $"reroute {w.Name} around {h.Name}, {mhReq:0.#} ft clear of the wall ({mhReq - best:0.00} ft over)", "Ten States Water Works §8.8 (sewer manholes)"));
                else if (!storm)
                    findings.Add(new("MANHOLE", w.Name, h.Name, bn, be, $"{mhReq:0.#} ft from the manhole wall", best, mhReq - best, $"move {w.Name} {mhReq - best:0.00} ft away from {h.Name}, or make the manhole and its connections watertight and get the approving authority's OK", "Ten States §38.31 (manhole as part of the sewer)"));
            }

        // ---- report
        var order = new[] { "CLASH", "THROUGH MANHOLE", "VERTICAL", "VERTICAL, WATER BELOW", "HORIZONTAL", "MANHOLE", "WATER BELOW" };
        var sorted = findings.OrderBy(f => Array.IndexOf(order, f.Kind)).ThenByDescending(f => f.Short).ToList();
        var fRows = sorted.Select((f, i) => (IReadOnlyList<object?>)[i + 1, f.Kind, f.Water, f.Sewer, R(f.N, 2), R(f.E, 2), f.Rule, R(f.Actual, 2), f.Short > 0 ? R(f.Short, 2) : null, f.Fix, f.Reference]).ToList();
        int failures = findings.Count(f => f.Kind != "WATER BELOW");
        var tables = new List<ToolTable>
        {
            new("Separation findings", ["No.", "Kind", "Water main", "Sewer", "Northing", "Easting", "Rule", "Actual (ft)", "Short by (ft)", "Fixes", "Reference"], fRows,
                fRows.Count == 0 ? ["Every crossing and side-by-side run meets the separation rules."] : ["Distances are outside of pipe to outside of pipe. Fixes are listed in the order to try them; the bury limits are IDCM §3.9.10 (finished grade to top of pipe)."]),
            new("Crossings", ["No.", "Water main", "Sewer", "Type", "Northing", "Easting", "Angle (°)", "Water bottom", "Water top", "Sewer top", "Sewer bottom", "Clearance (ft)", "Status", "Water bury (ft)", $"Joint to sewer (ft)"],
                crossRows, [$"Center one full {pipeLen:0.#} ft length of water pipe on every crossing so both joints are as far from the sewer as they can be (Ten States §38.32); \"Joint to sewer\" is the plan distance from each joint to the outside of the sewer at that angle. Water bury is to finished grade where given, otherwise to the sewer manhole rims interpolated."]),
        };
        if (services.Count > 0)
            tables.Add(new("Service lines (IDCM §3.15.1)", ["Lot", "Horizontal (ft)", "Sewer below water (in.)", "Rock", "Water casing", "Status", "Fix"], services));
        tables.Add(new("Lines checked", ["Line", "Type", "Size (in.)", "OD (in.)", "Segments", "Length (ft)", "Findings", "From"],
            lines.Select(l => (IReadOnlyList<object?>)[l.Name, KindName(l.Kind), R(l.SizeIn, 1), R(l.OdFt * 12, 2), l.Pts.Count - 1,
                R(Enumerable.Range(0, l.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(l.Pts[k + 1].N - l.Pts[k].N, 2) + Math.Pow(l.Pts[k + 1].E - l.Pts[k].E, 2))), 1),
                findings.Count(f => f.Water == l.Name || f.Sewer == l.Name), l.Source]).ToList()));
        tables.Add(new("Separation criteria", ["Rule", "Value", "Source"],
        [
            ["Water main to gravity sewer or force main, horizontal", $"{hReq:0.#} ft edge to edge", "Ten States Standards for Wastewater Facilities (2014) §38.31; Recommended Standards for Water Works §8.8.2"],
            ["Deviation where 10 ft cannot be had (gravity sewers)", $"separate trench or undisturbed shelf, water bottom {vReqIn:0} in. above sewer top, with approval", "Ten States §38.31"],
            ["Crossing, vertical", $"{vReqIn:0} in. outside to outside, water main preferably above", "Ten States §38.32; Water Works §8.8.3"],
            ["Joints at a crossing", $"one full length ({pipeLen:0.#} ft) of water pipe centered on the sewer", "Ten States §38.32"],
            ["Where the separation cannot be met", "sewer built of water main pipe and pressure tested, or one main encased 10 ft each side measured perpendicular to the water main", "Ten States §38.33"],
            ["Rapid City: crossings that cannot meet Ten States", "one of the mains encased in low-strength concrete", "IDCM §3.12.13 item 2"],
            ["Sewer manholes", "no water pipe through or touching a manhole", "Water Works §8.8"],
            ["Water main bury, finished grade to top of pipe", "6.0 ft (≤ 12 in.), 5.5 ft (14–18 in.), 5.0 ft (≥ 20 in.); 15 ft maximum; no insulation in place of depth", "IDCM §3.9.10"],
            ["Water and sewer services", "separate trenches 10 ft apart; in rock, by exception, sewer 18 in. below and 12 in. beside, or water service cased", "IDCM §3.15.1 item 3"],
        ], ["IDCM §3.9.12 and §3.12.13 require the separation of SDDENR criteria and the City Standard Specifications; SDDENR adopts Ten States Standards (IDCM §3.3.2)."]));

        var summary = new List<string>
        {
            $"Checked {water.Count} water main(s) against {sewers.Count} sewer line(s) from {(sources.Count == 0 ? "nothing" : string.Join(", ", sources))}.",
            $"{crossings} crossing(s), {crossingsOk} meeting {vReqIn:0} in.; {findings.Count(f => f.Kind == "HORIZONTAL")} side-by-side run(s) closer than {hReq:0.#} ft; {findings.Count(f => f.Kind is "MANHOLE" or "THROUGH MANHOLE")} manhole(s) too close.",
            failures == 0 ? "No separation failures." : $"{failures} finding(s) need a fix: {string.Join(", ", order.Where(k => k != "WATER BELOW" && findings.Any(f => f.Kind == k)).Select(k => $"{findings.Count(f => f.Kind == k)} {k.ToLowerInvariant()}"))}.",
        };
        if (services.Count > 0) summary.Add($"Service lines: {services.Count(s => (string)s[5]! == "OK")} OK, {services.Count(s => ((string)s[5]!).StartsWith("EXCEPTION"))} by exception, {services.Count(s => (string)s[5]! == "FAILS")} failing.");
        int clashes = findings.Count(f => f.Kind is "CLASH" or "THROUGH MANHOLE");
        if (clashes > 0) msgs.Add(CalcMessage.Warning("W-WS-005", $"{clashes} physical conflict(s): pipes overlap or a water main passes through a manhole."));
        if (failures - clashes > 0) msgs.Add(CalcMessage.Warning("W-WS-006", $"{failures - clashes} separation shortfall(s); see the fixes in the findings table."));
        if (services.Any(s => (string)s[5]! == "FAILS")) msgs.Add(CalcMessage.Warning("W-WS-007", "One or more service lines do not meet IDCM §3.15.1 item 3."));
        msgs.Add(CalcMessage.Info("I-WS-001", "Separation rules from Ten States Standards (2014 wastewater §38.3; water works §8.8) as adopted through SDDENR by IDCM §3.9.12 and §3.12.13; the Ten States wording was taken from MasterFlow's notes, not checked against a printed copy. Confirm against the City Standard Specifications in force."));
        msgs.Add(CalcMessage.Info("I-WS-002", "Pipes are straight between vertices (manholes) at their centerline elevation; ODs are nominal ductile iron/C900 (water, force main), PVC D3034/F679 (sanitary) or RCP wall B (storm) unless entered. Bells, fittings and service taps are not modelled."));

        var series = lines.Select(l => new ChartSeries($"{l.Name} ({KindName(l.Kind)})", l.Pts.Select(q => (q.E, q.N)).ToList(), l.Kind != Kind.Water)).ToList();
        if (holes.Count > 0) series.Add(new ChartSeries("Manholes", holes.Select(h => (h.E, h.N)).ToList(), false, -1, true));
        if (findings.Count > 0) series.Add(new ChartSeries("Findings", findings.Select(f => (f.E, f.N)).ToList(), false, -1, true));
        return new ToolResult(title, summary, tables, msgs) { Charts = [new("Plan: water mains, sewers and findings", "Easting (ft)", "Northing (ft)", series)] };
    }

    private static string Guess(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.Contains("force") || n.Contains("fm")) return "force main";
        if (n.Contains("water") || n.StartsWith("wm") || n.Contains(" wm")) return "water";
        if (n.Contains("sanit") || n.Contains("sewer") && !n.Contains("storm") || n.StartsWith("ss") || n.StartsWith("san")) return "sanitary";
        return "storm";
    }

    private static Kind? ParseKind(string t) => t.Replace("-", " ").Trim() switch
    {
        "water" or "water main" or "w" or "wm" => Kind.Water,
        "sanitary" or "sewer" or "sanitary sewer" or "gravity" or "ss" => Kind.Sanitary,
        "force main" or "force" or "fm" or "forcemain" => Kind.ForceMain,
        "storm" or "storm sewer" or "st" or "sd" => Kind.Storm,
        _ => null,
    };

    private static string KindName(Kind k) => k switch { Kind.Water => "water", Kind.Sanitary => "sanitary", Kind.ForceMain => "force main", _ => "storm" };

    /// <summary>The water main bury after a move that puts its top at <paramref name="newTop"/>, against the IDCM §3.9.10 limits.</summary>
    private static string BuryNote(Line w, double? ground, double newTop)
    {
        double min = MinBury(w.SizeIn);
        if (ground is not { } g) return $" (check the {min:0.0} ft minimum and {MaxBury:0} ft maximum bury, IDCM §3.9.10)";
        double bury = g - newTop;
        if (bury < min - 1e-9) return $" — not possible: bury would be {bury:0.00} ft, under the {min:0.0} ft minimum (IDCM §3.9.10; insulation is not allowed instead)";
        if (bury > MaxBury + 1e-9) return $" — not possible: bury would be {bury:0.00} ft, over the {MaxBury:0} ft maximum (IDCM §3.9.10)";
        return $" (bury {bury:0.00} ft, within {min:0.0}–{MaxBury:0} ft)";
    }

    /// <summary>Lowering the sewer at the crossing by <paramref name="need"/> ft by dropping the downstream end of its segment.</summary>
    private static string LowerSewer(Line s, int j, double u, double need)
    {
        var (b0, b1) = (s.Pts[j], s.Pts[j + 1]);
        if (s.Kind == Kind.ForceMain) return $"or lower {s.Name} {need:0.00} ft through the crossing with a fitting each side";
        double len = Math.Sqrt(Math.Pow(b1.N - b0.N, 2) + Math.Pow(b1.E - b0.E, 2));
        if (len <= 0) return $"or lower {s.Name} {need:0.00} ft";
        double slope = (b0.Z - b1.Z) / len;
        if (u < 0.1) return $"or lower {s.Name} {need:0.00} ft: the crossing is next to its upstream manhole, so the sewers upstream drop too";
        double drop = need / u, newSlope = slope + drop / len;
        return $"or lower {s.Name} {need:0.00} ft at the crossing by dropping its downstream end {drop:0.00} ft (slope {slope * 100:0.00} % → {newSlope * 100:0.00} %; carry the drop through the sewers downstream)";
    }

    private static List<IReadOnlyList<object?>> CheckServices(ToolInput p, List<CalcMessage> msgs)
    {
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var r in p.Rows("Services"))
        {
            if (r.Length == 0 || r[0].Length == 0) continue;
            double? h = p.Cell(r, 1, "Horizontal", r[0]), v = p.Cell(r, 2, "Sewer below water", r[0]);
            bool rock = r.Length > 3 && r[3].Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            bool casing = r.Length > 4 && r[4].Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            if (h is null) { msgs.Add(CalcMessage.Error("E-WS-006", $"[Services] {r[0]}: give the horizontal distance between the water and sewer service trenches (ft).")); continue; }
            if (h < 0) { msgs.Add(CalcMessage.Error("E-WS-006", $"[Services] {r[0]}: the horizontal distance cannot be negative.")); continue; }
            string status, fix;
            if (h >= 10 - 1e-9) { status = "OK"; fix = ""; }
            else if (!rock) { status = "FAILS"; fix = $"separate trenches 10 ft apart (move {10 - h.Value:0.0} ft); the IDCM exception is only for trenches in rock"; }
            else if (casing) { status = "EXCEPTION (request)"; fix = "water service in a watertight casing; ask the City for the rock-trench exception in writing"; }
            else if ((v ?? 0) >= 18 - 1e-9 && h >= 1 - 1e-9) { status = "EXCEPTION (request)"; fix = "sewer service 18 in. below and 12 in. beside the water service; ask the City for the rock-trench exception in writing"; }
            else
            {
                status = "FAILS";
                var need = new List<string>();
                if ((v ?? 0) < 18 - 1e-9) need.Add($"lower the sewer service {(18 - (v ?? 0)) / 12:0.00} ft (to 18 in. below)");
                if (h < 1 - 1e-9) need.Add($"move it {1 - h.Value:0.00} ft aside (to 12 in.)");
                fix = $"in rock: {string.Join(" and ", need)}, or case the water service; otherwise separate trenches 10 ft apart";
            }
            rows.Add([r[0], h, v, rock ? "yes" : "no", casing ? "yes" : "no", status, fix]);
        }
        return rows;
    }

    // ---------------------------------------------------------------- geometry (plan N, E; Z centerline)

    private static (double T, double U)? Cross(Pt a0, Pt a1, Pt b0, Pt b1)
    {
        double dx1 = a1.E - a0.E, dy1 = a1.N - a0.N, dx2 = b1.E - b0.E, dy2 = b1.N - b0.N;
        double den = dx1 * dy2 - dy1 * dx2;
        if (Math.Abs(den) < 1e-12) return null;
        double t = ((b0.E - a0.E) * dy2 - (b0.N - a0.N) * dx2) / den, u = ((b0.E - a0.E) * dy1 - (b0.N - a0.N) * dx1) / den;
        return t is >= -1e-9 and <= 1 + 1e-9 && u is >= -1e-9 and <= 1 + 1e-9 ? (Math.Clamp(t, 0, 1), Math.Clamp(u, 0, 1)) : null;
    }

    /// <summary>Plan angle between two segments, 0–90°.</summary>
    private static double Angle(Pt a0, Pt a1, Pt b0, Pt b1)
    {
        double ta = Math.Atan2(a1.N - a0.N, a1.E - a0.E), tb = Math.Atan2(b1.N - b0.N, b1.E - b0.E);
        double d = Math.Abs(ta - tb) * 180 / Math.PI % 180;
        return d > 90 ? 180 - d : d;
    }

    private static double? GroundAt(Pt a, Pt b, double t) => a.Ground is { } ga && b.Ground is { } gb ? ga + (gb - ga) * t : t < 0.5 ? a.Ground ?? b.Ground : b.Ground ?? a.Ground;

    private static (double D, double T) PointToSeg(double n, double e, Pt a, Pt b)
    {
        double dx = b.E - a.E, dy = b.N - a.N, L2 = dx * dx + dy * dy;
        double t = L2 == 0 ? 0 : Math.Clamp(((e - a.E) * dx + (n - a.N) * dy) / L2, 0, 1);
        return (Math.Sqrt(Math.Pow(a.E + t * dx - e, 2) + Math.Pow(a.N + t * dy - n, 2)), t);
    }

    /// <summary>
    /// Least plan distance from segment a to segment b, sampled along a at about 1 ft and leaving out points within
    /// <paramref name="skip"/> of a crossing; null when every point is left out.
    /// </summary>
    private static (double D, double TA, double TB)? Closest(Pt a0, Pt a1, Pt b0, Pt b1, List<(double N, double E)> crossings, double skip)
    {
        double L = Math.Sqrt(Math.Pow(a1.N - a0.N, 2) + Math.Pow(a1.E - a0.E, 2));
        int n = Math.Clamp((int)Math.Ceiling(L), 10, 4000);
        (double D, double TA, double TB)? best = null;
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n, pn = a0.N + (a1.N - a0.N) * t, pe = a0.E + (a1.E - a0.E) * t;
            if (crossings.Any(c => Math.Sqrt(Math.Pow(c.N - pn, 2) + Math.Pow(c.E - pe, 2)) <= skip)) continue;
            var (d, u) = PointToSeg(pn, pe, b0, b1);
            if (best is null || d < best.Value.D - 1e-12) best = (d, t, u);
        }
        return best;
    }

    /// <summary>Length of segment a within <paramref name="within"/> (plan) of segment b, leaving out what is within <paramref name="skip"/> of a crossing.</summary>
    private static double RunWithin(Pt a0, Pt a1, Pt b0, Pt b1, double within, List<(double N, double E)> crossings, double skip)
    {
        double L = Math.Sqrt(Math.Pow(a1.N - a0.N, 2) + Math.Pow(a1.E - a0.E, 2));
        int n = Math.Clamp((int)L, 10, 2000), inside = 0;
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n, pn = a0.N + (a1.N - a0.N) * t, pe = a0.E + (a1.E - a0.E) * t;
            if (crossings.Any(c => Math.Sqrt(Math.Pow(c.N - pn, 2) + Math.Pow(c.E - pe, 2)) <= skip)) continue;
            if (PointToSeg(pn, pe, b0, b1).D <= within) inside++;
        }
        return L * inside / (n + 1);
    }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
