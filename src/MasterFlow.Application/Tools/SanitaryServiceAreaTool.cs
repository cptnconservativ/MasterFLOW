using System.Globalization;
using System.Text;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Sanitary service area and population projection (D-805..D-809): turns zoning or future land use by basin into
/// dwelling units, population, equivalent dwelling units (EDUs) and Rapid City IDCM 2012 §3.12.2 average and peak flows,
/// today and year by year to build-out, and writes the loads in the form the sanitary sewer network design
/// (<c>[Loads]</c>) and the build-out phasing tool (<c>[Loads]</c> and <c>[Growth]</c>) read. Both tools pick the loads
/// up from the project when their own input has none.
/// </summary>
public sealed class SanitaryServiceAreaTool : IDesignTool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string ToolId = "sanitary-service-area";
    public string Id => ToolId;
    public string Name => "Sanitary service area and population projection";
    public string Description => "Turns zoning or future land use by basin into dwelling units, population, equivalent dwelling units (EDUs) and Rapid City IDCM §3.12.2 average and peak sanitary flows, today and year by year to build-out, and writes the loads for the sanitary sewer network design and the build-out phasing tool, which read them from the project.";
    public bool UsesNetwork => false;

    /// <summary>Default zoning densities: LDR 5, MDR 25, HDR 40 and PF 1/3 (3-acre lots) DU/ac are confirmed project defaults; the other districts are typical values, not the zoning ordinance.</summary>
    public const string DefaultZoning = """
        Zone	Land use	DU/ac	Rate (gpm/ac)	Description
        GA	Residential	0.2		General agriculture (rural lots)
        LDR	Residential	5.0		Low density residential (single-family)
        LDR-2	Residential	7.0		Low density residential II (single-family and duplex)
        MDR	Multi-family	25		Medium density residential
        HDR	Multi-family	40		High density residential
        MHR	Residential	7.0		Mobile home residential
        NC	Commercial			Neighborhood commercial
        OC	Commercial			Office commercial
        GC	Commercial			General commercial
        CBD	Commercial			Central business
        LI	Industrial			Light industrial
        HI	Industrial			Heavy industrial
        P	Public			Public (schools, government)
        PF	Residential	0.3333		Park forest (3-acre lots; rezone for a higher use)
        """;

    /// <summary>Default districts whose densities are confirmed (no warning when used).</summary>
    private static readonly HashSet<string> Confirmed = new(StringComparer.OrdinalIgnoreCase) { "LDR", "MDR", "HDR", "PF" };

    public string SampleInput(DesignToolContext context) => """
        # Sanitary service area and population projection. Rapid City IDCM 2012 §3.12.2 flows. U.S. units: ac, gpm.
        # [Zoning] gives each district's land use and density; leave it out to use MasterFlow's typical densities (set them
        # from the zoning ordinance or the future land use plan). Rate blank = the IDCM rate for the land use.
        # [Basins]: one row per zone in a basin. Manhole = where the basin's flow enters the sewer. Built = share developed
        # in the base year; the rest develops evenly from Start to End year (End blank = all in the Start year).
        base year = 2026
        build-out year = 2056
        report every = 5               # years between rows of the projection table
        gpcd = 100                     # IDCM QP, gallons per capita per day
        persons per household = 2.65   # IDCM PH; one EDU = PH × QP = 265 gpd
        commercial rate = 3            # gpm/ac (IDCM; industrial the same unless "industrial rate" is given)
        public rate = 2                # gpm/ac (IDCM)
        peaking = Rapid City           # Rapid City (PF 4.2 / 1.7 / 1.2 with reduction factors) or Harmon
        loads year = build-out         # the year written to the sanitary network design's [Loads]: build-out, base or a year

        [Basins]
        Basin	Manhole	Zone	Area (ac)	Built (%)	Start year	End year
        A	MH-20	LDR	60	100
        A	MH-20	LDR	90	0	2027	2040
        B	MH-21	LDR-2	150	0	2032	2050
        C	MH-22	GC	12	100
        C	MH-22	MDR	25	0	2035
        D	MH-23	GC	40	0	2030	2045
        D	MH-23	PF	18	100
        """;

    public sealed record ZoneDef(string Zone, SanitaryLandUse Use, double DuPerAc, double? RateGpmPerAc, string Description);

    /// <summary>One basin row after the projection: areas (ac), DU, population, EDU and Qave (gpm) built in a year.</summary>
    public sealed record BasinPart(string Basin, string Manhole, ZoneDef Zone, double AreaAc, double BuiltPct, double Start, double End)
    {
        /// <summary>Share of the area developed in <paramref name="year"/> (0–1): Built, plus the rest rising linearly from the Start year to the End year (the build-out tool's ramp).</summary>
        public double Share(double year)
        {
            double b = BuiltPct / 100;
            double f = End > Start ? Math.Clamp((year - Start) / (End - Start), 0, 1) : year >= Start ? 1 : 0;
            return b + (1 - b) * f;
        }
    }

    /// <summary>The projection, for the tools that take its loads.</summary>
    public sealed record Projection(IReadOnlyList<BasinPart> Parts, double BaseYear, double BuildOutYear, double LoadsYear, double Gpcd, double Pph, double ComRate, double IndRate, double PubRate)
    {
        public double Rate(ZoneDef z) => z.RateGpmPerAc ?? z.Use switch { SanitaryLandUse.Public => PubRate, SanitaryLandUse.Industrial => IndRate, _ => ComRate };
        public double GpdPerEdu => Gpcd * Pph;

        /// <summary>Area (ac), dwelling units, population and Qave (gpm) of a part developed in <paramref name="year"/>.</summary>
        public (double Area, double Du, double Pop, double Qave) Of(BasinPart part, double year)
        {
            double a = part.AreaAc * part.Share(year);
            if (part.Zone.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily)
            {
                double du = a * part.Zone.DuPerAc, pop = du * Pph;
                double q = part.Zone.RateGpmPerAc is { } r ? r * a : Gpcd * pop / 1440;
                return (a, du, pop, q);
            }
            return (a, 0, 0, Rate(part.Zone) * a);
        }

        /// <summary>The sanitary network design's [Loads] table for <paramref name="year"/>.</summary>
        public string LoadsTable(double year)
        {
            var sb = new StringBuilder("[Loads]\nManhole\tLand use\tArea (ac)\tDU/ac\tPopulation\tFlow (gpm)\tPF\n");
            foreach (var part in Parts) AppendLoad(sb, part, Of(part, year).Area, null);
            return sb.ToString();
        }

        /// <summary>The build-out tool's [Loads] (base year) and [Growth] (what develops after it) tables.</summary>
        public string BuildoutTables()
        {
            var sb = new StringBuilder("[Loads]\nManhole\tLand use\tArea (ac)\tDU/ac\tPopulation\tFlow (gpm)\tPF\n");
            foreach (var part in Parts) AppendLoad(sb, part, Of(part, BaseYear).Area, null);
            sb.Append("[Growth]\nManhole\tLand use\tArea (ac)\tDU/ac\tPopulation\tFlow (gpm)\tPF\tStart year\tEnd year\n");
            foreach (var part in Parts)
            {
                double rest = part.AreaAc - Of(part, BaseYear).Area;
                if (rest <= 1e-9) continue;
                AppendLoad(sb, part, rest, (part.Start, part.End));
            }
            return sb.ToString();
        }

        private void AppendLoad(StringBuilder sb, BasinPart part, double area, (double S, double E)? years)
        {
            if (area <= 1e-9) return;
            string tail = years is { } y ? $"\t{y.S.ToString("0", Inv)}\t{(y.E > y.S ? y.E.ToString("0", Inv) : "")}" : "";
            string A(double v) => v.ToString("0.###", Inv);
            var z = part.Zone;
            bool res = z.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily;
            double ratePf = z.Use switch { SanitaryLandUse.Public => 1.2, SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily => 4.2, _ => 1.7 };
            if (res && z.RateGpmPerAc is null)
            {
                if (z.DuPerAc <= 0) return;
                sb.Append($"{part.Manhole}\t{(z.Use == SanitaryLandUse.MultiFamily ? "Multi-family" : "Residential")}\t{A(area)}\t{A(z.DuPerAc)}\t\t\t{tail}\n");
            }
            else if (!res && z.RateGpmPerAc is null)
                sb.Append($"{part.Manhole}\t{z.Use}\t{A(area)}\t\t\t\t{tail}\n");
            else
            {
                double q = (z.RateGpmPerAc ?? 0) * area;
                if (q <= 1e-9) return;
                sb.Append($"{part.Manhole}\tFlow\t{A(area)}\t\t\t{A(q)}\t{ratePf.ToString("0.0", Inv)}{tail}\n");
            }
        }
    }

    /// <summary>The project's saved service area projection, or null when there is none or it has errors.</summary>
    public static Projection? FromProject(DesignToolContext context) =>
        context.ToolInputs.TryGetValue(ToolId, out var text) && !string.IsNullOrWhiteSpace(text) ? Project(text, out _) : null;

    /// <summary>Parses and projects; null with the errors in <paramref name="messages"/> when the input is bad.</summary>
    public static Projection? Project(string input, out List<CalcMessage> messages)
    {
        var p = ToolInput.Parse(input);
        var msgs = messages = [];
        double baseYear = p.Number("base year", DateTime.Today.Year), endYear = p.Number("build-out year", baseYear + 30);
        double gpcd = p.Number("gpcd", 100), pph = p.Number("persons per household", 2.65);
        double com = p.Number("commercial rate", 3), ind = p.Number("industrial rate", com), pub = p.Number("public rate", 2);
        if (Math.Abs(baseYear - Math.Round(baseYear)) > 1e-9 || Math.Abs(endYear - Math.Round(endYear)) > 1e-9) msgs.Add(CalcMessage.Error("E-SV-002", "base year and build-out year must be whole years."));
        if (!(endYear > baseYear)) msgs.Add(CalcMessage.Error("E-SV-002", "The build-out year must be after the base year."));
        if (endYear - baseYear > 200) msgs.Add(CalcMessage.Error("E-SV-002", "The projection is limited to 200 years."));
        if (!(gpcd > 0) || !(pph > 0)) msgs.Add(CalcMessage.Error("E-SV-002", "gpcd and persons per household must be above zero."));
        if (!(com >= 0) || !(ind >= 0) || !(pub >= 0)) msgs.Add(CalcMessage.Error("E-SV-002", "The commercial, industrial and public rates cannot be negative."));
        string ly = (p.Text("loads year") ?? "build-out").Trim().ToLowerInvariant();
        double loadsYear = ly.StartsWith("build") ? endYear : ly.StartsWith("base") || ly.StartsWith("exist") ? baseYear : ToolInput.TryNumber(ly, out var lyv) ? lyv : double.NaN;
        if (double.IsNaN(loadsYear)) msgs.Add(CalcMessage.Error("E-SV-002", $"loads year \"{p.Text("loads year")}\" is not build-out, base or a year."));

        // ---- zoning
        var zones = new Dictionary<string, ZoneDef>(StringComparer.OrdinalIgnoreCase);
        var zp = p.HasSection("Zoning") ? p : ToolInput.Parse("[Zoning]\n" + DefaultZoning);
        var zh = zp.Header("Zoning").Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Z(string w, int fb) => zh.FindIndex(h => h.StartsWith(w, StringComparison.Ordinal)) is var i && i >= 0 ? i : zh.Count == 0 ? fb : -1;
        int zU = Z("land", 1), zD = Z("du", 2), zR = Z("rate", 3), zX = Z("desc", 4);
        foreach (var r in zp.Rows("Zoning"))
        {
            if (r.Length == 0 || r[0].Length == 0) continue;
            var use = r.Length > zU && zU >= 0 ? ParseUse(r[zU]) : null;
            if (use is null) { msgs.Add(CalcMessage.Error("E-SV-003", $"[Zoning] {r[0]}: land use \"{(zU >= 0 && zU < r.Length ? r[zU] : "")}\" is not Residential, Multi-family, Commercial, Industrial or Public.")); continue; }
            double? du = zD >= 0 ? zp.Cell(r, zD, "DU/ac", r[0]) : null, rate = zR >= 0 ? zp.Cell(r, zR, "rate", r[0]) : null;
            bool res = use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily;
            if (res && du is null && rate is null) { msgs.Add(CalcMessage.Error("E-SV-003", $"[Zoning] {r[0]}: a residential zone needs its density (DU/ac).")); continue; }
            if (du is < 0 || rate is < 0) { msgs.Add(CalcMessage.Error("E-SV-003", $"[Zoning] {r[0]}: density and rate cannot be negative.")); continue; }
            zones[r[0]] = new ZoneDef(r[0], use.Value, du ?? 0, rate, zX >= 0 && zX < r.Length ? r[zX] : "");
        }
        msgs.AddRange(zp.Errors.Where(e => !ReferenceEquals(zp, p)));

        // ---- basins
        var bh = p.Header("Basins").Select(h => h.Trim().ToLowerInvariant()).ToList();
        int B(string w, int fb) => bh.FindIndex(h => h.StartsWith(w, StringComparison.Ordinal)) is var i && i >= 0 ? i : fb;
        int bB = B("basin", 0), bM = B("manhole", 1), bZ = B("zon", 2), bA = B("area", 3), bP = B("built", 4), bS = B("start", 5), bE = B("end", 6);
        var parts = new List<BasinPart>();
        int row = 0;
        foreach (var r in p.Rows("Basins"))
        {
            row++;
            string G(int k) => k >= 0 && k < r.Length ? r[k].Trim() : "";
            string label = G(bB).Length > 0 ? $"Basin {G(bB)}" : $"[Basins] row {row}";
            if (G(bB).Length == 0 || G(bM).Length == 0 || G(bZ).Length == 0) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: give the Basin, the Manhole it drains to and the Zone.")); continue; }
            if (!zones.TryGetValue(G(bZ), out var zone) && !zones.TryGetValue(G(bZ).ToUpperInvariant() switch { "GAD" => "GA", "LDR-1" => "LDR", var z => z }, out zone)) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: zone \"{G(bZ)}\" is not under [Zoning]{(p.HasSection("Zoning") ? "" : " (the default districts are " + string.Join(", ", zones.Keys) + ")")}.")); continue; }
            double? area = p.Cell(r, bA, "area", label), built = p.Cell(r, bP, "built %", label), s = p.Cell(r, bS, "start year", label), e = p.Cell(r, bE, "end year", label);
            if (area is null) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: give the Area (ac).")); continue; }
            if (area < 0 || built is < 0 or > 100) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: the area cannot be negative and Built must be 0–100 %.")); continue; }
            double b = built ?? 0;
            if (b < 100 && s is null) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: {100 - b:0.#} % is still to develop; give the Start year (and End year for a gradual build-out).")); continue; }
            double sy = s ?? baseYear, ey = e ?? sy;
            if (ey < sy) { msgs.Add(CalcMessage.Error("E-SV-004", $"{label}: the End year is before the Start year.")); continue; }
            if (b < 100 && ey > endYear) msgs.Add(CalcMessage.Warning("W-SV-001", $"{label}: development runs to {ey:0}, past the build-out year {endYear:0}; the build-out flows leave out what is built after it."));
            if (b < 100 && sy <= baseYear) msgs.Add(CalcMessage.Warning("W-SV-002", $"{label}: the Start year {sy:0} is not after the base year {baseYear:0}; growth is counted from {baseYear + 1:0}. Put what is built today under Built (%)."));
            parts.Add(new BasinPart(G(bB), G(bM), zone, area.Value, b, Math.Max(sy, baseYear + 1), Math.Max(ey, Math.Max(sy, baseYear + 1))));
        }
        if (parts.Count == 0 && !msgs.Any(m => m.Severity == MessageSeverity.Error)) msgs.Add(CalcMessage.Error("E-SV-005", "Give the basins under [Basins] (Basin, Manhole, Zone, Area (ac), Built (%), Start year, End year)."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return null;
        return new Projection(parts, baseYear, endYear, loadsYear, gpcd, pph, com, ind, pub);
    }

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Sanitary service area and population projection";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-SV-001", "The service area tool works in U.S. units (ac, gpm) as the Rapid City IDCM is written; switch the project to U.S. units."));
        var pr = Project(input, out var msgs);
        if (pr is null) return new(title, [], [], msgs);
        var p = ToolInput.Parse(input);
        double every = p.Number("report every", 5);
        if (!(every >= 1)) return ToolResult.Failed(title, CalcMessage.Error("E-SV-002", "report every must be at least 1 year."));
        string peakText = (p.Text("peaking") ?? "Rapid City").Trim();
        bool harmon = peakText.StartsWith("harmon", StringComparison.OrdinalIgnoreCase) || peakText.StartsWith("ten", StringComparison.OrdinalIgnoreCase);
        if (!harmon && !peakText.StartsWith("rapid", StringComparison.OrdinalIgnoreCase)) return ToolResult.Failed(title, CalcMessage.Error("E-SV-002", $"peaking \"{peakText}\" is not Rapid City or Harmon."));
        bool rf = p.Flag("reduction factors", true);
        double y0 = pr.BaseYear, y1 = pr.BuildOutYear;

        // Totals of a set of parts in a year: population, DU, residential/commercial-industrial/public Qave, acres, peak.
        (double Pop, double Du, double Edu, double Qave, double Qpeak, double CiAc) Totals(IEnumerable<BasinPart> parts, double year)
        {
            double pop = 0, du = 0, qRes = 0, qCi = 0, qPub = 0, ciAc = 0;
            foreach (var part in parts)
            {
                var (a, d, pp, q) = pr.Of(part, year);
                pop += pp; du += d;
                switch (part.Zone.Use)
                {
                    case SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily: qRes += q; break;
                    case SanitaryLandUse.Public: qPub += q; break;
                    default: qCi += q; ciAc += a; break;
                }
            }
            double qave = qRes + qCi + qPub, peak;
            if (harmon) peak = qave * SanitarySewerTool.Harmon(pop / 1000);
            else peak = qRes * 4.2 * (rf ? SanitarySewerTool.ResidentialRf(pop) : 1) + qCi * 1.7 * (rf ? SanitarySewerTool.CommercialRf(ciAc) : 1) + qPub * 1.2;
            return (pop, du, qave * 1440 / pr.GpdPerEdu, qave, peak, ciAc);
        }

        var basins = pr.Parts.Select(x => x.Basin).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var b in basins)
        {
            var mhs = pr.Parts.Where(x => x.Basin.Equals(b, StringComparison.OrdinalIgnoreCase)).Select(x => x.Manhole).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (mhs.Count > 1) msgs.Add(CalcMessage.Info("I-SV-004", $"Basin {b} drains to {mhs.Count} manholes ({string.Join(", ", mhs)}); each row's load goes to its own manhole."));
        }

        // ---- tables
        var zoneRows = pr.Parts.Select(x => x.Zone).DistinctBy(z => z.Zone).Select(z => (IReadOnlyList<object?>)[z.Zone, UseName(z.Use),
            z.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily ? z.DuPerAc : null,
            z.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily ? (z.RateGpmPerAc is { } rr ? rr : R(z.DuPerAc * pr.Pph, 2)) : null,
            R(z.RateGpmPerAc ?? (z.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily ? pr.Gpcd * z.DuPerAc * pr.Pph / 1440 : pr.Rate(z)), 3),
            R((z.RateGpmPerAc ?? (z.Use is SanitaryLandUse.Residential or SanitaryLandUse.MultiFamily ? pr.Gpcd * z.DuPerAc * pr.Pph / 1440 : pr.Rate(z))) * 1440 / pr.GpdPerEdu, 2), z.Description]).ToList();

        var partRows = new List<IReadOnlyList<object?>>();
        foreach (var x in pr.Parts)
        {
            var now = pr.Of(x, y0); var bo = pr.Of(x, y1);
            partRows.Add([x.Basin, x.Manhole, x.Zone.Zone, UseName(x.Zone.Use), R(x.AreaAc, 2), R(x.BuiltPct, 1), x.BuiltPct >= 100 ? "built" : x.End > x.Start ? $"{x.Start:0}–{x.End:0}" : $"{x.Start:0}",
                R(now.Du, 1), R(bo.Du, 1), R(bo.Pop, 0), R(bo.Qave * 1440 / pr.GpdPerEdu, 1), R(now.Qave, 2), R(bo.Qave, 2)]);
        }

        var basinRows = new List<IReadOnlyList<object?>>();
        foreach (var b in basins)
        {
            var ps = pr.Parts.Where(x => x.Basin.Equals(b, StringComparison.OrdinalIgnoreCase)).ToList();
            var t0 = Totals(ps, y0); var t1 = Totals(ps, y1);
            basinRows.Add([b, string.Join(", ", ps.Select(x => x.Manhole).Distinct(StringComparer.OrdinalIgnoreCase)), R(ps.Sum(x => x.AreaAc), 2),
                R(t0.Pop, 0), R(t1.Pop, 0), R(t0.Edu, 1), R(t1.Edu, 1), R(t0.Qave, 2), R(t1.Qave, 2), R(t0.Qpeak, 1), R(t1.Qpeak, 1), R(t1.Qpeak * 1440 / 1e6, 3)]);
        }
        var all0 = Totals(pr.Parts, y0); var all1 = Totals(pr.Parts, y1);
        basinRows.Add(["Service area", "", R(pr.Parts.Sum(x => x.AreaAc), 2), R(all0.Pop, 0), R(all1.Pop, 0), R(all0.Edu, 1), R(all1.Edu, 1), R(all0.Qave, 2), R(all1.Qave, 2), R(all0.Qpeak, 1), R(all1.Qpeak, 1), R(all1.Qpeak * 1440 / 1e6, 3)]);

        var years = new List<double>();
        for (double y = y0; y < y1 - 1e-9; y += every) years.Add(y);
        years.Add(y1);
        var projRows = new List<IReadOnlyList<object?>>();
        var chartEdu = new List<(double, double)>(); var chartPeak = new List<(double, double)>();
        foreach (var y in years)
        {
            var t = Totals(pr.Parts, y);
            var row = new List<object?> { y, R(t.Pop, 0), R(t.Du, 0), R(t.Edu, 1), R(t.Qave, 1), R(t.Qpeak, 1) };
            foreach (var b in basins) row.Add(R(Totals(pr.Parts.Where(x => x.Basin.Equals(b, StringComparison.OrdinalIgnoreCase)), y).Edu, 1));
            projRows.Add(row);
            chartEdu.Add((y, t.Edu)); chartPeak.Add((y, t.Qpeak));
        }

        string loads = pr.LoadsTable(pr.LoadsYear), buildout = pr.BuildoutTables();
        var loadRows = ToolInput.Parse(loads).Rows("Loads").Select(r => (IReadOnlyList<object?>)r.Cast<object?>().ToList()).ToList();
        var bp = ToolInput.Parse(buildout);
        var growthRows = bp.Rows("Growth").Select(r => (IReadOnlyList<object?>)r.Cast<object?>().ToList()).ToList();

        var tables = new List<ToolTable>
        {
            new("Basin totals", ["Basin", "Manhole", "Area (ac)", $"Population {y0:0}", $"Population {y1:0}", $"EDU {y0:0}", $"EDU {y1:0}", $"Qave {y0:0} (gpm)", $"Qave {y1:0} (gpm)", $"Qpeak {y0:0} (gpm)", $"Qpeak {y1:0} (gpm)", $"Qpeak {y1:0} (MGD)"], basinRows,
                [$"Peak flow for each basin on its own: {(harmon ? "Harmon factor on the basin population" : $"IDCM §3.12.2 PF 4.2 residential, 1.7 commercial/industrial, 1.2 public{(rf ? ", with the reduction factor for the basin's population and acres" : "")}")}. In the network design the reduction factors are applied to the population and acres upstream of each sewer, so peaks there differ from these sums.",
                 $"One EDU = {pr.Pph:0.##} persons × {pr.Gpcd:0} gpcd = {pr.GpdPerEdu:0} gpd; non-residential EDUs = Qave / {pr.GpdPerEdu:0} gpd."]),
            new("Land use by basin", ["Basin", "Manhole", "Zone", "Land use", "Area (ac)", "Built (%)", "Develops", $"DU {y0:0}", $"DU {y1:0}", $"Population {y1:0}", $"EDU {y1:0}", $"Qave {y0:0} (gpm)", $"Qave {y1:0} (gpm)"], partRows),
            new("Projection by year", new[] { "Year", "Population", "Dwelling units", "EDU", "Qave (gpm)", "Qpeak (gpm)" }.Concat(basins.Select(b => $"EDU {b}")).ToList(), projRows,
                ["Development between the Start and End years is spread evenly over those years, as the build-out tool spreads growth."]),
            new("Zoning densities and unit flows", ["Zone", "Land use", "DU/ac", "Persons/ac", "Qave (gpm/ac)", "EDU/ac", "Description"], zoneRows,
                [p.HasSection("Zoning") ? "Densities and rates as entered under [Zoning]." : "Default densities: LDR 5, MDR 25, HDR 40 and PF 1/3 DU/ac (3-acre lots) are the confirmed defaults; the other districts are typical values; set them from the zoning code or the future land use plan under [Zoning]."]),
            new($"Loads for the sanitary sewer network design ({pr.LoadsYear:0})", ["Manhole", "Land use", "Area (ac)", "DU/ac", "Population", "Flow (gpm)", "PF"], loadRows,
                ["The sanitary sewer network design reads these from the project when its input has no [Loads]; or copy them in."]),
            new("Growth for the build-out phasing tool", ["Manhole", "Land use", "Area (ac)", "DU/ac", "Population", "Flow (gpm)", "PF", "Start year", "End year"], growthRows,
                [$"With the {y0:0} loads as its [Loads]. The build-out tool reads both from the project when its input has neither."]),
        };

        var summary = new List<string>
        {
            $"{basins.Count} basin(s), {pr.Parts.Sum(x => x.AreaAc):0.#} ac: {all0.Edu:0} EDU and {all0.Pop:0} people in {y0:0}, {all1.Edu:0} EDU and {all1.Pop:0} people at build-out ({y1:0}).",
            $"Service area flow: Qave {all0.Qave:0.#} → {all1.Qave:0.#} gpm, Qpeak {all0.Qpeak:0.#} → {all1.Qpeak:0.#} gpm ({all1.Qpeak * 1440 / 1e6:0.###} MGD) at build-out.",
        };
        var typical = pr.Parts.Select(x => x.Zone.Zone).Where(z => !Confirmed.Contains(z)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!p.HasSection("Zoning") && typical.Count > 0)
            msgs.Add(CalcMessage.Warning("W-SV-003", $"{string.Join(", ", typical)}: typical densities, not confirmed; set each district's DU/ac from the zoning ordinance or the future land use plan under [Zoning] (LDR 5, MDR 25, HDR 40 and PF 1/3 DU/ac are the confirmed defaults)."));
        msgs.Add(CalcMessage.Info("I-SV-001", $"IDCM §3.12.2: residential Qave = QP·PH·DU·A/1440 with QP {pr.Gpcd:0} gpcd and PH {pr.Pph:0.##}; commercial and industrial {pr.ComRate:0.##}{(Math.Abs(pr.IndRate - pr.ComRate) > 1e-9 ? $" / {pr.IndRate:0.##}" : "")} gpm/ac, public {pr.PubRate:0.##} gpm/ac. Zones with their own rate go to the network as Flow loads with the land use's PF and no reduction factor."));
        msgs.Add(CalcMessage.Info("I-SV-002", "No infiltration or inflow is included (IDCM gives none); add it in the network design (infiltration, inflow) or with the wet-weather tool."));

        var file = Encoding.UTF8.GetBytes($"# Sanitary service area loads ({ToolId}).\n# For the sanitary sewer network design ({pr.LoadsYear:0}):\n{loads}\n# For the build-out phasing tool (base year {y0:0}, growth to {y1:0}):\n{buildout}");
        return new ToolResult(title, summary, tables, msgs)
        {
            Charts = [new("Service area projection", "Year", "EDU / Qpeak (gpm)", [new("EDU", chartEdu), new("Qpeak (gpm)", chartPeak, true)])],
            Files = [new ToolFile("service-area-loads.txt", "Load tables for the sanitary network design and the build-out tool", file)],
        };
    }

    private static SanitaryLandUse? ParseUse(string s) => s.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "") switch
    {
        "residential" or "res" or "singlefamily" or "sf" => SanitaryLandUse.Residential,
        "multifamily" or "mf" => SanitaryLandUse.MultiFamily,
        "commercial" or "com" => SanitaryLandUse.Commercial,
        "industrial" or "ind" => SanitaryLandUse.Industrial,
        "public" or "pub" or "institutional" => SanitaryLandUse.Public,
        _ => null,
    };

    private static string UseName(SanitaryLandUse u) => u == SanitaryLandUse.MultiFamily ? "Multi-family" : u.ToString();

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
