# Sewer acceptance tests

Tool id `sewer-acceptance-tests` (free, U.S. units). Gives the pass criteria for the acceptance tests of a new gravity
sanitary sewer and, when field readings are entered, judges each test pass or fail: the low-pressure air test (ASTM
F1417), the manhole vacuum test (ASTM C1244), the deflection (mandrel) test of flexible pipe, and the hydrostatic
exfiltration or infiltration test. Rapid City IDCM §3.12 sets no test criteria; it adopts Ten States Standards
(§3.3.2), whose §33.85 (deflection), §33.93–33.95 (leakage: water or low-pressure air) and §34.7 (manhole
watertightness) call for these tests. The City's standard specifications govern where they differ.

## Input

Keys: `air test pressure` (3.5 psig), `air pressure drop` (1.0 psi; 0.5 allowed), `air loss rate` (0.0015
ft³/min/ft²), `air max area` (625 ft²), `max test pressure` (9.0 psig), `vacuum` (10 in. Hg), `vacuum drop` (1 in. Hg),
`allowed deflection` (5 %), `leakage allowance` (100 gal per inch of diameter per mile per day), `minimum head` (2 ft).

Sections (give any of them):
- `[Air test]` Section, Diameter (in), Length (ft), Groundwater (ft above the invert), Measured (s). Rows with the same
  section name are tested together (a main with its service lines).
- `[Vacuum test]` Manhole, Diameter (in), Depth (ft), Measured (s), Required (s) (optional, overrides the table).
- `[Deflection]` Section, Pipe (SDR35, SDR26 or a description), Nominal (in), OD (in), Min wall (in), Base ID (in).
  SDR35 and SDR26 at 4–15 in. need only the nominal size (ASTM D3034 ODs and tolerances are built in).
- `[Exfiltration]` Section, Diameter (in), Length (ft), Duration (h), Head (ft), Riser diameter (in), Measured loss
  (gal).

## Method

- **Air test (F1417).** T = 0.085·D·K/q with K = 0.000419·D·L, not less than 1, q = 0.0015 ft³/min/ft², for a 1.0
  psi drop; half that for 0.5 psi. Written in its general form T = 4.08·ΣV / (q·min(ΣA, 625 ft²)) so that a section
  with several diameters is one test (V pipe volume, A internal surface; K = 1 is A = 625 ft²). Start pressure =
  3.5 psig + 0.433 psi per ft of groundwater above the invert. The reference table lists, for each diameter, the
  minimum time, the length at which it stops governing, and the time per foot beyond it.
- **Manhole vacuum (C1244).** Draw 10 in. Hg, close the valve, time the fall to 9 in. Hg. Minimum times from C1244
  Table 1 for 48, 60 and 72 in. manholes; depths between rows use the next deeper row, and past 30 ft the table's
  increment (5, 6.5 and 8 s per 2 ft) is added for each 2 ft or part. Diameters between columns are interpolated.
- **Mandrel.** Mandrel OD = (1 − allowed deflection) × base ID. Base ID = average ID − √(A² + (0.12·t)²), average ID =
  OD − 2 × 1.06·t (t minimum wall, A OD tolerance). The 7.5 % mandrel is listed too because many pipe makers publish
  it.
- **Exfiltration/infiltration.** Allowed = 100 gal × D (in.) × L (mi) per day, prorated to the test duration; the
  allowed drop in a riser or manhole = allowed volume / riser area. At least 2 ft of positive head (Ten States §33.94).

Worked checks (sample):
- 8 in. × 350 ft: A = π × 0.667 × 350 = 733 ft² > 625, so V = 122.2 ft³ and T = 4.08 × 122.2 / (0.0015 × 625) =
  532 s (8:52). Published F1417 tables: 8 in. minimum 7:34 up to 298 ft, then 1.520 s/ft × 350 = 532 s.
- 8 in. × 400 ft plus 6 in. × 240 ft together: V = 139.6 + 47.1 = 186.7 ft³, A = 1,215 ft², T = 813 s.
- 48 in. manhole 13.2 ft deep: the 14 ft row, 35 s.
- 8 in. SDR35: t = 8.400/35 = 0.240 in.; average ID 7.891 in.; base ID 7.891 − √(0.012² + 0.0288²) = 7.860 in.;
  5 % mandrel 7.467 in. (7.5 % mandrel 7.27 in., published as 7.28 in.).
- 18 in. × 360 ft: 100 × 18 × 360/5280 = 122.7 gal/day; in 2 h 10.2 gal; in a 48 in. manhole 1.31 in. of drop.

## Decisions

- **D-810** Criteria source. The IDCM is silent on acceptance testing, so the Ten States Standards it adopts are
  used: §33.85 (5 % deflection, at least 30 days after final backfill, no mechanical pulling device), §33.94 (100
  gpd/in-mi, 2 ft minimum head), §33.95 (F1417 for plastic pipe, C828 for clay, C924 for concrete; other materials
  by procedures the reviewing agency approves) and §34.7 (C1244 for concrete manholes), checked against the 2014
  text on 2026-11-30. SD DANR §II.F.7–8 has the same 5 % deflection after 30 days but allows 200 gpd/in-mi; the
  Ten States 100 is the more stringent and is used (Kyle, 2026-11-30). Only the F1417 time is built in for air
  tests; the other materials are noted.
- **D-811** F1417 times are computed, not looked up, from the standard's formula written in volume/area form so mixed
  diameters combine. Published tables round up to the next second and use the rounded K constant 0.000419; results
  agree within 0.1 %. The 0.433 psi/ft groundwater adjustment uses groundwater above the invert, and test pressures
  above 9.0 psig are flagged for a water test instead (a common specification limit; an input).
- **D-812** C1244 Table 1 times are built in for 48, 60 and 72 in. (Rapid City's minimum manhole is 48 in.). They
  were entered from the published table and should be checked against the edition the specification cites; any
  manhole can be given its own time in the Required (s) column. Depths round up to the next row; diameters outside
  48–72 in. are extrapolated and flagged (W-AT-003).
- **D-813** Mandrel base ID. Where the pipe maker's base ID is not given, it is computed from ASTM D3034 dimensions
  (OD and OD tolerance built in for 4–15 in.; minimum wall = OD/SDR) as average ID less the √(A² + (0.12·t)²)
  tolerance package (out-of-roundness is left out). For other pipe give the OD and minimum wall (tolerance taken as
  0.15 % of OD) or, better, the base ID from the maker. The mandrel shape (odd number of legs, 9 or more; contact
  length at least the nominal size) is common specification practice, not a Ten States requirement.
- **D-814** Exfiltration allowance is for the pipe only (Ten States states it per section of the system); manhole
  leakage is tested by vacuum. The head is checked against the 2 ft minimum but not against a maximum.

## Messages

| Code | Meaning |
|---|---|
| E-AT-001 | SI project |
| E-AT-002 | A setting is out of range |
| E-AT-003 | A row value is out of range |
| E-AT-004 | No test section given |
| W-AT-001 | Air test reading fails (pressure fell too fast) |
| W-AT-002 | Groundwater pushes the air test pressure above the maximum |
| W-AT-003 | Manhole diameter outside the built-in C1244 table (time extrapolated) |
| W-AT-004 | Vacuum test reading fails |
| W-AT-005 | Not enough pipe data for a mandrel size |
| W-AT-006 | Exfiltration head below 2 ft |
| W-AT-007 | Exfiltration loss above the allowance |
| I-AT-001, 002 | Criteria source; C1244 table check |
