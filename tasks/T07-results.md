# T07 results

## Summary

`PlanProfile` is a preset on `HaulBuilderOptions`. `Finish` is the default. It fills the six planning options only where the caller has not set them, and an explicit value wins, including an explicit 0. `Finish` fills today's defaults: grade tolerance 0, minimum trip load 0, residue sweep off, blade-up cap 0, lineup `Current`, and the caller's allow-leave value. `Intermediate` fills 25 mm, a 25% floor stored as 0.25, residue sweep on, a 30 m cap, lineup `Join1m`, and allow-leave true unless the caller set it. The trace header records which of those values came from the profile and which were explicit. With `Finish` and nothing else changed, the four reference haul lists hash the same as T06 and the hours match T06 to the recorded digit.

`Join1m` still draws a 1 m entry and no exit straight. Where that would let a manual assist or a grade turn meet the work at an angle, a short exit of at most 1 m is put back, and a grade turn is rebuilt only when the new path is tangent. The haul list is not touched and the drivability limits are not loosened. Shop 2 `Join1m` keeps the Finish fingerprint and has 0 warnings, down from 6. Cross-road `Join1m` keeps its fingerprint and has 4 warnings, down from 5. The Finish default stays `Current`.

`predicted.agd` writes the source benchmarks first, then each grid row as `3GRD` with a comment of `scraper-done`, `land plane`, `residue not planned`, or `road`. Area C at `Intermediate`, and nothing else changed from `settings/area-c.json`, is 3.646 deterministic hours, drivability 0, cycle violations 0, and the same fingerprint when the plan is run twice in one process. The fast suite is the same 10 failures as T06, plus 9 new passing tests. The Shop 2 slow gate passed.

## Build and tests

- Build: pass. Release builds of HaulBuilder, HaulBuilder.Tests, and ProfileReport, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories. The fast suite was built to `DotNET/HaulBuilder.Tests/bin/T07fast/net8.0`. The slow gate was built to `DotNET/HaulBuilder.Tests/bin/T07slow/net8.0`. ProfileReport is `DotNET/ProfileReport/bin/T07`.
- `Category!=Slow`: 354 passed, 10 failed, 0 skipped, 364 total, 3 m 8 s. T06 was 345 passed, 10 failed, 355 total. The nine new tests are `PlanProfileTests` (3), `Join1mShortExitTests` (5), and `PlanReportTests.PredictedAgdCommentsNameTheStatus`.
- Slow gate `Shop2DefaultFingerprintMatchesBaseline`: passed in 12 m 20 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`. That is the library-default Shop 2 plan, not the Andy settings file.

Failed tests, the same ten as T06:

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

Settings files are the T06 files. They do not set `PlanProfile`, the band, the floor, the sweep, the cap, or the lineup. `Finish` is the default, so the four options-off runs pass no extra flags. `Join1m` is `--lineup-mode Join1m` after the settings file, so the lineup is explicit and the profile fills the rest with today's defaults. Area C acceptance is `--plan-profile Intermediate` and `--repeat`, and nothing else. `DrivabilityCheck.ThrowOnViolation` and the cycle check stay false. Hauls at or above 90% and hauls under 15% count published hauls that are not finishing passes. Blade-up total and max are the guided path between cut pieces of one haul.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.74 | 856.62 | 713.84 | 22.89 / 52 | 0.91 / 21 | 18.606 mm | 0 | 0 | yes |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | yes |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 5 | 0 | yes |
| Shop 2 | Finish settings, lineup Join1m | 3036 | 158.986 | 198.733 | 6936.83 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 0 | 0 | yes, the haul list matches Finish |
| Cross-road | Finish settings, lineup Join1m | 3043 | 167.898 | 209.873 | 7321.32 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 4 | 0 | yes, the haul list matches Finish |
| Area C | Intermediate | 73 | 3.646 | 4.557 | 159.77 | 79.84 | 896.62 | 747.18 | 105.97 / 261 | 143.64 / 1311 | 16.977 mm | 0 | 0 | no, the profile is on; haul list matches the T06 cap-and-Join1m row |

Options-off fingerprints, identical to T06 and to `output/profiles/baseline/baseline.json`. Hours, diesel, roughness, residue, and land plane match the T06 summaries to the recorded digit.

- Shop 2: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`
- Area C: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Area C `Intermediate` fingerprint: `ef0a798e725abc866910354c245082e0e4864fede19e02cc3cd2516c9e36d4c0`. The second run in the same process returned the same hash. That is the T06 Area C row with the 25 mm band, the 25% floor, the sweep, the 30 m cap, and `Join1m`.

