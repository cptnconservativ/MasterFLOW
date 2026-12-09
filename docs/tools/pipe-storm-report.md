# Pipe report by storm (2-, 10-, 100-yr side by side)

Tool id `pipe-storm-report` (Storm sewer design). It solves the selected storm network once for each storm and reports
**every closed conduit on its own table**, the storms side by side, so each pipe can be read and checked in one place.
Every storm is solved by the same HGL/EGL solver as the Storm networks window (D-940).

## Input

| Key | Default | Meaning |
|---|---|---|
| `storms` | `2, 10, 100` (or the storm columns of the flow tables) | Return periods in years, at most 8 |
| `design storm` | 10 when listed | Its column is marked "(design)"; its criteria misses are warnings |
| `minimum velocity storm` | the smallest storm | The minimum-velocity criterion is checked at this storm only (IDCM §4.6.2(3)a: 2-yr) |
| `flows` | `table` when a flow table is given, else `rational` | Where each storm's flows come from (below) |

Flows:

* `rational`: the project's **Rational method** input (`rational-rapid-city`, saved with the project), run once per
  storm with `design storm` = `minor storm` = that storm, so C and i are those of the storm (IDCM §4.2) and tc is
  accumulated through the pipes exactly as that tool does. To use other basins, paste a rational input between
  `[Rational input]` and `[End rational input]`.
* `table`: `[Pipe flows]` (Pipe, then one column per storm such as `2-yr`) and/or `[Structure inflows]` (Structure,
  then one column per storm). A pipe with no Q for a storm carries the sum of that storm's inflows upstream. The
  network's own flows are not used.
* `network`: the network's minor flows (its minor storm name) and design flows, two columns.

`[Tailwater]` (Storm, Tailwater) sets an elevation, or `free`, `crown` or `hec22`, for a storm; other storms keep the
network's rule.

## Output

* **Summary by pipe**: one row per pipe and storm: Q, full-flow capacity, Q/Qfull, V max, HGL at the upstream end,
  rim − HGL at the upstream structure, and status (OK, or the criteria missed).
* **Pipe <name>** (one table per pipe; title gives from → to, size, material, length, slope, n): Q, full-flow capacity,
  Q/Qfull, normal and critical depth, regime, mean velocity at normal depth, flow condition, depth and velocity at both
  ends, HGL and EGL at both ends, HGL − crown at both ends, friction loss, structure loss hj at the upstream structure,
  rim − HGL and rim − EGL there, surcharged yes/no, hydraulic jump station, and the checks. The last column gives the
  criterion (Rapid City IDCM 2012 §4.6 when the network uses that set).
* **HGL by structure**: rim, then HGL and rim − HGL for each storm.
* Charts: the HGL of every storm along the longest path (with rim, invert and crown), and Q of every storm against
  full-flow capacity by pipe.

The HTML and PDF reports print every table; the Excel workbook has one sheet per table (one per pipe).

Checks per storm: maximum velocity, minimum velocity (minimum velocity storm only), HGL and EGL clearance at the upstream
structure, surcharge (when the criteria require open-channel flow) and supercritical slope. They are shown for every
storm. Misses at the design and minimum-velocity storms are warnings (W-PS-002); at other storms they are information
(I-PS-006), since the criteria are set for the design storm.

## Messages

* Errors: E-PS-001 no network; E-PS-002 unknown `flows`; E-PS-003 bad storm list or storm column; E-PS-004 no
  rational input; E-PS-005 the rational method failed or reached no pipe; E-PS-006 no flow table; E-PS-007 bad
  tailwater; E-PS-008 no storm solved; E-PS-009 unknown or repeated pipe or structure; E-PS-010 bad flow.
* Warnings: W-PS-001 a storm did not solve; W-PS-002 criteria missed at the design or minimum-velocity storm;
  W-PS-003 tailwater for a storm not reported; W-PS-004 a flow table lacks a storm column; W-PS-005 the design or
  minimum velocity storm is not reported.
* Information: I-PS-001 to I-PS-006.

## Validation

`tests/MasterFlow.IntegrationTests/PipeStormReportTests.cs`: the 10-yr column equals the Storm networks solver for the
same flows (Q, HGL, EGL, rim − HGL); rational flows equal the Rational method tool's routed Q for each storm; structure
inflows accumulate; minimum velocity is flagged only at its storm; tailwater per storm; network flows; SI units; every
error; HTML, PDF and workbook output.
