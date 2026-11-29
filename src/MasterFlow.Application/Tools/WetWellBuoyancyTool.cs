using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Lift station wet well: flotation of the empty structure at the design groundwater and at the 100-year flood, with
/// the ballast or base extension that reaches the required factor of safety (Ten States §42.24); and emergency storage
/// during a power outage: volume from the pump-on level to the overflow elevation in the wet well, the incoming sewers and
/// manholes and any emergency tank, how long it lasts at the peak and average flows, and the time from the high alarm to
/// overflow against the crew's response time (Ten States §47; 30 TAC §217.63).
/// </summary>
public sealed class WetWellBuoyancyTool : IDesignTool
{
    public string Id => "wet-well-buoyancy";
    public string Name => "Wet well flotation and emergency storage";
    public string Description => "Lift station wet well: flotation of the empty structure at the design groundwater and the 100-year flood (uplift against concrete, fillet, base extension soil; ballast or extension needed for the required FS; Ten States §42.24), and emergency storage in a power outage from the pump-on level to the overflow elevation in the wet well, incoming sewers, manholes and an emergency tank: how long it lasts at the peak and average flows, against the required time: 60 min of peak-hour flow above the high alarm by default with a standby generator (utility practice), or the longest outage or crew response time without one (Ten States §47; 30 TAC §217.63).";
    public bool UsesNetwork => false;

    private const double Gal = 7.4805;

    /// <summary>Wet well geometry (ft, elevations ft). Round: InsideL is the diameter. Hatch = top-slab openings (ft²).</summary>
    public sealed record WetWell(bool Round, double InsideL, double InsideW, double Wall, double Base, double Ext, double TopSlab, double Hatch, double Bottom, double Top, double Ground, double Fillet);

    public static double InsideArea(WetWell w) => w.Round ? Math.PI * w.InsideL * w.InsideL / 4 : w.InsideL * w.InsideW;

    /// <summary>Uplift, concrete and soil weight (lb) for water at <paramref name="water"/>, base extension <paramref name="ext"/>.</summary>
    public static (double Uplift, double Concrete, double Soil) Forces(WetWell w, double ext, double water, double gc, double gw, double gm, double gs)
    {
        double outer, baseA, inner = InsideArea(w);
        if (w.Round) { double o = w.InsideL + 2 * w.Wall, b = o + 2 * ext; outer = Math.PI * o * o / 4; baseA = Math.PI * b * b / 4; }
        else { double lo = w.InsideL + 2 * w.Wall, wo = w.InsideW + 2 * w.Wall; outer = lo * wo; baseA = (lo + 2 * ext) * (wo + 2 * ext); }
        double h = w.Top - w.Bottom;
        double sub = Math.Clamp(water - w.Bottom, 0, h);
        double uplift = gw * (baseA * Math.Min(sub, w.Base) + outer * Math.Max(0, sub - w.Base));
        double barrel = h - w.Base - w.TopSlab;
        double conc = baseA * w.Base + (outer - inner) * Math.Max(0, barrel) + Math.Max(0, outer - w.Hatch) * w.TopSlab + w.Fillet;
        double ring = baseA - outer, soilBot = w.Bottom + w.Base, soilTop = Math.Max(soilBot, w.Ground);
        double wet = Math.Clamp(water - soilBot, 0, soilTop - soilBot), dry = soilTop - soilBot - wet;
        return (uplift, gc * conc, ring * (dry * gm + wet * (gs - gw)));
    }

    /// <summary>Water volume (ft³) in a straight circular pipe of diameter <paramref name="dIn"/> in. with inverts z1, z2 over length L, below level h.</summary>
    public static double PipeStorage(double dIn, double length, double z1, double z2, double h)
    {
        double d = dIn / 12, r = d / 2;
        const int n = 200;
        double v = 0;
        for (int i = 0; i < n; i++)
        {
            double z = z1 + (z2 - z1) * (i + 0.5) / n;
            double y = Math.Clamp(h - z, 0, d);
            if (y <= 0) continue;
            double th = 2 * Math.Acos(1 - y / r);
            v += r * r / 2 * (th - Math.Sin(th)) * length / n;
        }
        return v;
    }