The Finish trace on these runs says the five numeric options came from the profile and allow-leave came from the settings file. The `Intermediate` trace says grade tolerance 25 mm (profile), min trip load 25% (profile), residue sweep yes (profile), max blade-up 30 m (profile), lineup `Join1m` (profile), allow leave yes (explicit). The `Join1m` comparison traces say the lineup is explicit and the other five came from `Finish`.

### Area C acceptance

`PlanProfile = Intermediate` and nothing else changed from `settings/area-c.json`. Cycle violations are 0. Drivability warnings are 0. Pieces declined is 562. The Finish row on this same field still has 8 cycle violations, which is the T06 count.

| | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Hauls ≥ 90% | Hauls < 15% | Residue (BCY / cells / deepest mm) | Land plane (BCY / cells) | Blade-up total / max (m) | Drivability | Cycle |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Intermediate | 73 | 3.646 | 4.557 | 159.77 | 79.84 | 49 | 0 | 105.97 / 261 / 131.0 | 143.64 / 1311 | 2355.2 / 165.3 | 0 | 0 |

### Join1m on Shop 2 and cross-road

Shop 2 `Join1m` keeps the Finish fingerprint, the cut, the dumped volume, the residue, the land plane, and the roughness. Deterministic hours go from 182.000 to 158.986, a drop of 23.014 h. Scheduled hours go from 227.500 to 198.733. Diesel goes from 7823.86 to 6936.83, a drop of 887.03. Drivability warnings go from 6 to 0. Cycle violations stay 0. T06 `Join1m`, before this short exit, was 158.892 h and $6932.68 with 7 warnings. The haul list is the same. The rebuilt turns are longer than the old 1 m straight, which is the 0.094 h and $4.15.

Cross-road `Join1m` keeps its Finish fingerprint and the same volumes and roughness. Deterministic hours go from 191.122 to 167.898, a drop of 23.224 h. Scheduled hours go from 238.902 to 209.873. Diesel goes from 8210.96 to 7321.32, a drop of 889.64. Warnings go from 5 to 4. Cycle violations stay 0. The four that remain are three heading jumps where ExitCut meets ManualAssist (routes 540 and 2654) and one where Fill meets Grade (route 2978). Route 2978 is a 1 m grade that starts on the fill end, facing back, at the west edge. No tangent word was accepted there. The count is still under Current's 5.

### Predicted surface

Benchmarks from the source AGD are written first. Grid rows use code `3GRD` and a comment. A road or pad cell is `road`. A cell within 0.000001 mm of target is `scraper-done`. A cell inside the band, or inside the tolerance when the band is 0, is `land plane`. Anything else is `residue not planned`. The counts partition the valid cells.

| Field | scraper-done | land plane | residue not planned | road | Valid cells |
|---|---|---|---|---|---|
| Shop 2 Finish | 21781 | 455 | 121 | 0 | 22357 |
| Area C Finish | 2805 | 236 | 80 | 0 | 3121 |
| Area C Intermediate | 1549 | 1311 | 261 | 0 | 3121 |

Shop 2 `Join1m` has the same four counts as Shop 2 Finish. The volume buckets are unchanged: Shop 2 residue is still 121 cells and land plane is still 455, and Area C Intermediate residue is still 261 cells and land plane is still 1311.

## Acceptance checks

- `Finish` equals today's plans, four fingerprints unchanged, hours unchanged from T06: PASS. Hashes and hours above.
- Fast suite no worse than T06: PASS. 354 passed, 10 failed, the same ten names. Nine new tests passed.
- Shop 2 slow gate: PASS. `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`, 12 m 20 s.
- Area C `Intermediate`: PASS. 3.646 deterministic hours, at or under 4.5. Drivability 0. Cycle violations 0. The repeat fingerprint equals the first.
- `Join1m` on Shop 2: PASS. 0 warnings, at or under Current's 6. Fingerprint unchanged. 158.986 h, $6936.83.
- `Join1m` on cross-road: PASS. 4 warnings, at or under Current's 5. Fingerprint unchanged. 167.898 h, $7321.32.
- `predicted.agd` statuses present, and counts reported for Area C and Shop 2: PASS. Table above. Benchmarks stay first and grid rows are `3GRD`.

## Anything outside the brief

`ProfileReport` gained `--plan-profile` and `--repeat`. The summary and `stats.txt` now include the profile name, which of the six values came from the profile, loads at or above 90%, the deepest residue millimetre, the four status counts, and the repeat fingerprint when `--repeat` was passed. `FieldSettings` accepts an optional `planProfile`. The four reference JSON files do not set it. The public options list now includes `PlanProfile`.

