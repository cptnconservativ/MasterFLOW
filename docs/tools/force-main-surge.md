# Force main surge and air valves

Tool id `force-main-surge` (free, U.S. units). Water hammer in a sewage force main when the running pumps trip on a
power failure, and where air release, air/vacuum and combination valves go along the profile, with their orifice sizes.
Ten States Standards (2014) §49.4 asks that the force main, reaction blocking and station piping withstand water hammer
and that surge valves, surge tanks or other means be evaluated; §49.2 puts air relief valves at high points and says
vacuum relief valves may be needed. The Rapid City IDCM asks for a water hammer and surge analysis for water booster and
well stations (§3.10.3, §3.10.4) but sets no surge criterion for lift stations (§3.13.3). The lift station tool's
Joukowsky line (`sanitary-lift-station`) is an upper bound for an instant stop; this tool follows the actual run-down.

## Input

Keys: `pumps running` (pumps that trip together, 1), `wet well level` (suction level at the trip), `discharge
elevation`, `force main diameter` (in., inside), `force main length` (ft; default the profile's length), `hazen C`
(120), `minor K`, `pipe material` (pvc, ductile iron, hdpe, steel) with `DR` or `wall thickness` (in.), or `wave
speed` (ft/s) directly; `modulus` (psi, overrides the material), `water bulk modulus` (319,000 psi), `pressure class`
and `surge allowance` (psi), `rated speed` (1,750 rpm), `efficiency` (0.65), `WR2` (lb·ft² per pump including the
motor; blank = Thorley estimate), `vapor pressure head` (0.8 ft absolute), `valve spacing` (2,640 ft), `flat slope`
(0.001), `vacuum differential` and `exhaust differential` (2 psi), `entrained air` (2 % of the pump flow), `orifice
coefficient` (0.7), `air valves` (`auto`, `listed` or `none`), `anti slam` (yes), `exhaust orifice` (in., overrides
both runs), `reaches` (default L/50, 20–200), `duration` (default the larger of 60 s and 20 L/a).

Tables: `[Pump curve]` Q (gpm) and head (ft) for one pump; `[Force main profile]` station and pipe elevation (centerline
or crown; the pump discharge is the first row); `[Air valves]` stations of valves the designer places (added to the
automatic ones, or the only ones with `air valves = listed`).

## Method

- Steady state: the operating point of the running pumps (same function as the lift station tool) against the static
  head to the discharge, or to the highest point of the profile when that is higher (no siphon credit, W-FS-006).
- Wave speed (Korteweg, thin wall, c1 = 1): a = √(K/ρ) / √(1 + (K/E)(D/e)), with D/e = DR − 2 from the DR. PVC DR18
  gives 1,312 ft/s; ductile iron about 4,000 ft/s.
- Transient: method of characteristics on a single pipe of uniform diameter, one node every L/n, Δt = Δx/a. Friction is
  a constant Darcy f equal to the Hazen-Williams plus minor losses at the steady flow. Upstream: the wet well level plus
  the pump head α²·H(Q/α) at speed ratio α, and an ideal check valve that closes on reverse flow. The speed falls by
  I·dω/dt = −T with T = α²·P(q/α)/ω0, the shaft power at the homologous flow, not less than 40 % of the rated power.
  Downstream: the discharge manhole at a fixed head.
- Column separation: discrete vapor cavity model. Where the head falls to the vapor head (absolute vapor pressure, with
  the atmosphere from the standard atmosphere at the pipe elevation) a cavity opens, and the column rejoins when it
  closes; the pressure rise at the collapse is part of the maximum envelope.
- Air valves in the transient: an air/vacuum or combination valve is an air pocket at its node (isothermal), filled
  through the large orifice when the pressure is below atmospheric and emptied through the large orifice (a standard
  valve) or the small orifice (an anti-slam valve) above it, by compressible orifice flow. Both runs are reported; the
  envelope table and chart use the anti-slam run unless `anti slam = no`. Air release valves are left out of the
  transient (they admit no air).
- Envelopes: maximum and minimum HGL and gauge pressure at every node without valves and with them, against the
  pressure class plus the surge allowance.

Air valve locations (AWWA M51 practice):

| Profile feature | Valve |
|---|---|
| High point (ascent to descent, or ascent to flat) | Combination |
| End of a flat run where a descent starts | Combination |
| Increase in downslope | Air/vacuum |
| Decrease in upslope | Air release |
| Start of a flat run after a descent, end of a flat run before an ascent | Air release |
| Runs longer than `valve spacing` between valves | Air release on ascents, combination on descents and flat runs |
| Low points, the discharge end | none |

Valve sizes: the large orifice passes the larger of the pipe's gravity drain flow on the steepest adjacent downslope
(Hazen-Williams full pipe, as for a pipe break or a drained line) at the vacuum differential, and the filling flow (the
pump flow) at the exhaust differential. The small orifice releases the entrained air (as free air) at the steady
operating pressure. Standard sizes are 1/2 to 12 in. large and 1/16 to 1/2 in. small.

Hand checks (tests): an instant stop on a level frictionless line gives the Joukowsky drop a·V/g at the pump within 3 %;
without a trip the steady state holds; heads never fall below vapor; Korteweg for PVC DR18.

## Decisions

- **D-780** Single pipe of one diameter and wave speed, pump trip of all running pumps with an ideal check valve and a
  fixed-head discharge. A changing diameter, several pumps tripping at different times, pump start-up and check valve
  slam need a full transient program; the tool says so (I-FS-003).
- **D-781** Wave speed by Korteweg with c1 = 1 (pipe free to move axially), as in AWWA M23 for PVC (a = 4,660/√(1 +
  K(DR − 2)/E) with K = 300,000 psi). K = 319,000 psi here gives 1,312 ft/s for DR18 against M23's 1,256 ft/s; both
  are inputs. Moduli: PVC 400,000, ductile iron 24,000,000, steel 30,000,000, HDPE 130,000 psi (short-term; enter the
  maker's value).
- **D-782** Pump and motor inertia from the maker's WR² when given; otherwise the Thorley correlations (pump
  0.03768·(P/N³)^0.9556, motor 0.0043·(P/N)^1.48 kg·m², P kW, N in 1,000 rpm), which are recalled and not checked
  against the published text; I-FS-001 asks for the maker's value. The shut-off power floor of 40 % of rated stands in
  for the unknown torque curve.
- **D-783** Air valve locations follow AWWA M51 (high points, grade breaks, ¼ to ½ mile spacing on long runs) as
  recalled; the manual's text was not available. Ten States §49.2 itself asks only for air relief at high points and
  vacuum relief where needed.
- **D-784** The standard air valve run expels air through the large orifice and the anti-slam run through the small
  orifice. The vapor cavity model is known to overpredict collapse pressures, so the standard-valve maximum is an upper
  bound; the comparison (W-FS-010) is the point: a sewage force main that separates needs anti-slam valves or another
  surge device, which a full transient analysis should confirm.

## Messages

| Code | Meaning |
|---|---|
| E-FS-001 | SI project |
| E-FS-002 | A required value is missing (levels, diameter, profile or length) |
| E-FS-003 | Pump curve missing or not falling with Q |
| E-FS-004 | Profile or air valve row invalid, stations not increasing |
| E-FS-005 | Values out of range, `air valves` not auto/listed/none |
| E-FS-006 | Unknown pipe material, or no DR / wall / wave speed |
| E-FS-007 | Shut-off head below the static head: nothing to trip |
| W-FS-001 | Column separation without air valves |
| W-FS-002 | Vapor cavities remain with the air valves |
| W-FS-003 | Transient pressure above the class plus surge allowance |
| W-FS-004 | Steady pressure above the class |
| W-FS-005 | Sub-atmospheric pressure and no air valves modeled |
| W-FS-006 | Force main high point above the discharge |
| W-FS-007 | Velocity outside 2–8 ft/s (Ten States §49.1) |
| W-FS-008 | Steady HGL below the pipe |
| W-FS-009 | Large orifice over 12 in. |
| W-FS-010 | Standard valves slam: specify anti-slam valves |
| I-FS-001 … 004 | WR² estimate; valve practice; method; run limits |
