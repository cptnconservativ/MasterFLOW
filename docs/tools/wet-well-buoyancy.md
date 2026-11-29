# Wet well flotation and emergency storage

Tool id `wet-well-buoyancy` (free, U.S. units). Two checks on a lift station wet well that the lift station tool
(`sanitary-lift-station`) leaves to the design report: flotation of the empty well, and how long the station can hold
sewage when the power fails.

Ten States Standards (2014): §42.24 "Where high groundwater conditions are anticipated, buoyancy of the wastewater
pumping station structures shall be considered"; §41.1 protect the station from the 100-year flood; §47.2 emergency
pumping capability is required "unless on-system overflow prevention is provided by adequate storage capacity"; §47.3
storage tanks that drain back to the wet well; §47.423 and §47.433 storage, with an alarm, "to allow time for the
detection of pump station failure" and the hookup of portable equipment. The Rapid City IDCM asks the report to address
standby power (§3.13.2 h) and sets no storage time. Texas 30 TAC §217.63 gives the numbers used here: discharge
prevention must last "at least equal to the longest power outage on record for the past 60 months … or at least 20
minutes, whichever is longer" (g), designed for peak flows (g), with the wet well "full to the pump activation level when
the power outage period begins" (h), and collection system storage "must not be used as a sole system" (i)(2).

## Input

Structure: `shape` (round or box), `inside diameter` or `inside length` and `inside width`, `wall`, `base` (blank on a
round well of a Rinker size = the Rinker section, as in the structure buoyancy tool), `base extension`, `top slab`,
`hatch area` (ft²), `fillet volume` (ft³ of benching, Ten States §42.63), `bottom` (bottom of the base slab), `top`
(top of the top slab), `ground` (grade, default the top), `groundwater`, `flood elevation` (optional), `FS required`
(1.25), `FS flood` (default FS required), unit weights `concrete`, `water`, `soil moist`, `soil saturated` (150, 62.4,
120, 125 pcf), `other weight` (lb, default 0).

Storage: `pump on`, `high alarm`, `overflow elevation` (lowest rim, service or overflow pipe), `peak flow`, `average
flow` (gpm), `standby` (none, portable pump, portable generator, generator), `longest outage` and `response time`
(min), `minimum storage time` (20 min), `tank volume` (gal) and `tank inlet` (level, default the high alarm).

Tables: `[Incoming sewers]` name, D (in.), length, downstream and upstream inverts; `[Manholes]` name, inside diameter
(ft), invert, rim.

## Method

- Flotation, as the structure buoyancy tool (D-630): uplift = γw × outside volume below the water (base with its
  extension, then the barrel); resistance = concrete (base, walls, top slab less hatches, fillet) + soil on the
  extension from the top of the base to grade, moist above the water and buoyant below. Two cases: the design
  groundwater and the 100-year flood. Below the required FS the tool gives the ballast concrete inside and the base
  extension (bisection) that reach it.
- Storage from the pump-on level to the overflow: the wet well up to its inside top; each incoming sewer as a level pool
  in a sloped circular pipe (200 slices, circular segment); manholes between their invert and rim; the tank once the
  level rises above its inlet. A stage-storage table gives the minutes to each level at the peak and the average flow.
- Required time: no standby, the longest outage (at least 20 min); portable pump or generator, the response time (at
  least 20 min); permanent generator with automatic transfer, none. The time from the high alarm to overflow at the
  peak flow is checked against the response time.

Hand checks (tests): forces equal the structure buoyancy tool's for the same well; half-full and full level pipes;
the sample well holds π·8²/4 × 9 ft = 3,384 gal between pump on and overflow.

## Decisions

- **D-785** Flotation follows D-630..D-632 (empty, no side friction, wall openings not deducted, default FS 1.25).
  Equipment is not counted unless entered as `other weight`. Ten States gives no factor of safety.
- **D-786** The flood case uses the 100-year flood because Ten States §41.1 protects the station from it; it can carry
  its own FS (`FS flood`), since some agencies accept a lower factor for a rare event.
- **D-787** Storage times come from Texas 30 TAC §217.63 (longest outage in the utility's 60-month record, 20 min
  minimum, peak flow, well full to pump on). Neither the IDCM nor Ten States gives a number, and Texas is the only
  published criterion found that does; change `minimum storage time` or the times for another agency.
- **D-788** With portable equipment the storage must cover the response time (Ten States §47.423, §47.433 ask for
  time to detect the failure and hook up); with a permanent generator no storage time is required, but the generator
  must run the full rated capacity (§47.2) with fuel for the longest outage (Texas: a fuel contract over 48 h).
- **D-789** The incoming sewers are a level pool at the wet well level (no backwater slope), so the sewer storage is a
  slight overestimate for long, flat lines; the tank counts in full once the level passes its inlet.

## Messages

| Code | Meaning |
|---|---|
| E-WW-001 | SI project |
| E-WW-002 | A required value is missing |
| E-WW-003 | Geometry or unit weights out of range |
| E-WW-004 | Sewer or manhole row invalid |
| E-WW-005 | Levels, flows, times or standby out of range |
| W-WW-001 | Floats at the design groundwater |
| W-WW-002 | Floats at the 100-year flood |
| W-WW-003 | Rinker wall and base are estimates for this size |
| W-WW-004 | Storage shorter than the required time |
| W-WW-005 | High alarm to overflow shorter than the response time |
| W-WW-006 | No standby and the storage relies on the collection system |
| W-WW-007 | High alarm at or above the overflow |
| I-WW-001 … 006 | Rinker section used; flood above grade; generator capacity; fuel; overflow above the well; basis |
