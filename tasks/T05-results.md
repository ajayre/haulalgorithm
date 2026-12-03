# T05 results

## Summary

`MinTripLoadPct` on `HaulBuilderOptions` is a new publish floor, default 0. At 0 a haul is published exactly as it is today, including the existing top-up packing. Above 0, a haul under that share of the bowl is left off the route and its cells stay on the grid. `ResidueSweep`, default off, then packs leftover scraper-depth cells into further hauls, and publishes one only when it meets the same floor. The top-up fraction (`Optimization.MinTripLoadPct`, default 0.15) is a different knob and is unchanged. The grade band and these two options live on the per-run snapshot, so a later run in the same process does not inherit them. With both options off, the four reference haul lists hash the same as T04. The fast suite is the same 10 failures as T04, plus 5 new passing tests. The Shop 2 slow gate passed. Area C at band 25 mm, then with a 25% floor, then with the sweep, all finished. Area B's cycle violation is gone. Area C's 16 are now 8, and those 8 are the soil-balance warnings that bowl-close cannot place.

## Build and tests

- Build: pass. Release builds of HaulBuilder, HaulBuilder.Tests, and ProfileReport, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories. The fast suite was built to `DotNET/HaulBuilder.Tests/bin/T05fast/net8.0`. The slow gate used that same folder. ProfileReport for the floor and sweep runs is `DotNET/ProfileReport/bin/T05b`. The four options-off reference runs used `bin/T05`, which is the same default path: the later floor corrections are skipped when the floor and the sweep are off.
- `Category!=Slow`: 340 passed, 10 failed, 0 skipped, 350 total, 2 m 51 s. The five new tests are `PublishFloorTests`.
- Slow gate `Shop2DefaultFingerprintMatchesBaseline`: passed in 14 m 26 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`. That is the library-default Shop 2 plan, not the Andy settings file.

Failed tests, the same ten as T04:

- `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`: cut exit lineup 0.00 m is shorter than 0.95 times the blade.
- `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`: finish check, 44 cells, worst -1222.8 mm at (0, 6).
- `SkipGuidanceTests.Run_IncludeGuidanceCsvFalse_OmitsTextAndKeepsDistance`: Route 35, curvature 0.153/m exceeds 0.149/m on Cut.
- `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`: same Route 35 cut curvature.
- `MinimumWorkLengthTests.Run_ReportsCutFillImbalanceWarning`: same Route 35 cut curvature.
- `EngineCacheReleaseTests.Run_Twice_LeavesNoCacheEntriesAndRepeatsThePlan`: same Route 35 cut curvature.
- `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages`: Route 39, curvature 0.153/m exceeds 0.149/m on Cut.
- `RouteGuidanceImageTests.RouteGuidanceImageCount_EmitsOnePngPerRoute`: same Route 39 cut curvature.
- `MinimumWorkLengthTests.Run_MinimumWorkLengthOff_MatchesTinyPositiveLength`: Route 37, curvature 0.152/m exceeds 0.149/m on Cut.
- `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`: deferred rows are `FIELD_EDGE_HEADING`, and the assert wants `BELOW_MINIMUM_WORK_LENGTH`.

## Reference runs

Settings files are the T04 files. `GradeToleranceMm` stays 0 in those files. `HaulBuilderOptions.MinTripLoadPct` stays 0 in those files, so the publish floor is off. The Designer trace value of 15% is still listed under `ignoredAtHead` and is not applied. `Optimization.MinTripLoadPct` remains the 0.15 top-up threshold. Band-on and floor-on runs pass the flags after the settings file, so the flags win. `DrivabilityCheck.ThrowOnViolation` and the cycle check stay false. Hauls under 15% counts published hauls that are not finishing passes and whose load is under 15% of the bowl.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Andy, floor off, sweep off | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes |
| Area B | Area C settings, allow leave yes, floor off | 86 | 6.077 | 7.597 | 262.50 | 64.74 | 856.62 | 713.84 | 22.89 / 52 | 0.91 / 21 | 18.606 mm | 0 | 0 | yes |
| Area C | Andy, floor off, sweep off | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | yes |
| Cross-road | Shop 2 settings + east road, floor off | 3043 | 191.122 | 238.902 | 8210.96 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 5 | 0 | yes |
| Area C | band 25 mm, floor off, sweep off | 133 | 6.764 | 8.455 | 291.84 | 44.48 | 910.10 | 758.42 | 76.89 / 203 | 150.33 / 1370 | 15.307 mm | 0 | 0 | no, band is on |
| Area C | band 25 mm, floor 25%, sweep off | 66 | 3.819 | 4.774 | 166.57 | 83.63 | 849.17 | 707.64 | 189.05 / 478 | 147.55 / 1351 | 19.793 mm | 0 | 0 | no, floor is on |
| Area C | band 25 mm, floor 25%, sweep on | 75 | 4.617 | 5.771 | 200.37 | 79.52 | 917.54 | 764.61 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm | 0 | 0 | no, sweep is on |
| Shop 2 | Andy, floor 15%, band off, sweep off | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes, the floor dropped nothing |

Options-off fingerprints, identical to T04 and to `output/profiles/baseline/baseline.json`:

- Shop 2: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`
- Area C: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Area C band 25 mm, floor off, matches the T04 row: `a0b31383cb82b73b7dba4d30a4b36244f6908f96f490937ee4db2dd4127eb074`.

