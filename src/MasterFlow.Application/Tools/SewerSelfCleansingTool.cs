using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Self-cleansing check of gravity sanitary sewers by tractive force (boundary shear stress τ = γ·R·S) at the flows
/// that actually occur — the daily minimum, the daily dry-weather peak and the design peak — besides the Rapid City
/// IDCM §3.12.6 velocity rule (2 ft/s at design peak, 1.8 ft/s at average with approval). Lines that do not scour
/// every day get a flushing interval, the flush flow and water that would scour them, and a design-exception entry
/// with the slope that would make them self-cleansing. Slopes are never changed.
/// </summary>
public sealed class SewerSelfCleansingTool : IDesignTool
{
    public string Id => "sewer-self-cleansing";
    public string Name => "Sewer self-cleansing and flushing";
    public string Description => "Self-cleansing check of gravity sanitary sewers by tractive force: shear stress γ·R·S at the daily minimum, daily peak and design peak flows against a critical shear (1 Pa default, Yao 1974), the largest grit particle each flow moves (Shields), the IDCM §3.12.6 velocity checks, and for lines that do not scour every day a flushing interval, the flush flow and volume that would clean them, and the slope that would make them self-cleansing (listed as a design exception, never applied). Reaches come from the table here or the project's sanitary sewer design.";
    public bool UsesNetwork => false;

    private const double Gamma = 62.4, GpmPerCfs = 448.831, PaPerPsf = 47.880259;

    /// <summary>Boundary shear stress (psf) at normal depth for <paramref name="qCfs"/> in a circular pipe (D ft, S ft/ft); for Q above the open-channel capacity, the full-pipe value.</summary>
    public static double Shear(double qCfs, double dFt, double n, double s)
    {
        if (!(qCfs > 0)) return 0;
        double y = SanitarySewerTool.NormalDepth(qCfs, dFt, n, s);
        double r = double.IsFinite(y) ? SanitarySewerTool.Area(y, dFt) / SanitarySewerTool.Perimeter(y, dFt) : dFt / 4;
        return Gamma * r * s;
    }

    /// <summary>Normal-depth velocity (ft/s); full-pipe velocity when Q exceeds the open-channel capacity.</summary>
    public static double Velocity(double qCfs, double dFt, double n, double s)
    {
        double y = SanitarySewerTool.NormalDepth(qCfs, dFt, n, s);
        return double.IsFinite(y) && y > 0 ? qCfs / SanitarySewerTool.Area(y, dFt) : qCfs / (Math.PI * dFt * dFt / 4);
    }

    /// <summary>Slope (ft/ft) at which <paramref name="qCfs"/> gives shear <paramref name="tauPsf"/> (bisection on log S).</summary>
    public static double SlopeForShear(double qCfs, double dFt, double n, double tauPsf)
    {
        double lo = Math.Log(1e-7), hi = Math.Log(1.0);
        if (Shear(qCfs, dFt, n, Math.Exp(hi)) < tauPsf) return 1.0;
        for (int i = 0; i < 90; i++) { double m = 0.5 * (lo + hi); if (Shear(qCfs, dFt, n, Math.Exp(m)) < tauPsf) lo = m; else hi = m; }
        return Math.Exp(hi);
    }

    /// <summary>Smallest flow (cfs) at which the shear reaches <paramref name="tauPsf"/> at slope S; null when even the pipe flowing full (γ·D/4·S) cannot.</summary>
    public static double? FlowForShear(double dFt, double n, double s, double tauPsf)
    {
        // Open-channel R peaks near y = 0.81 D; search depth up to the capacity depth.
        double yMax = 0.9382 * dFt;
        double Tau(double y) { double a = SanitarySewerTool.Area(y, dFt), p = SanitarySewerTool.Perimeter(y, dFt); return Gamma * a / p * s; }
        double yPeakR = 0.813 * dFt;
        if (Tau(yPeakR) < tauPsf) return null;
        double lo = 0, hi = yPeakR;
        for (int i = 0; i < 80; i++) { double m = 0.5 * (lo + hi); if (Tau(m) < tauPsf) lo = m; else hi = m; }
        return SanitarySewerTool.Discharge(Math.Min(hi, yMax), dFt, n, s);
    }

