# Water main and sewer separation and crossings

Tool id `water-sewer-separation` (free, U.S. units). Checks every water main against every sanitary sewer, force main
and storm sewer by Ten States Standards, which Rapid City IDCM (2012) §3.9.12 and §3.12.13 adopt through the SDDENR
criteria, and works out the fixes for each failure at that spot.

## Input

- **Sewers from the project.** The saved Sanitary sewer network design comes in with its designed sizes and inverts
  (`include sanitary design = yes`). Its manholes need Northing/Easting: they come from the selected network when the
  design was made from one (a Civil 3D LandXML pipe network), or from a `[Manholes]` table here (Name, Northing,
  Easting). The project's pipe networks come in too (`include networks = yes`), each typed by its name (names with
  "san", "sewer" or "SS" are sanitary, "water" or "WM" water, "force" or "FM" force main, anything else storm) or under
  `[Networks]` (Name, Type: sanitary, force main, storm, water or skip). A Civil 3D water network exported to LandXML
  as a pipe network can therefore be checked without retyping it.
- **Lines entered here** under `[Lines]`: Name, Type (water, sanitary, force main, storm), Size (nominal in.),
  Northing, Easting, Elev, Ref (`invert`, `top` or `center`; default invert), Ground (finished grade, optional), and
  optionally OD (in.). One vertex per row; consecutive rows with the same name form a line.
- **Service lines** under `[Services]`: Lot, Horizontal (ft between the water and sewer service trenches), Sewer below
  water (in.), Rock (yes/no), Water casing (yes/no).
- Settings: `horizontal separation` (10 ft), `vertical separation` (18 in.), `manhole separation` (10 ft),
  `water pipe length` (20 ft), `encasement each side` (10 ft), `manhole OD` (5 ft), `include storm` (yes).

Outside diameters: ductile iron / PVC C900 for water mains and force mains (8 in. = 9.05 in.), PVC D3034 / F679 for
sanitary sewers (8 in. = 8.40 in.), RCP wall B (D + 2(D/12 + 1)) for storm sewers and sanitary sewers over 27 in.

## Checks

| Kind | Rule | Source |
|---|---|---|
| CLASH | The pipes overlap at a crossing | |
| VERTICAL | Less than 18 in. outside to outside at a crossing, water main above | Ten States §38.32; Water Works §8.8.3 |
| VERTICAL, WATER BELOW | Less than 18 in. with the water main below the sewer | same |
| WATER BELOW | 18 in. or more but the water main is below (allowed; above is preferred), sanitary and force mains only | same |
| HORIZONTAL | Closer than 10 ft edge to edge where the lines do not cross; worst spot per pair of lines, with the length that is too close | Ten States §38.31; Water Works §8.8.2 (storm) |
| THROUGH MANHOLE | A water main passes through or touches a sewer manhole or storm structure | Water Works §8.8 |
| MANHOLE | A water main within 10 ft of a sanitary manhole wall (the manhole is treated as part of the sewer) | Ten States §38.31 |
| Service lines | Separate trenches 10 ft apart; in rock only, by written exception, the sewer service 18 in. below and 12 in. beside the water service, or the water service in a watertight casing | IDCM §3.15.1 item 3 |

Every crossing is also listed with its angle, the water and sewer elevations, the clearance, the water main bury, and
the plan distance from each joint of a full length of water pipe centered on the crossing to the outside of the sewer
(Ten States §38.32 asks for both joints as far from the sewer as possible). Crossings flatter than 45° get a note.

## Fixes

Each finding lists fixes in the order to try them:

- **Crossing, water above:** raise the water main by the shortfall, with the resulting bury checked against IDCM
  §3.9.10 (6.0 ft for 12 in. and smaller, 5.5 ft to 18 in., 5.0 ft for 20 in. and larger, 15 ft maximum; insulation is
  not allowed in place of depth); or lower the sewer by the shortfall at the crossing, given as the drop of the
  segment's downstream end and the new slope (a crossing next to the upstream manhole says the upstream sewers drop
  too); a force main is lowered through the crossing with fittings.