    public sealed record Pipe(string Name, double DIn, double Length, double Down, double Up);
    public sealed record Manhole(string Name, double Dia, double Invert, double Rim);

    /// <summary>Storage (ft³) between the pump-on level and level h: wet well (below its inside top), pipes, manholes, and the tank once h rises above its inlet.</summary>
    public static double Storage(double h, double on, double wwArea, double wwTop, IReadOnlyList<Pipe> pipes, IReadOnlyList<Manhole> mhs, double tank, double tankInlet)
    {
        if (h <= on) return 0;
        double v = wwArea * Math.Max(0, Math.Min(h, wwTop) - on);
        foreach (var p in pipes) v += PipeStorage(p.DIn, p.Length, p.Down, p.Up, h) - PipeStorage(p.DIn, p.Length, p.Down, p.Up, on);
        foreach (var m in mhs) v += Math.PI * m.Dia * m.Dia / 4 * Math.Max(0, Math.Min(h, m.Rim) - Math.Max(on, m.Invert));
        if (h > tankInlet) v += tank;
        return v;
    }

    public string SampleInput(DesignToolContext context) => """
        # Wet well flotation and emergency storage. U.S. units: ft, elevations ft, flows gpm, weights pcf / lb.
        # --- Structure (empty, as during maintenance) ---
        shape = round              # round or box (box: inside length, inside width)
        inside diameter = 8        # ft
        wall = 0.67                # ft; blank on a round well = Rinker precast wall for that diameter
        base = 1.0                 # base slab, ft
        base extension = 0.5       # projection beyond the outside wall, ft
        top slab = 0.67
        hatch area = 12            # ft² of openings in the top slab
        fillet volume = 20         # ft³ of benching / hopper fillet concrete (Ten States §42.63, 1:1 floor slope)
        bottom = 3367.0            # bottom of the base slab
        top = 3386.0               # top of the top slab
        ground = 3386.0            # finished grade around the well (soil up to it)
        groundwater = 3380.0       # design high groundwater
        flood elevation = 3384.0   # 100-year flood (Ten States §41.1); blank = no flood case
        FS required = 1.25
        # FS flood = 1.1           # factor for the flood case; blank = FS required
        # --- Emergency storage ---
        pump on = 3372.5           # lead pump-on level
        high alarm = 3373.5
        overflow elevation = 3381.5   # lowest point where sewage would escape (lowest rim, service or overflow pipe)
        peak flow = 300            # gpm, peak hour (storage is checked at it)
        average flow = 120
        standby = generator        # generator (permanent, automatic transfer), portable pump, portable generator or none
        minimum storage time = 60  # min of peak-hour flow (Reno 1 h, Washoe County 2 h, Durham County 1 h)
        storage from = high alarm  # or pump on
        longest outage = 90        # min, longest outage in the utility's 60-month record (used with standby = none)
        response time = 60         # min from the alarm to a working portable pump or generator (portable standby)
        tank volume = 15000        # gal emergency storage tank draining back to the wet well (Ten States §47.3); 0 = none
        tank inlet = 3373.5        # level at which the tank starts to fill

        [Incoming sewers]
        Name	D (in.)	Length (ft)	Downstream invert	Upstream invert
        MH-1 to WW	8	400	3374.2	3376.2
        MH-2 to MH-1	8	380	3376.4	3378.3

        [Manholes]
        Name	Inside diameter (ft)	Invert	Rim
        MH-1	4	3376.2	3388.0
        MH-2	4	3378.3	3389.0
        """;

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Wet well flotation and emergency storage";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-WW-001", "The wet well tool works in U.S. units (ft, gpm, pcf); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        double? Need(string key, string what)
        {
            var v = p.OptionalNumber(key, what);
            if (v is null && !p.Has(key)) msgs.Add(CalcMessage.Error("E-WW-002", $"Give {what} ({key} = …)."));
            return v;
        }
        string shape = (p.Text("shape") ?? "round").Trim().ToLowerInvariant();
        bool round = shape is "round" or "circular";
        if (!round && shape is not ("box" or "rectangular")) msgs.Add(CalcMessage.Error("E-WW-003", $"shape \"{shape}\" is not round or box."));
        double? dia = round ? Need("inside diameter", "the inside diameter (ft)") : Need("inside length", "the inside length (ft)");
        double? wid = round ? dia : Need("inside width", "the inside width (ft)");
        double? wall = p.OptionalNumber("wall"), bas = p.OptionalNumber("base");
        double ext = p.Number("base extension", 0), ts = p.Number("top slab", 0.67), hatch = p.Number("hatch area", 0), fillet = p.Number("fillet volume", 0);
        double? bottom = Need("bottom", "the bottom of the base slab"), top = Need("top", "the top of the top slab"), gwl = Need("groundwater", "the design high groundwater");
        double ground = p.Number("ground", top ?? 0);
        double? flood = p.OptionalNumber("flood elevation");
        double gc = p.Number("concrete", 150), gw = p.Number("water", 62.4), gm = p.Number("soil moist", 120), gs = p.Number("soil saturated", 125);
        double fsReq = p.Number("FS required", 1.25), fsFlood = p.Number("FS flood", fsReq), equip = p.Number("other weight", 0);