    /// <summary>Largest grain (mm) moved at shear τ (psf) by Shields: d = τ / (θc·(Ss − 1)·γ).</summary>
    public static double GrainMoved(double tauPsf, double shields = 0.06, double ss = 2.65) => tauPsf / (shields * (ss - 1) * Gamma) * 304.8;

    /// <summary>Default flushing schedule: (lowest ratio of daily-peak shear to the critical shear, interval in months).</summary>
    public static readonly (double Ratio, double Months)[] DefaultSchedule = [(0.75, 12), (0.5, 6), (0.25, 3), (0, 1)];

    public string SampleInput(DesignToolContext context) => """
        # Sewer self-cleansing and flushing check. U.S. units: in., %, gpm, ft.
        # Leave out [Reaches] to check the project's Sanitary sewer network design instead.
        critical shear = 1.0        # Pa at the daily peak flow for the line to clean itself (Yao 1974: 1-2 Pa for sanitary sewers)
        flush shear = 2.0           # Pa a flush must reach to erode settled deposits
        daily peak factor = 1.50    # daily dry-weather peak / average (MasterFlow residential pattern)
        daily minimum factor = 0.40 # daily minimum / average
        peak velocity = 2.0         # ft/s at the design peak flow (IDCM 3.12.6 item 1)
        average velocity = 1.8      # ft/s at average flow, the item 2 deviation with approval
        flush duration = 10         # minutes a flush is held at each line, besides its travel time

        # S-1 and S-2 are head-of-line sewers serving a few homes at the Ten States minimum slope.
        # Flows: average dry-weather flow and design peak (blank peak = average × 4.2 × reduction factor 1.0).
        [Reaches]
        Reach	Diameter (in)	Slope (%)	n	Length (ft)	Average (gpm)	Peak (gpm)
        S-1	8	0.40	0.013	380	2	8
        S-2	8	0.50	0.013	400	8	32
        S-3	8	0.40	0.013	350	45	180
        S-4	10	0.28	0.013	400	80	300
        S-5	12	0.22	0.013	420	150	520
        """;

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Sewer self-cleansing and flushing";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-SX-001", "The self-cleansing tool works in U.S. units (in., ft, gpm); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        double tauPa = p.Number("critical shear", 1.0), flushPa = p.Number("flush shear", 2.0);
        double fPeakDay = p.Number("daily peak factor", SanitaryDiurnal.Residential.Max()), fMin = p.Number("daily minimum factor", SanitaryDiurnal.Residential.Min());
        double pf = p.Number("peaking factor", 4.2), vPeakMin = p.Number("peak velocity", 2.0), vAveMin = p.Number("average velocity", 1.8);
        double flushMin = p.Number("flush duration", 10), shields = p.Number("shields", 0.06), ss = p.Number("grit specific gravity", 2.65);
        var schedule = ParseSchedule(p.Text("flushing schedule"), msgs);
        if (!(tauPa > 0) || !(flushPa > 0) || !(fPeakDay >= 1) || !(fMin > 0 && fMin <= 1) || !(pf >= 1) || !(vPeakMin > 0) || !(vAveMin > 0) || flushMin < 0 || !(shields > 0) || !(ss > 1))
            msgs.Add(CalcMessage.Error("E-SX-002", "Critical and flush shear, velocities, Shields parameter must be above zero; daily peak and peaking factors 1 or more; the daily minimum factor in 0–1; grit specific gravity above 1; flush duration zero or more."));

