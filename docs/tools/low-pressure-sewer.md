# Low-pressure grinder pump sewer

Tool id `low-pressure-sewer` (free, U.S. units). Designs a branched low-pressure sewer served by grinder pump units
under Rapid City IDCM (2012) §3.14.1 (pressure sewer systems), §3.15.7 (individual pumping stations) and §3.15.8
(pressure service lines). It produces the numbers §3.14.1 items 2 and 4e ask to be recorded for each lot: anticipated
flows, pumping rates, main sizing, friction and minor losses, maximum static and total dynamic head at each lot, and
the lowest elevation a grinder pump can be set.

## Input

Keys: `method` (`rational` or `probability`), `A` (0.5 gpm per unit) and `B` (20 gpm) for the rational method,
`persons per unit` (2.65) and `per capita flow` (100 gpd), `discharge elevation` (ft, required) and `discharge
pressure` (psi, 0 for a free discharge into a manhole), `C` (Hazen-Williams, 130), `minor loss allowance` (% of
friction, 10), `min velocity` (2.5 ft/s), `min main ID` (1.25 in.), `service length` (ft) and `service size` (in.
nominal, 1.25) or `service ID`, `pump below main` (3 ft, used where a reach gives no pump elevation), `pump down
volume` (gal per cycle), `net storage` and `overflow tank` (gal), `max operating pressure` (50 psig), `min pump flow`
(8 gpm), `cleanout spacing` (500 ft), `detention limit` (90 min), and either a `[Pump curve]` table (Head (ft), Flow
(gpm)) or a constant `pump flow` with `shutoff head`.

`[Reaches]`: Reach, Downstream (blank at the discharge), Length (ft), Up elev and Down elev (ft, the main at each end;
split a reach at every high point), Lots (units connected along the reach), Pump elev (ft, pump-off level of the
lowest unit on the reach), Size (in., optional; blank to size it), ID (in., optional, for a pipe not in the list).

## Method

- Units upstream N are summed down the tree. Design flow: rational Q = A·N + B (EPA 625/1-91/024), or probability
  Q = (pumps running at once) × (pump flow), with pumps at once from the semi-positive displacement grinder pump
  table 1→1, 2–3→2, 4–9→3, 10–18→4, 19–30→5, 31–50→6, 51–80→7, 81–113→8, then one more per 33 units. The probability
  pump flow is the curve flow at the mean lot TDH, iterated with the hydraulics.
- Sizes: PVC ASTM D2241 SDR 21 (PC 200) for 1¼ to 3 in., AWWA C900 DR 18 (PC 235) for 4 to 8 in. Each reach takes the
  largest size that still gives 2.5 ft/s at the design flow (least friction), never smaller than a reach upstream.
- Friction by Hazen-Williams, plus the minor loss allowance. The HGL starts at the discharge elevation plus the
  discharge pressure and is carried up every branch. A reach's HGL is never below its own pipe, so past a high point
  the line runs part full and gets no siphon credit.
- Lots: TDH of the lowest unit = HGL at the upstream end of its reach − pump elevation + service line loss at the pump
  flow (curve flow at that TDH, iterated). Maximum static head = the highest point between the reach and the discharge
  − pump elevation. Lowest pump elevation = HGL + service loss − 50 psig (115.3 ft).
- Checks: 2.5 ft/s in every reach (§3.14.1 4a), 1¼ in. minimum ID, operating pressure in the main and at each pump
  50 psig or less (4c), at least 8 gpm at 50 psig on the pump curve (4c), service velocity 3–10 ft/s (§3.15.8 item 4),
  pump cycle = fill + run ≤ 3 h at average flow (§3.15.7 item 6), net storage ≥ 50 gal (4d), overflow tank ≥ 500 gal
  (4m), pipe rating against the highest pump + shutoff head, and detention time at average flow.
- Appurtenances: flushing connection at each branch end (with an air release valve where the end is high), in-line
  cleanouts so none is more than 500 ft apart (4b), air release valves at high points, isolation valves at junctions.

