# Sewer self-cleansing and flushing

Tool id `sewer-self-cleansing` (free, U.S. units). Checks whether gravity sanitary sewers clean themselves at the flows
they actually carry, by tractive force (boundary shear stress) rather than by the 2 ft/s rule alone, and builds a
flushing program for those that do not. Rapid City IDCM §3.12.6 sets velocity only (2.0 ft/s at design peak; 1.8 ft/s
at average flow with the Public Works Director's approval); the IDCM velocity checks are repeated here so the two can
be compared. As with the sanitary network tool, slopes are never changed: a line that fails is listed under "Design
exceptions" with the slope it would need.

## Input

Keys: `critical shear` (1.0 Pa), `flush shear` (2.0 Pa), `daily peak factor` (1.50), `daily minimum factor` (0.40),
`peaking factor` (4.2, used when a Peak cell is blank), `peak velocity` (2.0 ft/s), `average velocity` (1.8 ft/s),
`flush duration` (10 min), `shields` (0.06), `grit specific gravity` (2.65), `flushing schedule` (ratio:months list,
default `0.75:12, 0.5:6, 0.25:3, 0:1`).

`[Reaches]`: Reach, Diameter (in), Slope (%), n (0.013), Length (ft), Average (gpm, dry weather), Peak (gpm, design).
Leave the table out to check the project's Sanitary sewer network design (its average flow, and its peak plus I/I as
the design peak).

## Method

- Flows: daily minimum = minimum factor × average; daily peak = peak factor × average (the defaults are the low and
  high hours of MasterFlow's residential diurnal pattern, D-761); design peak as given.
- τ = γ·R·S at normal depth (γ = 62.4 lb/ft³), in Pa and psf; velocities at normal depth.
- A line is self-cleansing when the shear at the daily peak reaches the critical shear: what settles overnight is
  scoured every day. Status "cleans only at design peak" means it reaches the critical shear only at the design peak
  flow, which occurs rarely.
- Largest grit moved (Shields): d = τ / (θc·(Ss − 1)·γ), θc = 0.06, Ss = 2.65.
- Flushing interval from the ratio of daily-peak shear to critical shear, by the schedule. Flush flow = the smallest
  flow whose normal-depth shear reaches the flush shear (bisection on depth up to the depth of maximum R, about
  0.81·D); if even that depth cannot reach it, the line is listed for jet cleaning. Water per flush = (flush flow −
  daily peak) × (flush duration + reach length / flush velocity). Annual water and footage follow from the intervals.
- Design exceptions: the slope for the IDCM velocity at design peak (as in the network tool) and the slope for the
  critical shear at the daily peak, both by bisection on log S. Neither is applied.

Worked checks:
- 8 in. at 0.40 % half full: R = D/4 = 0.167 ft; τ = 62.4 × 0.167 × 0.004 = 0.0416 psf = 1.99 Pa, and the flow for
  that shear is the half-full flow.
- 1 Pa = 0.0209 psf moves grit up to 0.0209 / (0.06 × 1.65 × 62.4) ft = 1.03 mm.
- Sample S-1 (8 in. at 0.40 %, 2 gpm average): daily peak 3 gpm gives 0.34 Pa, below 1 Pa: flushed every 3 months
  (ratio 0.34), 173 gpm to reach 2 Pa, and 1.61 % would make it self-cleansing. S-3 to S-5 (8–12 in. near the Ten
  States minimum slopes with real flows) are self-cleansing by shear although their average velocity is near 1.5 ft/s.

## Decisions

- **D-815** Criterion. Critical shear 1.0 Pa at the daily dry-weather peak, the low end of the 1–2 Pa Yao (1974)
  recommends for sanitary sewers; ASCE MOP 60 / WEF MOP FD-5 present tractive force as an alternative to minimum
  velocity. The IDCM sets velocity only, so tractive force is an added check, not a substitute for 3.12.6.
- **D-816** Flow at which self-cleansing is judged: the daily peak of dry-weather flow (it must occur every day to
  scour what settles at night). Defaults 1.50 and 0.40 × average are the high and low hours of the residential
  diurnal pattern in the wet-weather tool; set them from meter data where available.
- **D-817** Kyle's rule for sanitary sewers applies: slopes are not steepened to meet 2 ft/s or the shear criterion.
  Failing lines are flagged with the slope that would pass and listed for a design exception, with the flushing
  program as the maintenance commitment.
- **D-818** Flushing intervals (12, 6, 3 and 1 months at shear ratios of 0.75, 0.5, 0.25 and below) are MasterFlow
  defaults, not a published criterion; the `flushing schedule` input replaces them with the utility's cleaning
  records. Flush shear 2.0 Pa (top of Yao's range) to erode settled deposits.
- **D-819** Grit size by Shields with θc = 0.06 and Ss = 2.65 (quartz sand) is shown to make the shear values
  concrete; it is not a pass/fail criterion.

## Messages

| Code | Meaning |
|---|---|
| E-SX-001 | SI project |
| E-SX-002 | A setting is out of range |
| E-SX-003 | A reach value is out of range or the table is empty |
| E-SX-004 | No reaches and no project sanitary design, or that design has errors |
| E-SX-005 | Flushing schedule unreadable |
| W-SX-001 | Velocity at design peak below 2 ft/s (design exception, slope given) |
| W-SX-002 | Not self-cleansing at the daily peak (flushing interval and slope given) |
| W-SX-003 | Even the deepest open-channel flow cannot reach the flush shear (jet clean) |
| I-SX-001 | Criterion source |