        var reaches = new List<(string Name, double D, double S, double N, double L, double Qave, double Qpk)>();
        string source;
        if (p.HasSection("Reaches"))
        {
            source = "the [Reaches] table";
            foreach (var r in p.Rows("Reaches"))
            {
                string name = r.Length > 0 && r[0].Length > 0 ? r[0] : $"Reach {reaches.Count + 1}";
                double? d = p.Cell(r, 1, "diameter", name), s = p.Cell(r, 2, "slope", name), n = p.Cell(r, 3, "n", name), l = p.Cell(r, 4, "length", name),
                    qa = p.Cell(r, 5, "average flow", name), qp = p.Cell(r, 6, "peak flow", name);
                if (d is not > 0 || s is not > 0 || n is <= 0 || l is <= 0 || qa is not > 0 || qp is <= 0) { msgs.Add(CalcMessage.Error("E-SX-003", $"{name}: diameter, slope and average flow must be above zero (n, length and peak too when given).")); continue; }
                if (qp is { } q0 && q0 < qa) { msgs.Add(CalcMessage.Error("E-SX-003", $"{name}: the peak flow is less than the average flow.")); continue; }
                reaches.Add((name, d.Value, s.Value / 100, n ?? 0.013, l ?? 0, qa.Value, qp ?? qa.Value * pf));
            }
            if (reaches.Count == 0 && !msgs.Any(m => m.Severity == MessageSeverity.Error)) msgs.Add(CalcMessage.Error("E-SX-003", "The [Reaches] table is empty."));
        }
        else if (SanitaryFlowDesign.FromProject(context) is { } fp)
        {
            source = "the project's Sanitary sewer network design";
            if (fp.Design is not { } design)
            {
                msgs.Add(CalcMessage.Error("E-SX-004", "The project's sanitary sewer design has errors; fix them in the sanitary-network input:"));
                msgs.AddRange(fp.Result.Messages.Where(m => m.Severity == MessageSeverity.Error));
            }
            else foreach (var x in design.Pipes) reaches.Add((x.Name, x.DiameterIn, x.Slope, x.N, x.Length, x.QaveGpm, x.QpeakGpm + x.IiGpm));
        }
        else { source = ""; msgs.Add(CalcMessage.Error("E-SX-004", "Give the sewers under [Reaches] (Reach, Diameter (in), Slope (%), n, Length (ft), Average (gpm), Peak (gpm)), or design them first with the Sanitary sewer network design tool.")); }
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        double tauC = tauPa / PaPerPsf, tauF = flushPa / PaPerPsf;
        var rows = new List<IReadOnlyList<object?>>();
        var flushRows = new List<IReadOnlyList<object?>>();
        var excRows = new List<IReadOnlyList<object?>>();
        var chartTau = new List<(double, double)>();
        int nClean = 0, nFlush = 0, nVel = 0; double flushGalYr = 0, flushFtYr = 0;
        int idx = 0;
        foreach (var x in reaches)
        {
            idx++;
            double dFt = x.D / 12;
            double qMin = x.Qave * fMin / GpmPerCfs, qDay = x.Qave * fPeakDay / GpmPerCfs, qAve = x.Qave / GpmPerCfs, qPk = x.Qpk / GpmPerCfs;
            double tMin = Shear(qMin, dFt, x.N, x.S), tDay = Shear(qDay, dFt, x.N, x.S), tPk = Shear(qPk, dFt, x.N, x.S);
            double vMin = Velocity(qMin, dFt, x.N, x.S), vAve = Velocity(qAve, dFt, x.N, x.S), vPk = Velocity(qPk, dFt, x.N, x.S);
            double yMin = SanitarySewerTool.NormalDepth(qMin, dFt, x.N, x.S);
            double ratio = tDay / tauC;
            bool clean = ratio >= 1 - 1e-9;
            bool velOk = vPk >= vPeakMin - 1e-9;
            string status = clean ? "self-cleansing daily" : tPk >= tauC ? "cleans only at design peak" : "does not self-clean";
            if (clean) nClean++;
            chartTau.Add((idx, R(tDay * PaPerPsf, 3)));
            rows.Add([x.Name, x.D, R(x.S * 100, 3), R(qMin * GpmPerCfs, 1), R(qDay * GpmPerCfs, 1), R(x.Qpk, 1), double.IsFinite(yMin) ? R(yMin / dFt, 2) : null,
                R(tMin * PaPerPsf, 2), R(tDay * PaPerPsf, 2), R(tPk * PaPerPsf, 2), R(tDay, 4), R(GrainMoved(tDay, shields, ss), 2), R(vAve, 2), R(vPk, 2), status]);

            if (!velOk)
            {
                nVel++;
                double sV = SanitarySewerTool.SlopeForVelocityAtQ(qPk, dFt, x.N, vPeakMin);
                msgs.Add(CalcMessage.Warning("W-SX-001", $"{x.Name}: {vPk:F2} ft/s at the design peak is below {vPeakMin:G3} ft/s (IDCM 3.12.6 item 1); {sV * 100:F2} % would reach it. The slope is left as designed: request a design exception{(vAve >= vAveMin ? $" (the average-flow velocity {vAve:F2} ft/s meets the {vAveMin:G3} ft/s deviation of item 2)" : $" (the average-flow velocity {vAve:F2} ft/s is also below the {vAveMin:G3} ft/s deviation of item 2)")}."));
            }
            if (!clean || !velOk)
            {
                double sTau = SlopeForShear(qDay, dFt, x.N, tauC);
                double sV = SanitarySewerTool.SlopeForVelocityAtQ(qPk, dFt, x.N, vPeakMin);
                excRows.Add([x.Name, x.D, R(x.S * 100, 3), R(vPk, 2), velOk ? "meets" : R(sV * 100, 3), R(tDay * PaPerPsf, 2), clean ? "meets" : R(sTau * 100, 3), R(vAve, 2), vAve >= vAveMin - 1e-9 ? "yes" : "no"]);
            }
            if (!clean)
            {
                nFlush++;
                double months = schedule.First(t => ratio >= t.Ratio - 1e-9).Months;
                double? qf = FlowForShear(dFt, x.N, x.S, tauF);
                string how; double? addGpm = null, gal = null;
                if (qf is { } qfc)
                {
                    double vF = Velocity(qfc, dFt, x.N, x.S);
                    addGpm = Math.Max(0, qfc - qDay) * GpmPerCfs;
                    double minutes = flushMin + (x.L > 0 ? x.L / vF / 60 : 0);
                    gal = addGpm * minutes;
                    how = $"flush {qfc * GpmPerCfs:F0} gpm ({vF:F1} ft/s)";
                    flushGalYr += gal.Value * 12 / months;
                }
                else
                {
                    how = "jet-clean: full-pipe flow cannot reach the flush shear at this slope";
                    msgs.Add(CalcMessage.Warning("W-SX-003", $"{x.Name}: even flowing full ({Gamma * dFt / 4 * x.S * PaPerPsf:F2} Pa) the line cannot reach the {flushPa:G3} Pa flush shear; clean it by jetting or rodding."));
                }
                flushFtYr += x.L * 12 / months;
                flushRows.Add([x.Name, x.D, R(ratio, 2), months, qf is { } q1 ? R(q1 * GpmPerCfs, 0) : null, addGpm is { } a1 ? R(a1, 0) : null, gal is { } g1 ? R(g1, 0) : null, how]);
                msgs.Add(CalcMessage.Warning("W-SX-002", $"{x.Name}: {tDay * PaPerPsf:F2} Pa at the daily peak flow is below the {tauPa:G3} Pa critical shear, so grit settles and is not scoured daily ({status}). Flush every {months:G3} month(s), or {SlopeForShear(qDay, dFt, x.N, tauC) * 100:F2} % would make it self-cleansing; the slope is left as designed (see Design exceptions)."));
            }
        }

