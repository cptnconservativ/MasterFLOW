# Grease and sand/oil interceptors

Tool id `interceptor-sizing` (free, U.S. units). Sizes pretreatment ahead of the building sewer: the grease
interceptor for a food service establishment and the sand/oil separator for a garage, service area or vehicle wash.
Rapid City IDCM (2012) §3.15.6 designs sewer service lines by the currently adopted plumbing code and sets no
interceptor criteria of its own, so the code is an input: `SD` (default, the South Dakota State Plumbing Code,
ARSD 20:54, which adopts the UPC), `UPC` or `IPC`.

## Input

Keys: `code` (SD), `drain time` (1 min), `fill factor` (0.75), `meals per peak hour` or `seats` with `meals per seat`
(1), `dishwasher` (yes), `disposer` (no), `single service` (no), `hours of operation` (8), `minimum volume` (gal, the
utility's FOG program minimum), `drained area` (ft²), `wash flow` (gpm), `wash detention` (10 min), and to check what
is shown on the plans `provided volume` (gal), `provided rating` (gpm) and `provided oil separator` (gal).

`[Fixtures]`: Fixture, Count, Trap (in), DFU, L (in), W (in), D (in), Compartments. DFU overrides the trap size; the
dimensions are for fixtures that hold water (sinks), for the hydromechanical sizing.

## Method

- Fixture units: the DFU given, or by trap size (UPC Table 702.2(1), fixtures not listed: 1¼ in. 1, 1½ in. 3, 2 in. 4,
  3 in. 6, 4 in. 8).
- Gravity grease interceptor, UPC: the liquid volume for the total DFU from Table 1014.3.6 (8 DFU 500 gal … 2,640 DFU
  15,000 gal; the next larger row governs).
- Gravity grease interceptor, meal method: meals per peak hour × waste flow (6 gal per meal with a dishwasher, 5
  without, 2 for single service, plus 1 with a food waste disposer) × retention (2.5 h, 1.5 h single service) ×
  storage factor (1 per 8 h of operation, 1 to 3; 1.5 single service).
- The larger gravity volume, and the utility minimum, governs.
- Hydromechanical interceptor (PDI-G101): flow = Σ compartment volume (L·W·D/231 gal) × fill factor / drain time; the
  next standard rating (4 to 100 gpm) with a grease capacity of 2 lb per gpm.
- Oil separator: by drained area, 6 ft³ for the first 100 ft² plus 1 ft³ per additional 100 ft² (IPC §1003.4.2.2);
  by vehicle wash flow × detention; the larger governs. 2 ft deep below the outlet invert with an 18 in. water seal
  (§1003.4.2.1).

Worked check (sample): DFU 4 + 2 × 3 + 4 + 6 + 4 × 4 = 36 → 1,250 gal (Table 1014.3.6, 35 < 36 ≤ 90). Meals 120 × 6 ×
2.5 × 12/8 = 2,700 gal, which governs over the 1,000 gal minimum. Sinks 20 × 20 × 12 × 3 / 231 = 62.3 gal + 2 × 16 ×
16 × 10 / 231 = 22.2 gal; × 0.75 / 1 min = 63.4 gpm → 75 gpm unit, 150 lb. Oil separator 6 + 1,700/100 = 23 ft³ =
172 gal.

## Decisions

- **D-890** The IDCM names no plumbing code. Kyle (2026-11-29): use the State of South Dakota plumbing code. That code
  (ARSD 20:54) adopts the Uniform Plumbing Code with state amendments, so `SD` (the default) uses the UPC tables; `UPC`
  and `IPC` stay selectable for work elsewhere.
- **D-891** UPC Table 1014.3.6 and Table 702.2(1) values were entered from the code as recalled, not checked against
  the adopted edition's printed table. Check them before relying on a final size.
- **D-892** The meal method factors are the long-standing UPC Appendix H values (older editions); it is shown beside
  the DFU table and the larger governs, because many FOG programs still size by meals.
- **D-893** Hydromechanical units by PDI-G101 fixture volume with a 1 minute drain (2 minutes is allowed by input) and
  75 % fill. The IPC (§1003.3.5) points to ASME A112.14.3 and PDI-G101 for these units.
- **D-894** A food waste disposer is not allowed to discharge to a grease interceptor under the IPC (§1003.3.2) and
  most FOG programs; it is flagged (W-GI-005) and its 1 gal per meal is still added if entered.
- **D-895** The UPC requires a listed oil interceptor (§1017) without a volume rule, so the IPC drained-area rule sizes
  the separator under both codes (I-GI-005). The 10 min wash detention is a MasterFlow default.

## Messages

| Code | Meaning |
|---|---|
| E-GI-001 | SI project |
| E-GI-002 | Nothing to size |
| E-GI-003 | A value is out of range, or the code is not SD, UPC or IPC |
| E-GI-004 | Fixture row: count, trap, DFU or dimensions |
| W-GI-001 | DFU beyond UPC Table 1014.3.6 |
| W-GI-002 | Hydromechanical flow above 100 gpm |
| W-GI-003 | Interceptor provided is smaller than required |
| W-GI-004 | Oil separator provided is smaller than required |
| W-GI-005 | Food waste disposer to the grease interceptor |
| I-GI-001 … 005 | Plumbing code and FOG program govern; IPC has no gravity table; maintenance; wash detention; UPC oil interceptors |