Area C band 25 mm plus floor 25%: `b17cc082d334dadb2b950fa1440a52f35dc5c839c8f8632554249e90730a53f4`.

Area C band 25 mm plus floor 25% plus sweep: `332ddf19d6f9e2c1ed1eb917195f63fda347bc1a753b5aca830757c709cfaae3`.

### Area C step table

Band 25 mm is the T04 row. The floor is 25% of the bowl. The sweep is on only in the last row. Cycle violations are 0 on all three. Drivability warnings are 0 on all three. Hauls under 15% are published non-finishing hauls.

| Step | Hauls | Det. h | Diesel $ | Mean load % | Hauls < 15% | Unpublished (hauls / BCY) | Sweep (hauls / BCY) | Residue (BCY / cells) | Land plane (BCY / cells) | Roughness |
|---|---|---|---|---|---|---|---|---|---|---|
| Band 25 mm | 133 | 6.764 | 291.84 | 44.48 | 56 | 0 / 0 | 0 / 0 | 76.89 / 203 | 150.33 / 1370 | 15.307 mm |
| Plus floor 25% | 66 | 3.819 | 166.57 | 83.63 | 0 | 70 / 71.824 | 0 / 0 | 189.05 / 478 | 147.55 / 1351 | 19.793 mm |
| Plus sweep | 75 | 4.617 | 200.37 | 79.52 | 0 | 81 / 92.696 | 13 / 93.222 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm |

The floor takes Area C from 133 hauls and 6.764 h to 66 hauls and 3.819 h. Mean load rises from 44.48% to 83.63%. Residue past the band rises from 76.89 BCY to 189.05 BCY, which is the soil those short hauls were carrying plus what the later stages no longer pack. The sweep publishes 13 hauls, 93.222 BCY, and residue falls to 69.64 BCY / 167 cells. Roughness goes 15.307 mm, then 19.793 mm, then 14.711 mm. Every published haul on the floor row and the sweep row is at least 25% of the bowl.

### Shop 2 at a 15% floor

Report only. Band off, sweep off. The published plan is the options-off plan: same fingerprint, 3036 hauls, 182.000 deterministic hours, roughness 8.479 mm. Unpublished hauls: 0. Hauls under 15% of the bowl: 0. Residue left on the grid: 118.59 BCY, 121 cells. Shop 2's published hauls are already full enough that a 15% floor removes none of them. The residue is ground that was never on a haul.

### Back-to-back determinism

`ProfileReport sequence` planned Area C in one process, band 25 mm first, then band off, floor and sweep off. The band-on fingerprint matched the standalone Area C band-25 summary. The band-off fingerprint matched the standalone Area C summary (`31992f7c…`). A fast test also disposes a band-25 / floor-0.25 / sweep-on scope and checks the next scope reads the band off, the floor 0, and the sweep off.