- **Crossing, water below:** lower the water main (bury checked), or take it over the sewer (the raise and its bury).
- **When no move works:** encase one main in low-strength concrete (IDCM §3.12.13 item 2) for the length along the
  sewer that reaches 10 ft each side measured perpendicular to the water main (Ten States §38.33), or build the sewer
  of water main pipe pressure tested for watertightness (§38.33).
- **Side by side:** move apart by the shortfall; for gravity sewers, with the approving authority's agreement, a
  separate trench or undisturbed shelf with the water main bottom 18 in. above the sewer top (the tool says whether it
  already is, or how far to raise the water main and the bury that leaves); otherwise water-main-grade sewer pipe over
  the close run. Force mains get no separate-trench option.

Ground for the bury check is the entered Ground of the water main, otherwise the sewer manhole rims interpolated to
the crossing; without either the fix names the limits to check.

## Decisions

- **D-800** Ten States separation (10 ft, 18 in., water above, one full length centered, §38.33 alternatives) is the
  rule because IDCM §3.9.12 and §3.12.13 defer to SDDENR, which adopts Ten States; IDCM's own addition, concrete
  encasement where Ten States cannot be met at a crossing, is offered as the Rapid City fix. The Ten States wording was
  taken from MasterFlow's notes, not checked against a printed copy; the tool says so in its messages.
- **D-801** Distances are outside to outside from nominal outside diameters (tables above), and pipes are straight
  between vertices at centerline elevation, as the utility conflict finder does (D-270); bells and fittings are not
  modelled.
- **D-802** Near a crossing of the same two lines the pipes must come within 10 ft of each other; points within the
  separation (plus the two radii) of a crossing are left to the crossing check, so a crossing is not reported again as
  a side-by-side run.
- **D-803** Storm sewers are checked at the same 10 ft / 18 in. (Water Works §8.8.2 includes storm sewers); the
  "water below" note and the manhole distance apply only to sanitary sewers and force mains, but a water main through a
  storm structure is still a conflict.
- **D-804** The sewer-lowering fix keeps the upstream invert and drops the downstream end of the crossed segment,
  because a gravity sewer can usually be steepened downstream; the drop has to be carried through the sewers below, which
  the fix says. The tool does not re-run the sanitary design; change it there and run this check again.

## Messages

| Code | Meaning |
|---|---|
| E-WS-001 | SI project |
| E-WS-002 | A setting is out of range |
| E-WS-003 | `[Lines]` has no usable header |
| E-WS-004 | A `[Lines]` row is incomplete or unreadable |
| E-WS-005 | No water mains to check |
| E-WS-006 | A `[Services]` row is incomplete |
| W-WS-001 | The project's sanitary design has errors and was left out |
| W-WS-002 | Sewers left out because their manholes have no coordinates |
| W-WS-003 | A line with one vertex, or rows of a line not together |
| W-WS-004 | No sewers to check against |
| W-WS-005 | Physical conflicts (clash or water main through a manhole) |
| W-WS-006 | Separation shortfalls |
| W-WS-007 | Service lines that fail IDCM §3.15.1 |
| I-WS-001 … 003 | Sources; modelling assumptions; skewed crossing |

## Verification

`WaterSewerSeparationTests`: OD and bury tables; a short crossing by hand (0.563 ft clear, 0.937 ft short, the raise
and its 6.06 ft bury, the re-graded sewer slope, the 21 ft encasement); a crossing at exactly 18 in. passing; the bury
check refusing a raise; water below with and without room; a clash; side-by-side runs for a gravity sewer and a force
main and 10 ft passing; a crossing next to vertices not reported again; the joint distance at a 30° skew; the sanitary
design read from the project with `[Manholes]` coordinates, and a manhole too close; networks typed by name and under
`[Networks]`, with bury from the rims and a water main through a manhole; the service rules; bad input.