        double? on = Need("pump on", "the lead pump-on level"), over = Need("overflow elevation", "the overflow elevation");
        double? alarm = p.OptionalNumber("high alarm");
        double? qPeak = Need("peak flow", "the peak flow (gpm)");
        double qAvg = p.Number("average flow", qPeak ?? 0);
        string standby = (p.Text("standby") ?? "generator").Trim().ToLowerInvariant();
        string from = (p.Text("storage from") ?? "high alarm").Trim().ToLowerInvariant();
        double? outage = p.OptionalNumber("longest outage"), response = p.OptionalNumber("response time");
        double minTime = p.Number("minimum storage time", 60);
        double tankGal = p.Number("tank volume", 0);
        double tankInlet = p.Number("tank inlet", alarm ?? on ?? 0);

        // Rinker wall/base for a round precast well left blank.
        if (round && dia is > 0 && (wall is null || bas is null) && ManholeSizingTool.RinkerManhole(dia.Value * 12) is { } rk)
        {
            wall ??= rk.WallIn / 12; bas ??= rk.BaseIn / 12;
            msgs.Add(rk.Printed ? CalcMessage.Info("I-WW-001", $"Wall {rk.WallIn:G3} in. and base {rk.BaseIn:G3} in. from the Rinker {rk.IdIn:G3} in. precast section.")
                : CalcMessage.Warning("W-WW-003", $"Wall {rk.WallIn:G3} in. and base {rk.BaseIn:G3} in. are ESTIMATES for a Rinker {rk.IdIn:G3} in. section (Rinker publishes no dimensions for this size); enter the actual values."));
        }
        if (wall is null || bas is null) msgs.Add(CalcMessage.Error("E-WW-002", "Give wall and base thicknesses (ft); a round well of a standard Rinker diameter may leave them blank."));

        var pipes = new List<Pipe>();
        foreach (var r in p.Rows("Incoming sewers"))
        {
            string n = r.Length > 0 && r[0].Length > 0 ? r[0] : $"Pipe {pipes.Count + 1}";
            double? d = p.Cell(r, 1, "D", n), l = p.Cell(r, 2, "length", n), dn = p.Cell(r, 3, "downstream invert", n), up = p.Cell(r, 4, "upstream invert", n);
            if (d is not > 0 || l is not > 0 || dn is null || up is null) { msgs.Add(CalcMessage.Error("E-WW-004", $"{n}: give D (in.) and length above zero and both inverts.")); continue; }
            pipes.Add(new(n, d.Value, l.Value, dn.Value, up.Value));
        }
        var mhs = new List<Manhole>();
        foreach (var r in p.Rows("Manholes"))
        {
            string n = r.Length > 0 && r[0].Length > 0 ? r[0] : $"MH {mhs.Count + 1}";
            double? d = p.Cell(r, 1, "inside diameter", n), inv = p.Cell(r, 2, "invert", n), rim = p.Cell(r, 3, "rim", n);
            if (d is not > 0 || inv is null || rim is null || rim <= inv) { msgs.Add(CalcMessage.Error("E-WW-004", $"{n}: give the inside diameter (ft) and an invert below the rim.")); continue; }
            mhs.Add(new(n, d.Value, inv.Value, rim.Value));
        }