        var summary = new List<string>
        {
            $"{reaches.Count} sewer(s) from {source}: {nClean} self-cleansing at the daily peak flow ({tauPa:G3} Pa), {nFlush} need scheduled flushing, {nVel} below {vPeakMin:G3} ft/s at the design peak.",
        };
        if (nFlush > 0) summary.Add($"Flushing program: about {flushFtYr:N0} ft of sewer and {flushGalYr:N0} gal of water a year at the intervals listed (jet-cleaned lines not counted in the water).");
        if (excRows.Count > 0) summary.Add($"{excRows.Count} sewer(s) are listed under \"Design exceptions\" with the slope each would need; MasterFlow does not change slopes.");

        var tables = new List<ToolTable>
        {
            new("Tractive force at the daily flows", ["Reach", "D (in)", "Slope (%)", "Q min (gpm)", "Q daily peak (gpm)", "Q design peak (gpm)", "d/D at min", "τ min (Pa)", "τ daily peak (Pa)", "τ design peak (Pa)", "τ daily peak (psf)", "Grit moved at daily peak (mm)", "V average (ft/s)", "V design peak (ft/s)", "Status"], rows,
                [$"τ = γ·R·S at normal depth. Daily minimum = {fMin:G3} × average, daily peak = {fPeakDay:G3} × average dry-weather flow. A line is self-cleansing when the daily peak reaches the critical shear {tauPa:G3} Pa ({tauC:F4} psf): deposits laid at night are scoured every day.",
                 $"Grit moved: Shields d = τ/(θc·(Ss − 1)·γ), θc = {shields:G3}, Ss = {ss:G3}. Velocities check IDCM 3.12.6 ({vPeakMin:G3} ft/s at design peak; {vAveMin:G3} ft/s at average with approval)."]),
        };
        if (flushRows.Count > 0)
            tables.Add(new ToolTable("Flushing program", ["Reach", "D (in)", "τ daily peak / critical", "Interval (months)", $"Flush flow for {flushPa:G3} Pa (gpm)", "Added to daily peak (gpm)", "Water per flush (gal)", "Method"], flushRows,
                [$"Interval from the ratio of the daily-peak shear to the critical shear: {string.Join(", ", schedule.Select(t => $"≥ {t.Ratio:G3} every {t.Months:G3} mo"))} (MasterFlow defaults; set `flushing schedule` from the utility's cleaning records).",
                 $"Flush flow: the smallest flow whose normal-depth shear reaches {flushPa:G3} Pa. Water per flush = added flow × ({flushMin:G3} min + the travel time of the reach)."]));
        if (excRows.Count > 0)
            tables.Add(new ToolTable("Design exceptions: velocity and self-cleansing", ["Reach", "D (in)", "Slope (%)", "V design peak (ft/s)", $"Slope for {vPeakMin:G3} ft/s (%)", "τ daily peak (Pa)", $"Slope for {tauPa:G3} Pa at daily peak (%)", "V average (ft/s)", $"Meets {vAveMin:G3} ft/s at average"], excRows,
                ["These sewers are left at their design slopes. Steepen them, or request a design exception in writing from the Public Works Director (IDCM 3.12.6) with the flushing program above as the maintenance commitment."]));
        msgs.Add(CalcMessage.Info("I-SX-001", $"Critical shear {tauPa:G3} Pa: Yao (1974) recommends 1–2 Pa for sanitary sewers; ASCE MOP 60 / WEF MOP FD-5 discuss tractive force as an alternative to the minimum-velocity rule. The IDCM sets velocity only (3.12.6)."));
        var chart = new ToolChart("Shear stress at the daily peak flow", "Reach (in order)", "τ (Pa)", [new ChartSeries("τ daily peak", chartTau, MarkersOnly: true)],
            [new ChartLine($"Critical {tauPa:G3} Pa", tauPa), new ChartLine($"Flush {flushPa:G3} Pa", flushPa)]);
        return new ToolResult(title, summary, tables, msgs) { Charts = [chart] };
    }

    private static (double Ratio, double Months)[] ParseSchedule(string? text, List<CalcMessage> msgs)
    {
        if (text is null) return DefaultSchedule;
        var list = new List<(double, double)>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':');
            if (kv.Length != 2 || !ToolInput.TryNumber(kv[0], out double r) || !ToolInput.TryNumber(kv[1], out double m) || r < 0 || !(m > 0))
            { msgs.Add(CalcMessage.Error("E-SX-005", $"Flushing schedule \"{part}\" is not ratio:months (for example 0.5:6).")); return DefaultSchedule; }
            list.Add((r, m));
        }
        if (!list.Any(t => t.Item1 <= 0)) list.Add((0, list.Min(t => t.Item2)));
        return list.OrderByDescending(t => t.Item1).ToArray();
    }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
