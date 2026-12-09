using System.Globalization;
using System.Text.RegularExpressions;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Pipe report by storm: the selected storm network solved for several storms (by default the 2-, 10- and 100-year
/// storms) and reported pipe by pipe, the storms side by side, so each closed conduit can be read and checked on one
/// table: Q, full-flow capacity, normal and critical depth, velocities, HGL/EGL at both ends, rim clearance at the
/// upstream structure, surcharge, and the network criteria (Rapid City IDCM 2012 §4.6) for every storm.
/// Flows come from the Rapid City rational method (the project's rational-method input, routed once per storm), from
/// tables of pipe flows and/or structure inflows per storm, or from the network's own design and minor flows.
/// Every storm is solved by the same HGL/EGL solver as the Storm networks window (D-940).
/// </summary>
public sealed class PipeStormReportTool : IDesignTool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string RationalId = "rational-rapid-city";
    public string Id => "pipe-storm-report";
    public string Name => "Pipe report by storm (2-, 10-, 100-yr side by side)";
    public string Description => "Solves the selected storm network for the 2-, 10- and 100-year storms (or any storms you list) and reports every pipe on its own table with the storms side by side: Q, capacity, depths, velocities, HGL/EGL at both ends, rim clearance, surcharge and the Rapid City IDCM §4.6 checks. Flows from the rational method, typed tables, or the network.";
    public bool UsesNetwork => true;

    public string SampleInput(DesignToolContext context)
    {
        var net = context.Network;
        bool rational = context.ToolInputs.TryGetValue(RationalId, out var ri) && !string.IsNullOrWhiteSpace(ri);
        string head = """
            # Pipe report by storm: the selected storm network solved for each storm, every pipe on its own table with
            # the storms side by side. Storms are return periods in years.
            storms = 2, 10, 100
            design storm = 10              # its column is marked (design)
            minimum velocity storm = 2     # the minimum-velocity criterion is checked at this storm (IDCM §4.6.2: 2-yr)
            # Flows: rational = the Rational method tool's input in this project, routed through the network once per
            #   storm (or the rational input pasted between [Rational input] and [End rational input]);
            #   table = the [Pipe flows] and/or [Structure inflows] tables below (blank pipe Q = sum of inflows upstream);
            #   network = the network's own design Q (design storm) and minor Q (minimum velocity storm).
            """;
        string tw = """

            # Optional tailwater per storm: an elevation, or free, crown or hec22; storms not listed keep the network's rule.
            [Tailwater]
            Storm	Tailwater
            """;
        if (rational || net is null || net.Pipes.Count == 0)
            return head + "\n" + "flows = rational" + "\n" + tw + "\n";
        var res = context.NetworkResult ?? StormNetworkSolver.Solve(net);
        string Q(NetworkPipe p, double f)
        {
            double q = res.Pipe(p.Name)?.Pipe.Discharge ?? p.Discharge;
            return double.IsFinite(q) ? Math.Round(q * f, 2).ToString(Inv) : "";
        }
        var rows = string.Join("\n", net.Pipes.Select(p => $"{p.Name}\t{Q(p, 0.6)}\t{Q(p, 1.0)}\t{Q(p, 1.6)}"));
        return head + "\n" + $"""
            flows = table
            {tw.TrimStart('\n')}

            # Q in each pipe for each storm ({(net.Units == UnitSystem.SI ? "m³/s" : "cfs")}). The example values are the network's design Q × 0.6, 1.0
            # and 1.6: replace them with your own, or use flows = rational.
            [Pipe flows]
            Pipe	2-yr	10-yr	100-yr
            {rows}

            # Optional: flow entering at structures for each storm; pipes with a blank Q above carry the sum upstream.
            [Structure inflows]
            Structure	2-yr	10-yr	100-yr
            """ + "\n";
    }

    private sealed record StormRun(int? Years, string Label, StormNetwork Net)
    {
        public StormNetworkResult? Result { get; set; }
    }

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Pipe report by storm";
        string raw = (input ?? "").Replace("\r", "");
        string? rationalInput = null;
        var bm = Regex.Match(raw, @"(?im)^[ \t]*\[Rational input\][ \t]*$");
        if (bm.Success)
        {
            var em = Regex.Match(raw[(bm.Index + bm.Length)..], @"(?im)^[ \t]*\[End rational input\][ \t]*$");
            int end = em.Success ? bm.Index + bm.Length + em.Index : raw.Length;
            rationalInput = raw[(bm.Index + bm.Length)..end].TrimStart('\n');
            raw = raw[..bm.Index] + (em.Success ? raw[(end + em.Length)..] : "");
        }
        var p = ToolInput.Parse(raw);
        var msgs = new List<CalcMessage>(p.Errors);
        if (context.Network is not { } net || net.Pipes.Count == 0)
            return ToolResult.Failed(title, CalcMessage.Error("E-PS-001", "Select a storm network with pipes first; this report solves that network for each storm."));
        bool us = net.Units == UnitSystem.USCustomary;
        string L = us ? "ft" : "m", Vu = us ? "ft/s" : "m/s", Qu = us ? "cfs" : "m³/s";

        bool hasTables = p.Rows("Pipe flows").Count > 0 || p.Rows("Structure inflows").Count > 0;
        string flows = (p.Text("flows") ?? (hasTables ? "table" : "rational")).Trim().ToLowerInvariant();
        if (flows is not ("rational" or "table" or "network"))
            return ToolResult.Failed(title, CalcMessage.Error("E-PS-002", $"flows = \"{flows}\": use rational, table or network."));

        // ---- storms
        List<int> years;
        var stormText = p.Text("storms");
        if (stormText is not null)
        {
            years = [];
            foreach (var part in stormText.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part.Replace("-yr", "", StringComparison.OrdinalIgnoreCase).Replace("yr", "", StringComparison.OrdinalIgnoreCase), NumberStyles.Integer, Inv, out int y) || y <= 0)
                    return ToolResult.Failed(title, CalcMessage.Error("E-PS-003", $"storms: \"{part}\" is not a return period in years (for example storms = 2, 10, 100)."));
                if (!years.Contains(y)) years.Add(y);
            }
        }
        else if (flows == "table" && StormColumns(p.Header("Pipe flows").Count > 0 ? p.Header("Pipe flows") : p.Header("Structure inflows"), out var fromHead, out _) && fromHead.Count > 0)
            years = fromHead;
        else years = [2, 10, 100];
        if (years.Count == 0) return ToolResult.Failed(title, CalcMessage.Error("E-PS-003", "storms: list at least one storm."));
        if (years.Count > 8) return ToolResult.Failed(title, CalcMessage.Error("E-PS-003", $"{years.Count} storms; at most 8 fit side by side."));
        int? designTyped = p.OptionalNumber("design storm") is { } ds ? (int)Math.Round(ds) : null;
        int? minTyped = p.OptionalNumber("minimum velocity storm") is { } mv ? (int)Math.Round(mv) : null;
        // The design and minimum-velocity storms are found by column label (a run's label survives the tailwater copy).
        string? designLabel = (designTyped ?? (years.Contains(10) ? 10 : null)) is { } dsy ? $"{dsy}-yr" : null;
        string? minLabel = $"{minTyped ?? years.Min()}-yr";
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return ToolResult.Failed(title, [.. msgs]);

        // ---- one network per storm
        var runs = new List<StormRun>();
        string Label(int y) => $"{y}-yr";
        if (flows == "network")
        {
            bool anyMinor = net.Pipes.Any(x => double.IsFinite(x.MinorDischarge)) || net.Structures.Any(s => s.MinorInflow is not null);
            string minorName = net.MinorStormName;
            int? minorYears = YearsOf(minorName);
            int? designYears = designTyped;
            if (anyMinor)
                runs.Add(new(minorYears, minorYears is { } my ? Label(my) : minorName, net with
                {
                    Pipes = net.Pipes.Select(x => x with { Discharge = x.MinorDischarge, MinorDischarge = double.NaN }).ToList(),
                    Structures = net.Structures.Select(s => s with { Inflow = s.MinorInflow, MinorInflow = null }).ToList(),
                }));
            runs.Add(new(designYears, designYears is { } dy ? Label(dy) : "Design", Clean(net)));
            if (stormText is not null) msgs.Add(CalcMessage.Info("I-PS-003", "flows = network: the storms are the network's minor and design flows; the storms list is not used."));
            designLabel = runs[^1].Label;
            minLabel = anyMinor ? runs[0].Label : designLabel;
            msgs.Add(CalcMessage.Info("I-PS-004", $"The minimum velocity is checked at the network's {(anyMinor ? $"minor storm (\"{minorName}\")" : "design flow, since it has no minor flows")}."));
            if (!anyMinor) msgs.Add(CalcMessage.Info("I-PS-005", "The network has no minor-storm flows, so only the design storm is reported. Use flows = rational or table for the 2-, 10- and 100-yr storms."));
        }
        else if (flows == "rational")
        {
            string? text = rationalInput;
            if (text is null && context.ToolInputs.TryGetValue(RationalId, out var saved) && !string.IsNullOrWhiteSpace(saved)) text = saved;
            if (text is null)
                return ToolResult.Failed(title, CalcMessage.Error("E-PS-004", "flows = rational, but this project has no Rational method input. Run the Rational method tool (Hydrology) first, paste its input between [Rational input] and [End rational input], or give [Pipe flows] / [Structure inflows] tables with flows = table."));
            var tool = new RationalMethodTool();
            foreach (int y in years)
            {
                string t = text;
                BatchScenarioTool.TrySet(ref t, "design storm", y.ToString(Inv));
                BatchScenarioTool.TrySet(ref t, "minor storm", y.ToString(Inv));
                var r = tool.Run(t, context);
                foreach (var m in r.Messages.Where(m => m.Severity != MessageSeverity.Info && !msgs.Any(x => x.Text.EndsWith(m.Text))))
                    msgs.Add(m.Severity == MessageSeverity.Error ? CalcMessage.Error("E-PS-005", $"Rational method, {Label(y)}: [{m.Code}] {m.Text}") : CalcMessage.Warning(m.Code, $"Rational method: {m.Text}"));
                if (!r.Succeeded) return ToolResult.Failed(title, [.. msgs]);
                if (r.UpdatedNetwork is not { } un)
                    return ToolResult.Failed(title, [.. msgs, CalcMessage.Error("E-PS-005", $"Rational method, {Label(y)}: no sub-basin drains to a structure of \"{net.Name}\", so no flows reach the pipes.")]);
                runs.Add(new(y, Label(y), Clean(un)));
            }
            msgs.Add(CalcMessage.Info("I-PS-001", $"Flows: the Rational method input{(rationalInput is null ? " saved in this project" : " given here")}, run once per storm with design storm = minor storm = that storm (IDCM §4.2; C and i for each storm)."));
        }
        else
        {
            var pipeQ = ReadTable(p, "Pipe flows", years, net.Pipes.Select(x => x.Name).ToList(), "pipe", msgs);
            var inQ = ReadTable(p, "Structure inflows", years, net.Structures.Select(x => x.Name).ToList(), "structure", msgs);
            if (pipeQ.Count == 0 && inQ.Count == 0 && !msgs.Any(m => m.Severity == MessageSeverity.Error))
                msgs.Add(CalcMessage.Error("E-PS-006", "flows = table needs a [Pipe flows] table (Pipe, then one column per storm such as 2-yr) or a [Structure inflows] table."));
            if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return ToolResult.Failed(title, [.. msgs]);
            foreach (int y in years)
            {
                var n = net with
                {
                    Pipes = net.Pipes.Select(x => x with { Discharge = pipeQ.TryGetValue((x.Name, y), out var q) ? q : double.NaN, MinorDischarge = double.NaN }).ToList(),
                    Structures = net.Structures.Select(s => s with { Inflow = inQ.TryGetValue((s.Name, y), out var q) ? q : null, MinorInflow = null }).ToList(),
                    PipesDraft = null, StructuresDraft = null,
                };
                runs.Add(new(y, Label(y), n));
            }
            msgs.Add(CalcMessage.Info("I-PS-001", "Flows: the [Pipe flows] / [Structure inflows] tables; a pipe without a Q for a storm carries the sum of that storm's inflows upstream. The network's own flows are not used."));
        }

        // ---- tailwater per storm
        foreach (var r in p.Rows("Tailwater"))
        {
            if (r.Length == 0 || r[0].Length == 0) continue;
            var ty = YearsOf(r[0]);
            var run = runs.FirstOrDefault(x => x.Years == ty && ty is not null) ?? runs.FirstOrDefault(x => x.Label.Equals(r[0].Trim(), StringComparison.OrdinalIgnoreCase));
            if (run is null) { msgs.Add(CalcMessage.Warning("W-PS-003", $"[Tailwater] storm \"{r[0]}\" is not one of the storms reported; ignored.")); continue; }
            string v = r.Length > 1 ? r[1].Trim() : "";
            if (v.Length == 0) continue;
            StormNetwork n = run.Net;
            if (ToolInput.TryNumber(v, out double el)) n = n with { Tailwater = TailwaterRule.Elevation, TailwaterElevation = el };
            else if (v.Equals("free", StringComparison.OrdinalIgnoreCase)) n = n with { Tailwater = TailwaterRule.FreeOutfall };
            else if (v.Equals("crown", StringComparison.OrdinalIgnoreCase)) n = n with { Tailwater = TailwaterRule.Crown };
            else if (v.Equals("hec22", StringComparison.OrdinalIgnoreCase)) n = n with { Tailwater = TailwaterRule.HalfCriticalPlusDiameter };
            else { msgs.Add(CalcMessage.Error("E-PS-007", $"[Tailwater] {r[0]}: \"{v}\" is not an elevation, free, crown or hec22.")); continue; }
            runs[runs.IndexOf(run)] = run with { Net = n };
        }
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return ToolResult.Failed(title, [.. msgs]);

        // ---- solve
        foreach (var r in runs)
        {
            r.Result = StormNetworkSolver.Solve(r.Net);
            if (!r.Result.Succeeded)
                msgs.Add(CalcMessage.Warning("W-PS-001", $"{r.Label} did not solve: {string.Join(" ", r.Result.Messages.Where(m => m.Severity == MessageSeverity.Error).Select(m => $"[{m.Code}] {m.Text}"))}"));
        }
        var ok = runs.Where(r => r.Result is { Succeeded: true }).ToList();
        if (ok.Count == 0) return ToolResult.Failed(title, [.. msgs, CalcMessage.Error("E-PS-008", "No storm could be solved; see the messages above.")]);
        if (minTyped is not null && !ok.Any(r => r.Label == minLabel)) msgs.Add(CalcMessage.Warning("W-PS-005", $"minimum velocity storm = {minTyped} is not a reported storm; the minimum velocity is not checked."));
        if (designTyped is not null && flows != "network" && !ok.Any(r => r.Label == designLabel)) msgs.Add(CalcMessage.Warning("W-PS-005", $"design storm = {designTyped} is not a reported storm; no column is marked design."));
        string minName = minLabel ?? "minimum velocity";
        string Col(StormRun r) => r.Label + (r.Label == designLabel ? " (design)" : "");
        var cols = ok.Select(Col).ToList();
        var k = net.Criteria;

        // ---- per-pipe checks
        double MeanV(PipeHydraulicResult h) => double.IsFinite(h.NormalVelocity) ? h.NormalVelocity : h.FullFlowVelocity;
        bool Surcharged(PipeHydraulicResult h) => h.FlowsFull || h.HglUp > h.Pipe.UpstreamInvert + h.Pipe.Rise + 1e-6 || h.HglDown > h.Pipe.DownstreamInvert + h.Pipe.Rise + 1e-6;
        List<string> Flags(StormRun r, PipeHydraulicResult h)
        {
            var f = new List<string>();
            var st = r.Result!.Structure(h.Pipe.From);
            double vmax = Math.Max(h.VelocityUp, h.VelocityDown);
            if (k.MaxVelocity is { } mx && vmax > mx) f.Add($"V > {mx:G4}");
            if (k.MinVelocity is { } mn && r.Label == minLabel && h.Pipe.Discharge > 0 && MeanV(h) < mn) f.Add($"V < {mn:G4}");
            if (k.HglBelowRim is { } need && st?.HglClearance is { } c && c < need - 1e-9) f.Add(c < 0 ? "HGL above rim" : $"HGL < {need:G3} {L} below rim");
            if (k.EglBelowRim is { } needE && st?.EglClearance is { } ce && ce < needE - 1e-9) f.Add("EGL clearance");
            if (!k.AllowSurcharge && Surcharged(h)) f.Add("surcharged");
            if (k.FlagSupercritical && h.Regime == "Steep") f.Add("supercritical");
            return f;
        }
        string Status(List<string> f) => f.Count == 0 ? "OK" : "FLAG: " + string.Join("; ", f);

        static object? R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) : "—";
        string Size(NetworkPipe x) => x.Shape == NetworkPipeShape.Circular
            ? (us ? $"{x.Rise * 12:0.#} in." : $"{x.Rise * 1000:0} mm")
            : (us ? $"{x.Rise * 12:0.#} × {x.Span * 12:0.#} in. elliptical" : $"{x.Rise * 1000:0} × {x.Span * 1000:0} mm elliptical");

        var tables = new List<ToolTable>();
        // summary by pipe: one row per pipe and storm, so it stays narrow enough to print
        var sumRows = new List<IReadOnlyList<object?>>();
        foreach (var x in net.Pipes)
            foreach (var r in ok)
            {
                if (r.Result!.Pipe(x.Name) is not { } h) { sumRows.Add([x.Name, Size(x), Col(r), "—", "—", "—", "—", "—", "—", "not computed"]); continue; }
                var st = r.Result.Structure(x.From);
                sumRows.Add([x.Name, Size(x), Col(r), R(h.Pipe.Discharge, 2), R(h.FullFlowCapacity, 2),
                    double.IsFinite(h.FullFlowCapacity) && h.FullFlowCapacity > 0 ? Math.Round(100 * h.Pipe.Discharge / h.FullFlowCapacity, 0) : "—",
                    R(Math.Max(h.VelocityUp, h.VelocityDown), 2), R(h.HglUp, 2), st?.HglClearance is { } c ? Math.Round(c, 2) : "—", Status(Flags(r, h))]);
            }
        tables.Add(new ToolTable("Summary by pipe",
            ["Pipe", "Size", "Storm", $"Q ({Qu})", $"Q full ({Qu})", "Q/Qfull (%)", $"V max ({Vu})", $"HGL up ({L})", $"Rim − HGL up ({L})", "Status"], sumRows,
        [
            "V max = the larger of the velocities at the two ends of the pipe. Q/Qfull = Q ÷ Manning full-flow capacity. Rim − HGL up is at the pipe's upstream structure.",
            $"Status lists the network criteria ({(k.Source.Length > 0 ? k.Source : "as set on the network")}) the pipe misses at that storm. The minimum velocity is checked only at the {minName} storm.",
        ]));

        // one table per pipe
        foreach (var x in net.Pipes)
        {
            var hs = ok.Select(r => (Run: r, H: r.Result!.Pipe(x.Name), S: r.Result!.Structure(x.From))).ToList();
            if (hs.All(t => t.H is null)) continue;
            var rows = new List<IReadOnlyList<object?>>();
            void Row(string label, string unit, Func<PipeHydraulicResult, StructureHydraulicResult?, StormRun, object?> f, string criterion = "")
            {
                var row = new List<object?> { label, unit };
                foreach (var (run, h, s) in hs) row.Add(h is null ? "—" : f(h, s, run));
                row.Add(criterion);
                rows.Add(row);
            }
            double slope = (x.UpstreamInvert - x.DownstreamInvert) / x.Length;
            Row("Discharge Q", Qu, (h, _, _) => R(h.Pipe.Discharge, 2));
            Row("Full-flow capacity (Manning)", Qu, (h, _, _) => R(h.FullFlowCapacity, 2));
            Row("Q / full-flow capacity", "%", (h, _, _) => double.IsFinite(h.FullFlowCapacity) && h.FullFlowCapacity > 0 ? Math.Round(100 * h.Pipe.Discharge / h.FullFlowCapacity, 0) : "—");
            Row("Normal depth yn", L, (h, _, _) => double.IsFinite(h.NormalDepth) ? Math.Round(h.NormalDepth, 3) : "full");
            Row("Normal depth / rise", "%", (h, _, _) => double.IsFinite(h.NormalDepth) ? Math.Round(100 * h.NormalDepth / x.Rise, 0) : "100");
            Row("Critical depth yc", L, (h, _, _) => R(h.CriticalDepth, 3));
            Row("Regime (normal vs critical)", "", (h, _, _) => h.Regime);
            Row("Mean velocity at normal depth (full-flow V if full)", Vu, (h, _, _) => R(MeanV(h), 2),
                k.MinVelocity is { } mn ? $"≥ {mn:G4} {Vu} at the {minName} storm" : "");
            Row("Flow condition", "", (h, _, _) => h.Condition);
            Row("Depth, upstream end", L, (h, _, _) => R(h.DepthUp, 3));
            Row("Depth, downstream end", L, (h, _, _) => R(h.DepthDown, 3));
            Row("Velocity, upstream end", Vu, (h, _, _) => R(h.VelocityUp, 2), k.MaxVelocity is { } mx ? $"≤ {mx:G4} {Vu}" : "");
            Row("Velocity, downstream end", Vu, (h, _, _) => R(h.VelocityDown, 2), k.MaxVelocity is { } mx2 ? $"≤ {mx2:G4} {Vu}" : "");
            Row("HGL, upstream end", L, (h, _, _) => R(h.HglUp, 2));
            Row("HGL, downstream end", L, (h, _, _) => R(h.HglDown, 2));
            Row("EGL, upstream end", L, (h, _, _) => R(h.EglUp, 2));
            Row("EGL, downstream end", L, (h, _, _) => R(h.EglDown, 2));
            Row("HGL − crown, upstream end", L, (h, _, _) => R(h.HglUp - (x.UpstreamInvert + x.Rise), 2), k.AllowSurcharge ? "" : "≤ 0 (open-channel flow)");
            Row("HGL − crown, downstream end", L, (h, _, _) => R(h.HglDown - (x.DownstreamInvert + x.Rise), 2), k.AllowSurcharge ? "" : "≤ 0 (open-channel flow)");
            Row("Friction (energy) loss in pipe", L, (h, _, _) => R(h.EnergyLoss, 3));
            Row($"Structure loss hj at {x.From}", L, (_, s, _) => s is null ? "—" : R(s.Loss, 3));
            Row($"Rim − HGL at {x.From}", L, (_, s, _) => s?.HglClearance is { } c ? Math.Round(c, 2) : "no rim", k.HglBelowRim is { } need ? $"≥ {need:G3} {L}" : "");
            Row($"Rim − EGL at {x.From}", L, (_, s, _) => s?.EglClearance is { } c ? Math.Round(c, 2) : "no rim", k.EglBelowRim is { } needE ? $"≥ {needE:G3} {L}" : "");
            Row("Flows full / surcharged", "", (h, _, _) => Surcharged(h) ? "yes" : "no");
            Row("Hydraulic jump (from upstream end)", L, (h, _, _) => h.JumpStation is { } js ? Math.Round(js, 1) : "none");
            Row("Checks", "", (h, _, r) => Status(Flags(r, h)));
            tables.Add(new ToolTable(
                FormattableString.Invariant($"Pipe {x.Name}: {x.From} → {x.To}, {Size(x)}{(x.Material.Length > 0 ? " " + x.Material : "")}, {x.Length:0.#} {L} at {100 * slope:0.00} %, n {x.ManningN:0.000}"),
                ["Value", "Units", .. cols, "Criterion"], rows,
                [$"Invert {x.UpstreamInvert:F2} → {x.DownstreamInvert:F2} {L}; crown {x.UpstreamInvert + x.Rise:F2} → {x.DownstreamInvert + x.Rise:F2} {L}. Rim − HGL is at the pipe's upstream structure ({x.From})."]));
        }

        // structures
        var strHead = new List<string> { "Structure", $"Rim ({L})" };
        foreach (var c in cols) strHead.AddRange([$"{c} HGL ({L})", $"{c} rim − HGL ({L})"]);
        var strRows = net.Structures.Where(s => net.Pipes.Any(x => x.From == s.Name || x.To == s.Name)).Select(s =>
        {
            var row = new List<object?> { s.Name, s.RimElevation is { } rim ? Math.Round(rim, 2) : "—" };
            foreach (var r in ok)
            {
                var h = r.Result!.Structure(s.Name);
                row.Add(h is null ? "—" : R(h.Hgl, 2));
                row.Add(h?.HglClearance is { } c ? Math.Round(c, 2) : "—");
            }
            return (IReadOnlyList<object?>)row;
        }).ToList();
        tables.Add(new ToolTable("HGL by structure", strHead, strRows, [k.HglBelowRim is { } nd ? $"Criterion: HGL at least {nd:G3} {L} below the rim (IDCM §4.6.7 for the Rapid City set)." : "No HGL criterion on the network."]));

        // ---- summary lines
        var summary = new List<string> { $"\"{net.Name}\": {net.Pipes.Count} pipe(s) solved for {string.Join(", ", cols)}." };
        foreach (var r in ok)
        {
            var res = r.Result!;
            var flagged = res.Pipes.Where(h => Flags(r, h).Count > 0).Select(h => h.Pipe.Name).ToList();
            var vmax = res.Pipes.OrderByDescending(h => Math.Max(h.VelocityUp, h.VelocityDown)).First();
            var worst = res.Structures.Where(s => !s.IsOutfall && s.HglClearance is not null).OrderBy(s => s.HglClearance).FirstOrDefault();
            var outQ = res.Pipes.Where(h => res.Structure(h.Pipe.To)?.IsOutfall == true).Sum(h => h.Pipe.Discharge);
            summary.Add(FormattableString.Invariant($"{Col(r)}: outfall Q {outQ:F2} {Qu}; max V {Math.Max(vmax.VelocityUp, vmax.VelocityDown):F2} {Vu} ({vmax.Pipe.Name}); {res.Pipes.Count(Surcharged)} pipe(s) surcharged; worst rim − HGL {(worst is null ? "—" : $"{worst.HglClearance:F2} {L} at {worst.Structure.Name}")}; {(flagged.Count == 0 ? "all pipes meet the criteria" : $"flagged: {string.Join(", ", flagged)}")}."));
            if (flagged.Count > 0)
            {
                bool governs = r.Label == designLabel || r.Label == minLabel;
                string text = $"{r.Label}: {flagged.Count} pipe(s) miss a network criterion ({string.Join(", ", flagged)}); see the Checks row of each pipe.";
                msgs.Add(governs ? CalcMessage.Warning("W-PS-002", text) : CalcMessage.Info("I-PS-006", text + " This is not the design storm; the criteria are shown for information."));
            }
        }
        msgs.Add(CalcMessage.Info("I-PS-002", "Each storm is solved by the Storm networks HGL/EGL solver (standard step in the pipes, IDCM Fig. 4-6/4-7 structure losses), with the network's tailwater rule unless [Tailwater] sets one for that storm."));

        // ---- charts: HGL profile of the longest path, every storm; Q vs capacity by pipe
        var charts = new List<ToolChart>();
        var r0 = ok[0].Result!;
        var start = net.Structures.Where(s => !net.Pipes.Any(x => x.To == s.Name) && net.Pipes.Any(x => x.From == s.Name))
            .OrderByDescending(s => r0.PathToOutfall(s.Name).Sum(x => x.Pipe.Length)).FirstOrDefault();
        if (start is not null)
        {
            var path = r0.PathToOutfall(start.Name).Select(x => x.Pipe).ToList();
            var ground = new List<(double, double)>(); var inv = new List<(double, double)>(); var crown = new List<(double, double)>();
            double d0 = 0;
            foreach (var pp in path)
            {
                if (net.Structures.First(z => z.Name == pp.From).RimElevation is { } ru) ground.Add((d0, ru));
                inv.Add((d0, pp.UpstreamInvert)); crown.Add((d0, pp.UpstreamInvert + pp.Rise));
                d0 += pp.Length;
                if (net.Structures.First(z => z.Name == pp.To).RimElevation is { } rd) ground.Add((d0, rd));
                inv.Add((d0, pp.DownstreamInvert)); crown.Add((d0, pp.DownstreamInvert + pp.Rise));
            }
            var series = new List<ChartSeries> { new("Rim", ground), new("Invert", inv), new("Crown", crown, Dashed: true) };
            foreach (var r in ok)
            {
                var pts = new List<(double, double)>(); double s = 0;
                foreach (var pp in path)
                {
                    if (r.Result!.Pipe(pp.Name) is not { } h) break;
                    pts.Add((s, h.HglUp)); s += pp.Length; pts.Add((s, h.HglDown));
                }
                series.Add(new(Col(r), pts));
            }
            charts.Add(new ToolChart($"HGL profile {start.Name} to {path[^1].To}, every storm", $"Distance ({L})", $"Elevation ({L})", series));
        }
        var idx = net.Pipes.Select((x, i) => (x, i)).ToList();
        var qSeries = ok.Select(r => new ChartSeries(Col(r), idx.Where(t => r.Result!.Pipe(t.x.Name) is not null).Select(t => ((double)(t.i + 1), r.Result!.Pipe(t.x.Name)!.Pipe.Discharge)).ToList(), MarkersOnly: true)).ToList();
        qSeries.Add(new ChartSeries("Q full", idx.Select(t => ((double)(t.i + 1), r0.Pipe(t.x.Name)?.FullFlowCapacity ?? double.NaN)).Where(t => double.IsFinite(t.Item2)).ToList(), Dashed: true));
        charts.Add(new ToolChart($"Q and full-flow capacity by pipe (1 = {net.Pipes[0].Name}, in pipe-table order)", "Pipe number", $"Q ({Qu})", qSeries));

        return new ToolResult(title, summary, tables, msgs) { Charts = charts };
    }

    /// <summary>The network for one storm: its pipe and structure flows are the design flows; the minor flows are cleared.</summary>
    private static StormNetwork Clean(StormNetwork n) => n with
    {
        Pipes = n.Pipes.Select(x => x with { MinorDischarge = double.NaN }).ToList(),
        Structures = n.Structures.Select(s => s with { MinorInflow = null }).ToList(),
    };

    /// <summary>"2-yr", "10", "100-year" → 2, 10, 100; null when the text names no return period.</summary>
    internal static int? YearsOf(string? text)
    {
        var m = Regex.Match(text ?? "", @"^\s*(\d+)\s*(-?\s*(yr|year|years|y))?\s*(storm)?\s*$", RegexOptions.IgnoreCase);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out int y) && y > 0 ? y : null;
    }

    /// <summary>Return periods of a table's storm columns (every header after the first).</summary>
    private static bool StormColumns(IReadOnlyList<string> header, out List<int> years, out string? bad)
    {
        years = []; bad = null;
        for (int i = 1; i < header.Count; i++)
        {
            if (header[i].Trim().Length == 0) continue;
            if (YearsOf(header[i]) is not { } y) { bad = header[i]; return false; }
            years.Add(y);
        }
        return true;
    }

    private static Dictionary<(string, int), double> ReadTable(ToolInput p, string section, List<int> years, List<string> names, string what, List<CalcMessage> msgs)
    {
        var map = new Dictionary<(string, int), double>();
        var rows = p.Rows(section);
        if (rows.Count == 0) return map;
        if (!StormColumns(p.Header(section), out var cols, out var bad))
        {
            msgs.Add(CalcMessage.Error("E-PS-003", $"[{section}] column \"{bad}\" must name a storm, for example 10-yr."));
            return map;
        }
        var missingCols = years.Where(y => !cols.Contains(y)).ToList();
        if (missingCols.Count > 0)
            msgs.Add(CalcMessage.Warning("W-PS-004", $"[{section}] has no column for {string.Join(", ", missingCols.Select(y => $"{y}-yr"))}; those storms get no {what} flows from it."));
        foreach (var r in rows)
        {
            if (r.Length == 0 || r[0].Trim().Length == 0) continue;
            string name = names.FirstOrDefault(n => n.Equals(r[0].Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
            if (name.Length == 0) { msgs.Add(CalcMessage.Error("E-PS-009", $"[{section}] {what} \"{r[0].Trim()}\" is not in the network.")); continue; }
            for (int i = 0; i < cols.Count; i++)
            {
                string cell = i + 1 < r.Length ? r[i + 1].Trim() : "";
                if (cell.Length == 0) continue;
                if (!ToolInput.TryNumber(cell, out double q) || !(q >= 0) || !double.IsFinite(q))
                { msgs.Add(CalcMessage.Error("E-PS-010", $"[{section}] {name}, {cols[i]}-yr: \"{cell}\" must be a flow of zero or more.")); continue; }
                if (!map.TryAdd((name, cols[i]), q)) msgs.Add(CalcMessage.Error("E-PS-009", $"[{section}] lists {what} \"{name}\" twice."));
            }
        }
        return map;
    }
}