        if (dia is <= 0 || wid is <= 0 || wall is <= 0 || bas is <= 0 || ext < 0 || ts < 0 || hatch < 0 || fillet < 0 || equip < 0)
            msgs.Add(CalcMessage.Error("E-WW-003", "Sizes and thicknesses must be above zero; extension, top slab, hatch, fillet and other weight zero or more."));
        if (top is { } t0 && bottom is { } b0 && bas is { } bs0 && t0 - b0 <= bs0 + ts) msgs.Add(CalcMessage.Error("E-WW-003", "The top must be above the bottom by more than the base and top slabs."));
        if (dia is > 0 && wall is > 0 && hatch >= (round ? Math.PI * Math.Pow(dia.Value + 2 * wall.Value, 2) / 4 : (dia.Value + 2 * wall.Value) * (wid!.Value + 2 * wall.Value)))
            msgs.Add(CalcMessage.Error("E-WW-003", "The hatch area is larger than the top slab."));
        if (!(gc > gw) || !(gw > 0) || !(gm > 0) || !(gs >= gw) || !(fsReq >= 1) || !(fsFlood >= 1))
            msgs.Add(CalcMessage.Error("E-WW-003", "Unit weights must be positive (concrete heavier than water, saturated soil at least water) and FS 1.0 or more."));
        if (on is { } o1 && over is { } ov1 && ov1 <= o1) msgs.Add(CalcMessage.Error("E-WW-005", "The overflow elevation must be above the pump-on level."));
        if (on is { } o2 && bottom is { } b2 && bas is { } bs2 && o2 <= b2 + bs2) msgs.Add(CalcMessage.Error("E-WW-005", "The pump-on level must be above the wet well floor."));
        if (qPeak is <= 0 || !(qAvg > 0) || qAvg > qPeak) msgs.Add(CalcMessage.Error("E-WW-005", "Flows must be above zero, the average no more than the peak."));
        if (outage is < 0 || response is < 0 || !(minTime >= 0) || !(tankGal >= 0)) msgs.Add(CalcMessage.Error("E-WW-005", "Times and the tank volume cannot be negative."));
        if (standby is not ("none" or "portable pump" or "portable generator" or "generator")) msgs.Add(CalcMessage.Error("E-WW-005", "standby must be none, portable pump, portable generator or generator."));
        if (from is not ("high alarm" or "pump on")) msgs.Add(CalcMessage.Error("E-WW-005", "storage from must be high alarm or pump on."));
        if (from == "high alarm" && alarm is null && p.Has("storage from")) msgs.Add(CalcMessage.Error("E-WW-002", "Give the high alarm level (high alarm = …) to measure storage from it."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        var w = new WetWell(round, dia!.Value, wid!.Value, wall!.Value, bas!.Value, ext, ts, hatch, bottom!.Value, top!.Value, ground, fillet);
        var summary = new List<string>();
        var tables = new List<ToolTable>();

        // ---------------- Flotation
        var fRows = new List<IReadOnlyList<object?>>();
        void Case(string name, double water, double fsNeed)
        {
            var (u, c, s) = Forces(w, ext, water, gc, gw, gm, gs);
            double wt = c + s + equip;
            if (u <= 0) { fRows.Add([name, R(water, 2), 0.0, R(c, 0), R(s, 0), R(wt, 0), null, R(fsNeed, 2), "no uplift", 0.0, R(ext, 2)]); summary.Add($"{name}: water below the structure, no uplift."); return; }
            double fs = wt / u;
            bool ok = fs >= fsNeed - 1e-9;
            double ballast = ok ? 0 : (fsNeed * u - wt) / gc;
            double extReq = ext;
            if (!ok)
            {
                double Fs(double e) { var (uu, cc, ss) = Forces(w, e, water, gc, gw, gm, gs); return (cc + ss + equip) / uu; }
                double hi = Math.Max(ext, 0.25) * 2;
                for (int k = 0; k < 30 && Fs(hi) < fsNeed; k++) hi *= 2;
                if (Fs(hi) < fsNeed) extReq = double.NaN;
                else { double lo = ext; for (int k = 0; k < 100; k++) { double m = 0.5 * (lo + hi); if (Fs(m) >= fsNeed) hi = m; else lo = m; } extReq = hi; }
                msgs.Add(CalcMessage.Warning(name.StartsWith("Flood") ? "W-WW-002" : "W-WW-001", $"{name}: FS = {fs:F2} is below {fsNeed:G3}; add {ballast:F1} ft³ of ballast concrete inside (≈ {ballast / InsideArea(w):F2} ft more floor), or widen the base extension to {extReq:F2} ft, or anchor the well (Ten States §42.24)."));
            }
            fRows.Add([name, R(water, 2), R(u, 0), R(c, 0), R(s, 0), R(wt, 0), R(fs, 2), R(fsNeed, 2), ok ? "OK" : "FLOATS", R(ballast, 1), R(extReq, 2)]);
            summary.Add($"{name} at {water:F2}: FS = {fs:F2} ({(ok ? "OK" : $"below {fsNeed:G3}")}).");
        }
        Case("Design groundwater", gwl!.Value, fsReq);
        if (flood is { } fl) Case("Flood (100-yr)", fl, fsFlood);
        if (flood is { } f2 && f2 >= ground) msgs.Add(CalcMessage.Info("I-WW-002", $"The flood at {f2:F2} is at or above grade ({ground:F2}): keep the hatches and vents above it, or watertight (Ten States §41.1: protect from the 100-year flood, operate during the 25-year)."));
        tables.Add(new("Flotation (wet well empty)", ["Case", "Water (ft)", "Uplift U (lb)", "Concrete (lb)", "Soil on ext. (lb)", "Resisting W (lb)", "FS = W/U", "FS required", "Check", "Ballast (ft³)", "Ext. for FS (ft)"], fRows,
        [
            $"{(round ? $"Round, {w.InsideL:G4} ft ID" : $"Box, {w.InsideL:G4} × {w.InsideW:G4} ft inside")}, wall {w.Wall:G3} ft, base {w.Base:G3} ft + {ext:G3} ft extension, top slab {ts:G3} ft less {hatch:G3} ft² of hatches, fillet {fillet:G4} ft³{(equip > 0 ? $", other weight {equip:N0} lb" : "")}.",
            $"U = γw·(outside volume below the water); W = concrete (γc = {gc:G4}) + soil on the extension (γ = {gm:G4} above, {gs:G4} − {gw:G4} below the water) up to grade {ground:F2}. Empty, no wall friction, pumps and piping not counted.",
        ]));

        // ---------------- Emergency storage
        double wwArea = InsideArea(w), wwTop = w.Top - w.TopSlab;
        double tankFt3 = tankGal / Gal;
        double ovf = over!.Value, onL = on!.Value;
        double vTotal = Storage(ovf, onL, wwArea, wwTop, pipes, mhs, tankFt3, tankInlet);
        double vWell = wwArea * Math.Max(0, Math.Min(ovf, wwTop) - onL);
        double vTank = ovf > tankInlet ? tankFt3 : 0;
        double vColl = vTotal - vWell - vTank;
        double Qp = qPeak!.Value / Gal, Qa = qAvg / Gal;   // ft³/min
        double tPeak = vTotal / Qp, tAvg = vTotal / Qa;
        double? tAlarm = alarm is { } al && al < ovf ? (vTotal - Storage(al, onL, wwArea, wwTop, pipes, mhs, tankFt3, tankInlet)) / Qp : null;
        bool permanent = standby == "generator";
        bool fromAlarm = from == "high alarm" && tAlarm is not null;
        double tCheck = fromAlarm ? tAlarm!.Value : tPeak;
        string fromText = fromAlarm ? $"above the high alarm {alarm:F2}" : $"above pump on {onL:F2}";
        double reqTime = standby switch
        {
            "none" => Math.Max(outage ?? 0, minTime),
            "portable pump" or "portable generator" => Math.Max(response ?? 0, minTime),
            _ => minTime,
        };
        string reqBasis = standby switch
        {
            "none" => $"no standby power: the longer of the longest outage{(outage is null ? " (not given)" : $" {outage:G4} min")} and {minTime:G3} min",
            "generator" => $"permanent generator: {minTime:G3} min of peak-hour flow, for a generator or transfer failure (utility practice, D-787)",
            _ => $"{standby}: the longer of the response time{(response is null ? " (not given)" : $" {response:G4} min")} and {minTime:G3} min",
        };
        summary.Add($"Storage from pump on {onL:F2} to overflow {ovf:F2}: {vTotal * Gal:N0} gal (wet well {vWell * Gal:N0}, sewers and manholes {vColl * Gal:N0}, tank {vTank * Gal:N0}); lasts {tPeak:F0} min at the {qPeak:F0} gpm peak, {tAvg:F0} min at the {qAvg:F0} gpm average.");
        double vNeed = reqTime * Qp, vHave = tCheck * Qp;
        {
            bool ok = tCheck >= reqTime - 1e-9;
            summary.Add($"Required {reqTime:G4} min ({reqBasis}); {fromText} the storage lasts {tCheck:F0} min at the peak: {(ok ? "OK" : $"SHORT by {(vNeed - vHave) * Gal:N0} gal")}.");
            if (!ok) msgs.Add(CalcMessage.Warning("W-WW-004", $"Storage {fromText} lasts {tCheck:F0} min at the peak flow, less than the {reqTime:G4} min required ({reqBasis}); add {(vNeed - vHave) * Gal:N0} gal (a larger wet well or an emergency tank draining back to it, Ten States §47.3)."));
            if (standby == "none" && vColl > 1e-9 && vWell + vTank < reqTime * Qp)
                msgs.Add(CalcMessage.Warning("W-WW-006", "The storage relies on the incoming sewers and manholes with no standby power or pumping: collection system storage cannot be the only means of preventing an overflow (30 TAC 217.63(i)(2); Ten States §47.2 requires emergency pumping unless storage is adequate)."));
        }
        if (permanent) msgs.Add(CalcMessage.Info("I-WW-003", "A permanent generator must start and run the station's full rated capacity (Ten States §47.2; firm capacity, 30 TAC 217.63(i)(1)), with on-site fuel for at least 24 h at full load (Reno, Washoe County) and for the longest outage on record."));
        if (tAlarm is { } ta && response is { } rs && ta < rs - 1e-9 && !permanent && !(fromAlarm && rs <= reqTime))
            msgs.Add(CalcMessage.Warning("W-WW-005", $"From the high alarm to overflow takes {ta:F0} min at the peak flow, less than the {rs:G4} min response time: lower the alarm or add storage (Ten States §47.423)."));
        if (alarm is { } al2 && al2 >= ovf) msgs.Add(CalcMessage.Warning("W-WW-007", $"The high alarm {al2:F2} is at or above the overflow {ovf:F2}."));
        if (outage is > 48 * 60 && standby is "generator" or "portable generator") msgs.Add(CalcMessage.Info("I-WW-004", "The longest outage exceeds 48 h: arrange a guaranteed fuel supply (30 TAC 217.63(g))."));
        if (ovf > wwTop && pipes.Count == 0 && mhs.Count == 0 && tankGal == 0) msgs.Add(CalcMessage.Info("I-WW-005", $"The overflow is above the inside top of the well ({wwTop:F2}); storage above it in the incoming sewers is not counted until they are listed."));
        msgs.Add(CalcMessage.Info("I-WW-006", $"Storage is checked at the peak flow {fromText}; the incoming sewers hold a level pool. The IDCM asks the report to address standby power (§3.13.2) and Ten States §47 asks for storage that allows detection and response, neither with a number; {minTime:G3} min follows utility standards (Reno 1 h and Washoe County 2 h of peak-hour flow above the high alarm, Durham County 1 h, all with generators). Change minimum storage time or storage from (high alarm or pump on)."));

        var sRows = new List<IReadOnlyList<object?>>();
        double hTop = ovf;
        for (int i = 0; i <= 20; i++)
        {
            double h = onL + (hTop - onL) * i / 20;
            double v = Storage(h, onL, wwArea, wwTop, pipes, mhs, tankFt3, tankInlet);
            sRows.Add([R(h, 2), R(v * Gal, 0), R(v / Qp, 1), R(v / Qa, 1)]);
        }
        List<IReadOnlyList<object?>> cRows = [["Wet well", R(vWell * Gal, 0), R(vWell / Qp, 1)]];
        foreach (var pp in pipes) { double v = PipeStorage(pp.DIn, pp.Length, pp.Down, pp.Up, ovf) - PipeStorage(pp.DIn, pp.Length, pp.Down, pp.Up, onL); cRows.Add([pp.Name, R(v * Gal, 0), R(v / Qp, 1)]); }
        foreach (var m in mhs) { double v = Math.PI * m.Dia * m.Dia / 4 * Math.Max(0, Math.Min(ovf, m.Rim) - Math.Max(onL, m.Invert)); cRows.Add([m.Name, R(v * Gal, 0), R(v / Qp, 1)]); }
        if (tankGal > 0) cRows.Add(["Emergency tank", R(vTank * Gal, 0), R(vTank / Qp, 1)]);
        cRows.Add(["Total", R(vTotal * Gal, 0), R(tPeak, 1)]);
        List<IReadOnlyList<object?>> kRows =
        [
            ["Storage pump on to overflow (gal)", R(vTotal * Gal, 0)], [$"Time at peak {qPeak:F0} gpm (min)", R(tPeak, 1)], [$"Time at average {qAvg:F0} gpm (min)", R(tAvg, 1)],
            ["Alarm to overflow at peak (min)", tAlarm is null ? null : R(tAlarm.Value, 1)], ["Checked (min)", R(tCheck, 1)], ["Required (min)", R(reqTime, 1)],
        ];
        tables.Add(new("Emergency storage", ["Item", "Value"], kRows, [$"Basis: {reqBasis}."]));
        tables.Add(new("Storage by component (pump on to overflow)", ["Component", "Volume (gal)", "Minutes at peak"], cRows));
        tables.Add(new("Stage-storage", ["Level (ft)", "Storage (gal)", "Minutes at peak", "Minutes at average"], sRows, [$"Tank of {tankGal:N0} gal counted from level {tankInlet:F2}."]));
        var lines = new List<ChartLine> { new("Overflow", ovf), new("Pump on", onL) };
        if (alarm is { } al3) lines.Add(new("High alarm", al3));
        var charts = new List<ToolChart>
        {
            new("Time to overflow after a power failure", "Minutes from the power failure", "Level (ft)",
                [new($"Peak {qPeak:F0} gpm", sRows.Select(x => ((double)x[2]!, (double)x[0]!)).ToList()), new($"Average {qAvg:F0} gpm", sRows.Select(x => ((double)x[3]!, (double)x[0]!)).ToList(), Dashed: true)], lines),
        };
        return new ToolResult(title, summary, tables, msgs) { Charts = charts };
    }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
