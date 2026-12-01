# T04 — Grade band option (Intermediate tool), plus a leave-field measurement

Read `PROFILES_PLAN.md`, then `tasks/T03-results.md` (accepted, with one open question below).

## 0. Measure first: how far do Finish connectors now leave the field?
T03 keeps the shortest Dubins connector even when its centreline leaves the field, on fields where
`AllowLeaveField` is off (Shop 2, cross-road). Andy has to decide whether that is acceptable, so give
him numbers: for Shop 2 and cross-road, how many connectors leave the field, total metres driven
outside, the farthest any point gets from the field edge, and which sides of the field. Also: if the
repair were forbidden from leaving the field (fall back to the original manual alignment), how many
drivability warnings would come back? Report only — don't change T03 behaviour in this task.

## 1. The grade band, as an option
**Intent.** On an Intermediate job, cells within RTK accuracy of their target are land-plane work,
not scraper work. The scraper should only take cells whose remaining cut or fill is beyond a band,
and treat anything inside the band as done. On a Finish job this is what made The Shop 2 surface
textured (T01: roughness 8.5 → 19.7 mm), so it must be off unless asked for.

**Behaviour.**
- New option `GradeToleranceMm`, default 0 = off (the planner behaves exactly as today, using the
  existing `Tolerance`).
- When > 0: a cell is "done" when its remaining cut/fill is within ± the band. Every place that
  decides whether a cell is worth taking (loading runs, cleanup, thin-cut, sweeps, dump cells)
  only counts it if the remainder is beyond the band; after a cut or dump, a remainder inside the
  band is marked done. No scraper haul is ever built for sub-band soil.
- Road cells always use the road tolerance (`Tolerance`, 10 mm today) regardless of the band.
- Report land-plane work (cells inside the band but not on target: BCY cut/fill, cells, largest
  deviation) separately from residue (cells still beyond the band).
- Commit `78b9db1` has an implementation (`GradeRemainder.cs`, `GradeWork.cs` and their call sites).
  Reuse what helps; the behaviour above is what counts. Bring nothing else from that commit.

## Runs
- All four fields with their `settings/` files and the band off → fingerprints must equal
  `baseline.json` (rule 1).
- Area C with `GradeToleranceMm = 25` (the rest of its settings unchanged).
- Shop 2 with `GradeToleranceMm = 25`, to confirm the option reproduces the texture finding
  (roughness, cells > 25 mm) — report only.
- Cross-road with band 25: road finish check must still pass.

## Acceptance
- Item 0 numbers for Shop 2 and cross-road.
- Band off: all four fingerprints unchanged; fast suite no worse than T03's 10 known failures; Shop 2
  slow gate passes.
- Band 25 on Area C: table row (hauls, hours, diesel, mean load, roughness, land plane, residue,
  drivability, cycle violations) next to its band-off row.
- Band 25 on Shop 2: roughness and >25 mm count next to baseline.
- Cross-road band 25: road finish passes; road cells finish to 10 mm.

## Report
`tasks/T04-results.md` using the template. Commit on branch `profiles`.