### Item 3, Area C bookkeeping

T04 reported the cycle check before the final bowl close: Area B 1 violation, Area C 16, Shop 2 0, cross-road 0. The close then balances a haul whose fill can still be placed or shaved. After this task the check runs on the closed bowls, which is the published plan. The haul list is the same, so the options-off fingerprints did not move.

Measured after the move:

- Area B, band off: 0 cycle violations. The one T04 reported was a haul the close balances.
- Area C, band off: 8 cycle violations. These are the same eight soil-balance warnings. CloseBowls cannot place the missing fill or shave the extra spread, because the route has no remaining design fill it is allowed to use. Changing that booking would change the cells on the haul, so it was left.
- Shop 2, band off: 0.
- Cross-road, band off: 0.
- Area C, band 25 mm: 0, with and without the floor and the sweep.

The eight Area C hauls, cut against the cut that the dumped volume implies at shrink 0.8333:

- Haul 13: cut 15.385 BCY, expected 14.838 BCY.
- Haul 30: cut 15.385 BCY, expected 15.243 BCY.
- Haul 59: cut 0.400 BCY, expected 0.284 BCY.
- Haul 64: cut 1.745 BCY, expected 0.906 BCY. Last touched by route 153.
- Haul 65: cut 0.531 BCY, expected 0.293 BCY.
- Haul 74: cut 6.672 BCY, expected 7.331 BCY. Last touched by route 162. The cut is short of the spread.
- Haul 104: cut 2.724 BCY, expected 2.477 BCY. Last touched by route 147.
- Haul 114: cut 3.535 BCY, expected 2.288 BCY.

### Item 4, cross-road with the band at 25 mm

Report only. No code change for this. The numbers are the T04 traces.

Cross-road goes from 191.122 deterministic hours to 301.473, about 110 hours, on almost the same volume (cut 46447.35 BCY to 46377.49 BCY). The extra time is loaded transit, the phase from the cut exit to the fill entry:

- Band off: Transit 50.0009 h, 555,532.8 m. Empty return (transit to next cut) 31.6095 h, 423,648.2 m.
- Band 25 mm: Transit 142.5406 h, 1,760,895.4 m. Empty return 31.8898 h, 429,335.0 m.

Transit is +92.54 h and about 1.21 million metres. Empty return is +0.28 h. Cut and fill work distances stay within a couple of percent. The other phase increases that make up the rest of the 110 hours are lineup cut (+3.56 h), exit cut (+3.43 h), exit fill (+4.16 h), lineup fill (+4.14 h), and manual assist (+2.16 h).

Leaving connectors go from 868 to 1429. Metres outside the mask go from 28,919.5 to 40,944.0, only about 12 km. Most of the extra transit is inside the field. North-side exits go from 130 to 444. Guidance points go from 3.46 million to 5.93 million. Loaded guidance distance goes from 849,217 m to 2,152,690 m. Unloaded distance rises about 8%.

Shop 2 with the same band does the opposite: Transit 42.8639 h / 467,521 m becomes 39.8044 h / 433,455 m. The band by itself does not lengthen transit. On the cross-road field the east road stays on the 10 mm tolerance while open ground within 25 mm is released, so the ribbon can no longer blade down across the thin ground beside the road. The connector search is allowed to detour forward and it finds long loops around that ribbon. Pass haul-metres (the soil pairing, not the guided path) only move from a sum of 246,849 m to 259,397 m, so the dumps are not much farther away. The time is the path between them.

## Acceptance checks

- Options default off, and the four options-off fingerprints match `baseline.json`: PASS. Hashes above.
- Fast suite no worse than T04: PASS. 340 passed, 10 failed, the same ten names.
- Shop 2 slow gate: PASS. `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`.
- Back-to-back Area C, band 25 mm then band off, in one process: PASS. Both fingerprints match the standalone runs.
- Area C step table, band only, then floor, then sweep: PASS. Table above. Each step's effect is visible. The floor row has 0 hauls under 15%. The sweep row publishes 13 hauls and cuts residue from 189.05 BCY to 69.64 BCY.
- Item 3, cycle check after bowl close, fingerprints unchanged: PASS. Area B 0. Area C 8, listed above. Shop 2 and cross-road stay 0.
- Item 4, cross-road band 25 mm cause, no fix: PASS. Loaded transit, written above.
- Shop 2 at a 15% floor, report only: PASS. Same plan as floor off. Residue 118.59 BCY / 121 cells. Roughness 8.479 mm.

