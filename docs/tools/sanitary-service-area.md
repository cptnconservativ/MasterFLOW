# Sanitary service area and population projection

Tool id `sanitary-service-area` (free, U.S. units). Turns zoning or future land use by basin into dwelling units,
population, equivalent dwelling units (EDUs) and Rapid City IDCM (2012) §3.12.2 average and peak flows, for today and
year by year to build-out. It then writes the loads in the form the sanitary sewer network design and the build-out
phasing tool read, and both tools take them from the project when their own input has none.

## Input

- Keys: `base year`, `build-out year`, `report every` (5 years), `gpcd` (IDCM QP, 100), `persons per household`
  (IDCM PH, 2.65), `commercial rate` (3 gpm/ac), `industrial rate` (= commercial), `public rate` (2 gpm/ac),
  `peaking` (`Rapid City` or `Harmon`), `reduction factors` (yes), `loads year` (`build-out`, `base` or a year: the
  year written to the network design's `[Loads]`).
- `[Zoning]`: Zone, Land use (Residential, Multi-family, Commercial, Industrial, Public), DU/ac, Rate (gpm/ac, blank =
  the IDCM rate), Description. Without it, the default districts are used: LDR 5, MDR 25 and HDR 40 DU/ac
  (confirmed project defaults), and typical values for GA 0.2, LDR-2 7 and MHR 7 DU/ac; NC, OC, GC, CBD commercial; LI,
  HI industrial; P public; PF open space with no flow. The tool warns when a basin uses one of the typical districts.
- `[Basins]`: Basin, Manhole (where the basin's flow enters the sewer), Zone, Area (ac), Built (% developed in the base
  year), Start year, End year. Use one row for each zone in a basin. The undeveloped part develops evenly from Start to
  End (End blank = all in the Start year), the same ramp the build-out tool uses.

## Method

- Residential: DU = area × DU/ac; population = DU × PH; Qave = QP × population / 1440 gpm (IDCM §3.12.2).
- Commercial and industrial: Qave = rate × area. Public: Qave = 2 gpm/ac × area.
- EDU = Qave × 1440 / (PH × QP). One EDU is one dwelling at 265 gpd with the IDCM values.
- Peak flow for each basin and for the whole service area: Qave × PF (4.2 residential with the population reduction
  factor, 1.7 commercial/industrial with the acreage reduction factor, 1.2 public), or the Harmon factor on the
  population.

## Output

The tool reports basin totals (population, EDU, Qave, Qpeak today and at build-out, and Qpeak in MGD), land use by
basin, a projection table every `report every` years with the EDUs of each basin, the zoning densities with their
unit flows (persons/ac, gpm/ac, EDU/ac), the `[Loads]` table for the network design, and the `[Growth]` table for the
build-out tool. It also draws a chart of EDUs and peak flow by year, and saves a `service-area-loads.txt` file with
both sets of tables.

## Decisions

- **D-805** IDCM §3.12.2 rates and factors are the defaults because Rapid City criteria come first. An EDU is defined
  as PH × QP (265 gpd), so non-residential flow can be stated in dwelling units.
- **D-806** Densities belong to the zoning or future land use plan, so `[Zoning]` is input. LDR 5 and MDR 25 DU/ac
  are confirmed defaults (2026-11-29); the other districts are typical values, and the tool warns when one is used.
- **D-807** The sanitary sewer network design uses the projection's loads when its input has no `[Loads]`. The
  build-out tool uses the base-year loads and growth, with the projection's years, when its input has neither
  `[Loads]` nor `[Growth]`. An input's own tables always win, and an info message says which source was used.
- **D-808** Basin peaks use the basin's own population and acres for the reduction factor. The network design applies
  the factors to everything upstream of each sewer, so its peaks differ from the sum of the basin peaks; the report
  says so.
- **D-809** A zone with its own rate goes to the network as a Flow load with its land use's PF and no reduction
  factor, because the network tool accepts IDCM rates only by land use.

## Messages

| Code | Meaning |
|---|---|
| E-SV-001 | SI project |
| E-SV-002 | A setting is out of range |
| E-SV-003 | A `[Zoning]` row is bad |
| E-SV-004 | A `[Basins]` row is bad (unknown zone, area, Built %, years) |
| E-SV-005 | No basins |
| W-SV-001 | Development runs past the build-out year |
| W-SV-002 | Start year not after the base year |
| W-SV-003 | A typical (unconfirmed) default district is in use |
| I-SV-001, 002, 004 | IDCM flows used; no I/I; a basin draining to several manholes |
| I-SS-020 (network design) | Loads taken from the service area projection |
| I-BO-010 (build-out) | Loads and growth taken from the service area projection |

## Verification

`SanitaryServiceAreaTests` covers:
- build-out and base-year totals worked by hand (6,426.25 people, 3,272.7 EDU, 602.27 gpm Qave, 1,717.8 gpm Qpeak with
  RF 0.775), and the LDR 5 / MDR 25 DU/ac defaults
- the growth ramp, the projection years, and Harmon peaking
- the network design reading the loads from the project, matching pasted loads, and its own `[Loads]` winning
- the build-out tool giving the same result from the project as from pasted tables
- a custom-rate zone written as a Flow load
- bad input