Worked check (hand test): two 1,000 ft reaches of 2 in. SDR 21 (2.149 in. ID), 10 units each, rational method: 25 and
30 gpm. Hazen-Williams C 130: 30 gpm loses 4.73 × 1000 × 0.0668^1.852 / (130^1.852 × 0.1791^4.87) = 16.7 ft, 25 gpm
11.9 ft. HGL 116.7 ft at R-2 and 128.5 ft at R-1; the unit at 85 ft works against 43.5 ft TDH and can be set as low
as 128.5 − 115.3 = 13.2 ft.

## Decisions

- **D-880** Rapid City criteria are applied as printed: 1¼ in. minimum main ID and 2.5 ft/s "at all points in the
  system" (checked at the design flow of every reach), cleanouts 500 ft apart, 40–50 psig operating pressure (50 psig is
  the check), 8 gpm at 50 psig, 50 gal net storage, 500 gal overflow tank, service velocity 3–10 ft/s, pump cycle 3 h at
  100 gpcd. SDDENR Ch. III §R, which §3.14.1 item 3 adopts, was not available; its criteria are not checked.
- **D-881** Design flow. The IDCM sets none. The default is the rational method Q = 0.5·N + 20 gpm (EPA 625/1-91/024,
  Alternative Wastewater Collection Systems, 1991); the probability table is the one published by the semi-positive
  displacement pump maker's design handbook, recalled, not checked against the handbook. Both are shown side by side.
- **D-882** Pipe. §3.14.1 item 4g sends mains to the City water main specification (C900 at 4 in. and up) and leaves
  smaller mains to the engineer; D2241 SDR 21 PC 200 is used below 4 in. because §3.15.8 requires it for services.
  Hazen-Williams C 130, the more conservative of the usual 130–140 design values for PVC force mains (new PVC is
  about 150; Kyle's call, 2026-11-30), minor losses 10 % of friction. All are inputs.
- **D-883** Each reach's lots are lumped at its upstream end, so the head of its lowest unit is the worst on the
  reach. Split reaches where that is too coarse. The service loss uses one service length for all lots.
- **D-884** Shutoff pressure: with the discharge blocked, any pump can lift the main to its own elevation plus its
  shutoff head, so the highest pump sets the pressure checked against the pipe rating.
- **D-885** Detention: the IDCM sets no limit for pressure sewers. The 90 min warning is the force main limit the lift
  station tool uses (Clean Water Services, D-712); past it the discharge manhole needs H2S protection.
- **D-886** The duplex packaged units of §3.14.1 item k run one pump at a time; a lot contributes one pump's flow.

## Messages

| Code | Meaning |
|---|---|
| E-LP-001 | SI project |
| E-LP-002 | Discharge elevation missing |
| E-LP-003 | A value is out of range, or the method is unknown |
| E-LP-004 | Reach table: missing values, unknown or duplicate reaches, not exactly one discharge, a loop, no lots |
| E-LP-005 | No pump curve or pump flow, or the curve is not rising in head |
| W-LP-001 | Velocity below 2.5 ft/s |
| W-LP-002 | Lowest unit above 50 psig or beyond the pump curve (lowest pump elevation given) |
| W-LP-003 | Main operating pressure above 50 psig |
| W-LP-004 | Pressure at pump shutoff above the pipe rating |
| W-LP-005 | Pump delivers less than 8 gpm at 50 psig |
| W-LP-006 | Main ID below 1¼ in. |
| W-LP-007 | Main gets smaller downstream |
| W-LP-008 | Service line velocity outside 3–10 ft/s |
| W-LP-009 | Pump cycle over 3 h |
| W-LP-010 | Net storage below 50 gal or overflow tank below 500 gal |
| W-LP-011 | Detention in the main above the limit (H2S at the discharge) |
| I-LP-001 … 004 | IDCM §3.14.1 unit, valve and recording items; design flow basis; storage not given |