## Anything outside the brief

The cycle check moved from inside guidance to after the final bowl close. The brief asked for a bookkeeping fix that does not change the finish haul lists. That move is the fix. The eight Area C gaps that remain were not rebooked.

Two places still built a short haul after the first floor. Cleanup strips cells off a main haul and can leave a sliver under the floor, and the guidance repack can pack a failed route into a haul under the floor. Both are now dropped before they are guided. Dropping a stripped main haul rebuilds guidance for the list that remains, because the courses already built belonged to the haul that was removed. The default path does not enter either drop. Shop 2 at 15% on this binary still hashes the baseline, because nothing was under the floor.

`ProfileReport` gained `--min-trip-load-pct`, `--residue-sweep`, and a `sequence` command. A value above 1 is read as a percent, so `25` and `0.25` both mean a quarter of the bowl. The summary and `stats.txt` now include the floor, the sweep, unpublished hauls, and hauls under 15%.

## Questions / concerns for the architect

- The publish floor is `HaulBuilderOptions.MinTripLoadPct`, a fraction from 0 to 1. It is a different property from `Optimization.MinTripLoadPct`. The settings files still do not apply the Designer's 15%. Turning the floor on does not change the top-up fraction, which stays 0.15.
- A floor of 0 does not rebuild the haul list. Commit `78b9db1` also dropped a haul with no scrapable cut at a floor of 0. That was left out, so the band-25-only fingerprint stays the T04 hash.
- Road and pan cells are recorded for the floor even when the band is off, and only when the floor or the sweep is on. The search still ignores that mask while the band is off. A short haul that still misses the road tolerance is kept, so a finish check can pass. The sweep is not run on the road-pass list.
- The scraper line for the sweep is the grade band when the band is on, and the finish tolerance when it is off.
- Hauls under 15% in the table excludes finishing passes. Area C band-off has 71 such hauls. Area B has 15. Cross-road has 1. Shop 2 has 0, which is why a 15% floor changes Shop 2 by nothing. The residue on that run is not a pile of small published hauls.
- Rebuilding guidance after a stripped main haul falls under the floor is an extra full guide of that field. It happens only when the floor is on and a main haul was removed. Area C at 25% did take that path.
- The sweep's unpublished count (81 hauls, 92.696 BCY) is higher than the floor-only count (70 / 71.824) because the sweep changes what cleanup then builds, and those new short hauls are dropped too.
- `LandPlaneMaxMoveMm` stays at its own default. It was not tied to the floor or the sweep.

## Output locations

- `output/profiles/T05/shop2`, `area-b`, `area-c`, `cross-road` — options off. Each has `summary.json`, `trace.txt`, `stats.txt`, `messages.txt`, `drivability.txt`, `cycle.txt`, and `predicted.agd`.
- `output/profiles/T05/area-c-band25` — band 25 mm, floor off, sweep off.
- `output/profiles/T05/area-c-band25-floor` — band 25 mm, floor 25%, sweep off.
- `output/profiles/T05/area-c-band25-floor-sweep` — band 25 mm, floor 25%, sweep on. This is the intermediate-so-far plan.
- `output/profiles/T05/shop2-floor15` — Shop 2, floor 15%, band off, sweep off.
- `output/profiles/T05/area-c-sequence/first` and `second` — the back-to-back pair.
- Fast suite: `DotNET/HaulBuilder.Tests/bin/T05fast/net8.0`.

## Commit

Branch `profiles`. Commit `d5c42c71b207bfdb9187192a0f88d0d90ee8abb1`. Message: "Add an off-by-default publish floor and residue sweep, without changing the default haul lists."
