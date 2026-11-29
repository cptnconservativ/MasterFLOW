using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Grease interceptors and sand/oil separators for a building sewer. Gravity grease interceptors by drainage fixture
/// units (UPC Table 1014.3.6) and by the meal-count method (meals per peak hour × waste flow × retention × storage
/// factor); hydromechanical grease interceptors by the fixture volume method (PDI-G101: compartment volume × fill
/// factor / drain time, rated flow and 2 lb of grease capacity per gpm); oil separators for garages and service areas
/// by drained area (IPC §1003.4.2.2: 6 ft³ for the first 100 ft² plus 1 ft³ per 100 ft²) and, for vehicle washing, by
/// flow × detention. Rapid City IDCM §3.15.6 sends service lines to the currently adopted plumbing code, so the code
/// edition is an input.
/// </summary>
public sealed class InterceptorSizingTool : IDesignTool
{
    public string Id => "interceptor-sizing";
    public string Name => "Grease and sand/oil interceptors";
    public string Description => "Grease interceptor and sand/oil separator sizing checked against the plumbing code (Rapid City IDCM §3.15.6; South Dakota State Plumbing Code, UPC based, by default): gravity grease interceptor volume by drainage fixture units (UPC Table 1014.3.6) and by meals per peak hour × waste flow × retention × storage factor, hydromechanical interceptor flow rating by fixture volume (PDI-G101, 75 % fill, 1 or 2 minute drain) with 2 lb grease capacity per gpm, and oil separators by drained area (IPC §1003.4.2.2) or vehicle wash flow × detention.";
    public bool UsesNetwork => false;

    private const double GalPerFt3 = 7.48052;

    /// <summary>UPC Table 1014.3.6, gravity grease interceptors: drainage fixture units up to → liquid volume (gal).</summary>
    public static readonly (int Dfu, double Gal)[] UpcGravity =
    [
        (8, 500), (21, 750), (35, 1000), (90, 1250), (172, 1500), (216, 2000), (307, 2500), (342, 3000), (428, 4000), (576, 5000), (720, 7500), (2112, 10000), (2640, 15000),
    ];

    /// <summary>Standard hydromechanical grease interceptor flow ratings (gpm, PDI-G101 / ASME A112.14.3 sizes).</summary>
    public static readonly double[] HgiRatings = [4, 7, 10, 15, 20, 25, 35, 50, 75, 100];

    /// <summary>Drainage fixture units for a fixture by its trap size (in.), UPC Table 702.2(1) for fixtures not listed: 1¼→1, 1½→3, 2→4, 3→6, 4→8.</summary>
    public static double? DfuByTrap(double trapIn) => trapIn switch
    {
        <= 1.25 + 1e-9 => 1,
        <= 1.5 + 1e-9 => 3,
        <= 2 + 1e-9 => 4,
        <= 3 + 1e-9 => 6,
        <= 4 + 1e-9 => 8,
        _ => null,
    };

    /// <summary>UPC gravity grease interceptor volume (gal) for <paramref name="dfu"/> fixture units; null above the table.</summary>
    public static double? UpcVolume(double dfu)
    {
        foreach (var (d, g) in UpcGravity) if (dfu <= d + 1e-9) return g;
        return null;
    }

    /// <summary>Storage factor of the meal method: 1 for 8 h of operation, 2 for 16 h, 3 for 24 h, straight lines between (no less than 1).</summary>
    public static double StorageFactor(double hours) => Math.Max(1, Math.Min(3, hours / 8));

    /// <summary>Oil separator volume (ft³) by drained area (ft²): 6 ft³ for the first 100 ft² plus 1 ft³ for each additional 100 ft² (IPC §1003.4.2.2).</summary>
    public static double OilSeparatorFt3(double areaFt2) => areaFt2 <= 0 ? 0 : 6 + Math.Max(0, areaFt2 - 100) / 100;