## Questions / concerns for the architect

- A value counts as explicit when its setter runs. The constructor does not mark the defaults explicit, so a new options object is filled by the profile. Assigning 0 does run the setter, and that 0 wins over `Intermediate`. `CloneOptions` assigns every property and then copies the caller's explicit marks back, so a clone does not treat the copy as a fully explicit request. The caller's object is not modified.
- `Intermediate` stores `MinTripLoadPct` as 0.25, not 25. The trace prints 25%.
- When the caller never sets allow-leave, `Finish` leaves the default false and the trace says that false came from the profile. The reference settings files do set it, so those traces say explicit. Area C and Area B are yes. Shop 2 and cross-road are no.
- The short exit is at most 1 m. It is added only when the next segment long enough to have a heading is a manual assist or a turn onto the grade, the heading jump is past the existing 8° allowance, and the exit already there is shorter than 0.2 m. The grade path is replaced only when the rebuilt centreline is tangent at both ends. A failed rebuild leaves the old geometry.
- If the first in-field word samples to a kink, `Join1m` tries the other Dubins words and may keep one that leaves the mask. `Current` does not take that branch, so the Finish guidance stays on today's connector. The curvature allowance is still 1.02 and the heading allowance is still 8°.
- Shop 2 `Join1m` is 158.986 h and $6936.83. T06's `Join1m`, which met the grade with a 1 m straight, was 158.892 h and $6932.68. The difference is the rebuilt turn. The haul list did not change. Warnings went from T06's 7 to 0, not only to the Current count of 6.
- Cross-road route 2978 is still not drivable: the fill meets a 1 m grade at 180° on the west edge, and no tangent word was accepted. The run has 4 warnings. Current has 5. The other three are ExitCut meeting ManualAssist, which is the same kind of warning Current already reports.
- A road or pad cell is commented `road` even when it is also off grade. Shop 2 and Area C have no such cells, so the status counts match the residue and land-plane cell counts. Cross-road has 394 `road` cells. Its residue volume is still 379 cells, because the volume bucket was not changed and still includes road cells. The status residue count on that run is 0.
- `residue not planned` is every non-road cell outside the band or the tolerance, including a cell that was only partly hauled. A cell within 0.000001 mm of target is `scraper-done` even if the scraper never touched it.
- The settings files were not edited. `ignoredAtHead` still describes the Designer 25 mm, 15%, and 30 m as not applied. On a `Finish` run that is true. `Intermediate` applies 25 mm, 25%, and 30 m through the profile, not through the file.

## Output locations

- `output/profiles/T07/shop2`, `area-b`, `area-c`, `cross-road` — `Finish`. Each has `summary.json`, `trace.txt`, `stats.txt`, `messages.txt`, `drivability.txt`, `cycle.txt`, and `predicted.agd`.
- `output/profiles/T07/shop2-join1m` — Shop 2 Finish settings with `Join1m`.
- `output/profiles/T07/cross-road-join1m` — cross-road Finish settings with `Join1m`.
- `output/profiles/T07/area-c-intermediate` — Area C settings with `PlanProfile Intermediate`, run twice in one process.
- Fast suite: `DotNET/HaulBuilder.Tests/bin/T07fast/net8.0`.
- Slow gate: `DotNET/HaulBuilder.Tests/bin/T07slow/net8.0`.
- ProfileReport: `DotNET/ProfileReport/bin/T07`.

## Final-build re-run

The first Area B, Area C, cross-road Finish, and Area C Intermediate summaries were written before the last Join1m change. Those four were run again from commit `9042dc539f017ae9ecc0b022a6f2301e78992946`, which is that change plus this results file. The binary is `DotNET/ProfileReport/bin/T07final`. Each new summary records that commit as `buildCommit`.

Finish fingerprints match `output/profiles/baseline/baseline.json`. Hours match the table above to the recorded digit.

- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`, 6.077 h.
- Area C: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`, 11.193 h.
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`, 191.122 h.

Area C Intermediate is unchanged by the tangent-turn rebuild. That field had no drivability warning for the rebuild to move. Deterministic hours 3.646, scheduled 4.557, drivability 0, cycle violations 0, residue 105.97 BCY / 261 cells. Fingerprint `ef0a798e725abc866910354c245082e0e4864fede19e02cc3cd2516c9e36d4c0`. The repeat in the same process returned the same hash.

## Commit

Branch `profiles`. Commit `ea11cc9b08ed5817b2eb892d1f1af4c81ada98e7`. Message: "Add Finish and Intermediate planning profiles, and keep Join1m joins tangent, without changing the default haul lists."