    public string SampleInput(DesignToolContext context) => """
        # Grease and sand/oil interceptors for a restaurant with a two-bay service garage. U.S. units: in., gal, gpm, ft².
        # Fixtures: give DFU, or the trap size (in.) for the fixture units by trap. L, W, D (in.) and compartments size a
        # hydromechanical interceptor by fixture volume; leave them blank for fixtures that do not hold water (floor drains).
        code = SD                   # SD (South Dakota State Plumbing Code, UPC based), UPC or IPC
        drain time = 1              # min, PDI-G101 drainage period (1 or 2)
        fill factor = 0.75          # share of the compartment volume that drains
        meals per peak hour = 120
        dishwasher = yes
        disposer = no               # food waste disposer discharging to the interceptor
        single service = no         # paper plates, no dishwashing
        hours of operation = 12
        minimum volume = 1000       # gal, the sewer utility's FOG program minimum (blank if none)
        drained area = 1800         # ft², garage floor draining to the oil separator
        wash flow = 0               # gpm of vehicle washing (0 for none)

        [Fixtures]
        Fixture	Count	Trap (in)	DFU	L (in)	W (in)	D (in)	Compartments
        Three-compartment sink	1	2		20	20	12	3
        Prep sink	2	1.5		16	16	10	1
        Dish machine	1	2
        Mop sink	1	3
        Floor drain	4	2
        """;

    public ToolResult Run(string input, DesignToolContext context)
    {
        const string title = "Grease and sand/oil interceptors";
        if (context.Units == UnitSystem.SI)
            return ToolResult.Failed(title, CalcMessage.Error("E-GI-001", "The interceptor tool works in U.S. units (in., gal, gpm, ft²); switch the project to U.S. units."));
        var p = ToolInput.Parse(input);
        var msgs = new List<CalcMessage>();
        string code = (p.Text("code") ?? "SD").ToUpperInvariant();
        if (code is "SOUTH DAKOTA" or "SDPC" or "ARSD") code = "SD";
        if (code is not ("SD" or "UPC" or "IPC")) msgs.Add(CalcMessage.Error("E-GI-003", $"code \"{p.Text("code")}\" is not SD, UPC or IPC."));
        bool upc = code is "SD" or "UPC";
        string codeName = code == "SD" ? "South Dakota State Plumbing Code (ARSD 20:54, adopts the UPC)" : code;
        double drain = p.Number("drain time", 1), fill = p.Number("fill factor", 0.75);
        double? meals = p.OptionalNumber("meals per peak hour"), seats = p.OptionalNumber("seats");
        double turnover = p.Number("meals per seat", 1.0);
        bool dish = p.Flag("dishwasher", true), disposer = p.Flag("disposer", false), single = p.Flag("single service", false);
        double hours = p.Number("hours of operation", 8);
        double? minVol = p.OptionalNumber("minimum volume"), area = p.OptionalNumber("drained area"), wash = p.OptionalNumber("wash flow");
        double washDet = p.Number("wash detention", 10);
        double? givenGal = p.OptionalNumber("provided volume"), givenHgi = p.OptionalNumber("provided rating"), givenOil = p.OptionalNumber("provided oil separator");

        if (!(drain > 0) || !(fill > 0 && fill <= 1) || meals is < 0 || seats is < 0 || !(turnover > 0) || !(hours > 0 && hours <= 24) || minVol is < 0 || area is < 0 || wash is < 0
            || !(washDet > 0) || givenGal is <= 0 || givenHgi is <= 0 || givenOil is <= 0)
            msgs.Add(CalcMessage.Error("E-GI-003", "Drain time, meals per seat and wash detention must be above zero, fill factor 0–1, hours 0–24, meals, seats, areas and flows zero or more."));

        var fixtures = new List<(string Name, int Count, double Dfu, double? Gal)>();
        foreach (var r in p.Rows("Fixtures"))
        {
            string name = r.Length > 0 && r[0].Length > 0 ? r[0] : $"Fixture {fixtures.Count + 1}";
            double? cnt = p.Cell(r, 1, "count", name), trap = p.Cell(r, 2, "trap", name), dfu = p.Cell(r, 3, "DFU", name);
            double? l = p.Cell(r, 4, "L", name), w = p.Cell(r, 5, "W", name), d = p.Cell(r, 6, "D", name), comp = p.Cell(r, 7, "compartments", name);
            if (cnt is not > 0 || cnt != Math.Floor(cnt.Value)) { msgs.Add(CalcMessage.Error("E-GI-004", $"{name}: count must be a whole number above zero.")); continue; }
            if (dfu is < 0 || trap is <= 0 || l is <= 0 || w is <= 0 || d is <= 0 || comp is <= 0) { msgs.Add(CalcMessage.Error("E-GI-004", $"{name}: trap, DFU, dimensions and compartments must be above zero.")); continue; }
            double? u = dfu ?? (trap is { } t ? DfuByTrap(t) : null);
            if (u is null) { msgs.Add(CalcMessage.Error("E-GI-004", $"{name}: give the DFU, or a trap size of 4 in. or less.")); continue; }
            double? gal = l is { } a && w is { } b && d is { } c ? a * b * c * (comp ?? 1) / 231 : null;
            if ((l ?? w ?? d) is not null && gal is null) { msgs.Add(CalcMessage.Error("E-GI-004", $"{name}: give all of L, W and D, or none.")); continue; }
            fixtures.Add((name, (int)cnt.Value, u.Value, gal));
        }
        bool sizeOil = area is > 0 || wash is > 0;
        if (fixtures.Count == 0 && meals is null && seats is null && !sizeOil && !msgs.Any(m => m.Code == "E-GI-004"))
            msgs.Add(CalcMessage.Error("E-GI-002", "Nothing to size: give kitchen fixtures under [Fixtures], meals per peak hour (or seats), or a drained area / wash flow for an oil separator."));
        msgs.InsertRange(0, p.Errors);
        if (msgs.Any(m => m.Severity == MessageSeverity.Error)) return new(title, [], [], msgs);

        var summary = new List<string>();
        var tables = new List<ToolTable>();
        var sizeRows = new List<IReadOnlyList<object?>>();
        double required = 0;

        // Fixtures: DFU and drainage volume.
        double dfuTotal = fixtures.Sum(f => f.Count * f.Dfu);
        double volTotal = fixtures.Sum(f => f.Count * (f.Gal ?? 0));
        if (fixtures.Count > 0)
        {
            var fx = fixtures.Select(f => (IReadOnlyList<object?>)[f.Name, f.Count, f.Dfu, f.Count * f.Dfu, f.Gal is { } g ? R(g, 1) : null, f.Gal is { } g2 ? R(f.Count * g2 * fill, 1) : null]).ToList();
            fx.Add(["Total", fixtures.Sum(f => f.Count), null, R(dfuTotal, 1), R(volTotal, 1), R(volTotal * fill, 1)]);
            tables.Add(new ToolTable("Kitchen fixtures", ["Fixture", "Count", "DFU each", "DFU", "Volume each (gal)", $"Drainage at {fill:G2} fill (gal)"], fx,
                ["DFU from the table, or by trap size (UPC Table 702.2(1): 1¼ in. 1, 1½ in. 3, 2 in. 4, 3 in. 6, 4 in. 8). Volume = L × W × D × compartments / 231."]));
        }

        // Gravity grease interceptor by DFU (UPC).
        double? byDfu = null;
        if (fixtures.Count > 0 && upc)
        {
            byDfu = UpcVolume(dfuTotal);
            if (byDfu is null) msgs.Add(CalcMessage.Warning("W-GI-001", $"{dfuTotal:G4} DFU is beyond UPC Table 1014.3.6 (2,640 DFU, 15,000 gal); use more than one interceptor or the meal method."));
            else { required = Math.Max(required, byDfu.Value); sizeRows.Add(["Gravity interceptor by fixture units (UPC Table 1014.3.6)", $"{dfuTotal:G4} DFU", byDfu.Value]); }
        }

        // Meal method.
        double? byMeals = null;
        double mph = meals ?? (seats is { } s ? s * turnover : 0);
        if (mph > 0)
        {
            double flow = single ? 2 : dish ? 6 : 5;
            if (disposer) flow += 1;
            double retention = single ? 1.5 : 2.5;
            double sf = single ? 1.5 : StorageFactor(hours);
            byMeals = mph * flow * retention * sf;
            required = Math.Max(required, byMeals.Value);
            sizeRows.Add(["Gravity interceptor by meals (meals × waste flow × retention × storage factor)", $"{mph:G4} × {flow:G2} gal × {retention:G2} h × {sf:G3}", R(byMeals.Value, 0)]);
            tables.Add(new ToolTable("Meal method", ["Item", "Value"],
            [
                ["Meals per peak hour", R(mph, 1)], ["Waste flow (gal per meal)", flow], ["Retention time (h)", retention], ["Storage factor", R(sf, 3)], ["Liquid volume (gal)", R(byMeals.Value, 0)],
            ], [$"Waste flow 6 gal/meal with a dishwasher, 5 without, 2 single service, +1 with a food waste disposer; retention 2.5 h (1.5 h single service); storage factor 1 per 8 h of operation ({hours:G3} h), 1.5 single service."]));
        }
        if (minVol is > 0 && (byDfu is not null || byMeals is not null))
        {
            sizeRows.Add(["Utility minimum", "", minVol.Value]);
            required = Math.Max(required, minVol.Value);
        }

        // Hydromechanical interceptor by fixture volume (PDI-G101).
        double hgiFlow = volTotal * fill / drain;
        double? hgi = null;
        if (volTotal > 0)
        {
            hgi = HgiRatings.Cast<double?>().FirstOrDefault(x => x >= hgiFlow - 1e-9);
            sizeRows.Add([$"Hydromechanical interceptor by fixture volume (PDI-G101, {drain:G2} min drain)", $"{volTotal * fill:F1} gal / {drain:G2} min = {hgiFlow:F1} gpm", hgi is { } h ? $"{h:G3} gpm, {2 * h:G3} lb grease" : "above 100 gpm"]);
            if (hgi is null) msgs.Add(CalcMessage.Warning("W-GI-002", $"{hgiFlow:F0} gpm is above the 100 gpm hydromechanical sizes; use a gravity grease interceptor."));
            if (givenHgi is { } gh && gh < hgiFlow - 1e-9) msgs.Add(CalcMessage.Warning("W-GI-003", $"The {gh:G3} gpm hydromechanical interceptor is rated below the {hgiFlow:F1} gpm the fixtures drain at."));
        }

        if (required > 0)
        {
            summary.Add($"Gravity grease interceptor: {required:N0} gal liquid volume ({string.Join("; ", new[] { byDfu is { } a ? $"{a:N0} gal by {dfuTotal:G4} DFU" : null, byMeals is { } b ? $"{b:N0} gal by meals" : null, minVol is > 0 ? $"utility minimum {minVol:N0} gal" : null }.Where(x => x is not null))}).");
            if (givenGal is { } gg && gg < required - 1e-9) msgs.Add(CalcMessage.Warning("W-GI-003", $"The {gg:N0} gal interceptor provided is smaller than the {required:N0} gal required."));
        }
        if (hgi is { } hh) summary.Add($"Hydromechanical alternative: {hgiFlow:F1} gpm drainage → {hh:G3} gpm rated unit with at least {2 * hh:G3} lb grease capacity.");
        if (fixtures.Count > 0 && !upc && byMeals is null)
            msgs.Add(CalcMessage.Info("I-GI-002", "The IPC sizes hydromechanical interceptors (§1003.3.5, PDI-G101 / ASME A112.14.3) but has no gravity interceptor table; give meals per peak hour, or the utility's sizing rule as the minimum volume."));

        // Oil separator.
        if (sizeOil)
        {
            double ft3Area = OilSeparatorFt3(area ?? 0);
            double galWash = (wash ?? 0) * washDet;
            double oil = Math.Max(ft3Area * GalPerFt3, galWash);
            var oilRows = new List<IReadOnlyList<object?>>();
            if (area is > 0) oilRows.Add(["By drained area (IPC §1003.4.2.2)", $"{area:N0} ft²: 6 + ({area:N0} − 100)/100 = {ft3Area:F1} ft³", R(ft3Area * GalPerFt3, 0)]);
            if (wash is > 0) oilRows.Add(["By vehicle wash flow × detention", $"{wash:G4} gpm × {washDet:G3} min", R(galWash, 0)]);
            oilRows.Add(["Required", "", R(oil, 0)]);
            tables.Add(new ToolTable("Sand/oil separator", ["Method", "Calculation", "Volume (gal)"], oilRows,
                ["IPC §1003.4.2.1: at least 2 ft deep below the invert of the discharge drain, with an 18 in. water seal on the outlet. A garage where vehicles are not serviced, washed or fueled needs none (§1003.4.2.2)."]));
            summary.Add($"Sand/oil separator: {oil:N0} gal ({oil / GalPerFt3:F1} ft³), 2 ft deep below the outlet invert with an 18 in. water seal.");
            if (givenOil is { } go && go < oil - 1e-9) msgs.Add(CalcMessage.Warning("W-GI-004", $"The {go:N0} gal oil separator provided is smaller than the {oil:N0} gal required."));
            if (upc) msgs.Add(CalcMessage.Info("I-GI-005", "The UPC requires a listed oil and flammable liquid interceptor (§1017) but gives no volume by drained area; the IPC §1003.4.2.2 rule is used here. Confirm the size with the code official."));
            if (wash is > 0) msgs.Add(CalcMessage.Info("I-GI-004", $"Vehicle wash detention {washDet:G3} min is a MasterFlow default; car washes usually also need a sand trap ahead of the separator and the utility's pretreatment approval."));
        }

        if (sizeRows.Count > 0) tables.Insert(Math.Min(tables.Count, fixtures.Count > 0 ? 1 : 0), new ToolTable("Grease interceptor sizing", ["Method", "Basis", "Size (gal or gpm)"], sizeRows,
            [$"Plumbing code: {codeName}{(upc ? "" : " (no gravity table; meal method and utility minimum shown)")}. The largest gravity volume governs."]));
        if (upc && fixtures.Count > 0)
            tables.Add(new ToolTable("UPC Table 1014.3.6 gravity grease interceptors", ["DFU up to", "Volume (gal)"], UpcGravity.Select(x => (IReadOnlyList<object?>)[x.Dfu, x.Gal]).ToList()));

        if (disposer) msgs.Add(CalcMessage.Warning("W-GI-005", "A food waste disposer must not discharge to a grease interceptor under most codes and FOG programs (IPC §1003.3.2); route it to the sanitary sewer through a solids interceptor, or remove it."));
        msgs.Add(CalcMessage.Info("I-GI-001", "Rapid City IDCM §3.15.6 designs service lines by the currently adopted plumbing code (the South Dakota State Plumbing Code, ARSD 20:54, which adopts the UPC with state amendments); the sewer utility's FOG program also governs. Toilets, urinals and other sanitary waste must not drain to a grease interceptor."));
        msgs.Add(CalcMessage.Info("I-GI-003", "Maintenance: pump a gravity interceptor when grease and solids reach 25 % of the liquid depth; give the hauler access to every compartment."));
        if (summary.Count == 0) summary.Add("No interceptor sized: give fixtures, meals, a drained area or a wash flow.");
        return new ToolResult(title, summary, tables, msgs);
    }

    private static double R(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) + 0.0 : double.NaN;
}
