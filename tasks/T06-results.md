# T06 results

## Summary

`MaxBladeUpTransitM` on `HaulBuilderOptions` is a new cap, default 0. At 0 a piece is added exactly as it is today. Above 0, a detached cut piece is left for another haul when the straight gap from the bowl already growing would push that haul's blade-up past the cap. The check runs only while the bowl is growing: the next lane, an extra upstream strip, leftover packing, and the guidance sweep. A finished haul is never split. `LineupMode` is `Current` by default, which draws today's entry and exit straights, or `Join1m`, which draws a 1 m entry where the field has room and no exit straight after cut, fill, or grade. The T03 join repair still runs after the haul list is fixed, and the drivability limits are the same ones as today. Both options live on the per-run snapshot, so a later run in the same process does not inherit them. With both options off, the four reference haul lists hash the same as T05 and the hours match T05 to the recorded digit. The fast suite is the same 10 failures as T05, plus 5 new passing tests. The Shop 2 slow gate passed. Area C at the T05 intermediate plan (band 25 mm, floor 25%, sweep on) was run with the cap at 30 m, with `Join1m`, and with both. Shop 2 was run with `Join1m` only and with the cap at 30 m only.

## Build and tests

- Build: pass. Release builds of HaulBuilder, HaulBuilder.Tests, and ProfileReport, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories. The fast suite and the slow gate were built to `DotNET/HaulBuilder.Tests/bin/T06fast/net8.0`. ProfileReport is `DotNET/ProfileReport/bin/T06`.
- `Category!=Slow`: 345 passed, 10 failed, 0 skipped, 355 total, 2 m 57 s. The five new tests are `BladeUpAndLineupTests`. T05 was 340 passed, 10 failed, 350 total.
- Slow gate `Shop2DefaultFingerprintMatchesBaseline`: passed in 12 m 55 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`. That is the library-default Shop 2 plan, not the Andy settings file.

Failed tests, the same ten as T05:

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

Settings files are the T05 files. They still do not set the cap or the lineup. The Designer trace value of 30 m stays under `ignoredAtHead` and is not applied. The reason text now says the property exists and defaults to 0, so a reader does not think the property is missing. Band, floor, sweep, cap, and lineup runs pass the flags after the settings file, so the flags win. `DrivabilityCheck.ThrowOnViolation` and the cycle check stay false. Hauls under 15% counts published hauls that are not finishing passes and whose load is under 15% of the bowl. Blade-up total and max are the guided path between cut pieces of one haul (exit, connector, and the next lineup). The haul out to the fill, the grade, and the return to the next haul are not included.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Andy, cap off, Current | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes |
| Area B | Area C settings, allow leave yes, cap off, Current | 86 | 6.077 | 7.597 | 262.50 | 64.74 | 856.62 | 713.84 | 22.89 / 52 | 0.91 / 21 | 18.606 mm | 0 | 0 | yes |
| Area C | Andy, cap off, Current | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | yes |
| Cross-road | Shop 2 settings + east road, cap off, Current | 3043 | 191.122 | 238.902 | 8210.96 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 5 | 0 | yes |
| Area C | band 25 mm, floor 25%, sweep on, cap off, Current | 75 | 4.617 | 5.771 | 200.37 | 79.52 | 917.54 | 764.61 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm | 0 | 0 | no, same plan as T05 sweep |
| Area C | that plan + cap 30 m | 73 | 4.187 | 5.234 | 181.49 | 79.84 | 896.62 | 747.18 | 105.97 / 261 | 143.64 / 1311 | 16.977 mm | 0 | 0 | no, cap is on |
| Area C | that plan + Join1m | 75 | 3.949 | 4.937 | 173.32 | 79.52 | 917.54 | 764.61 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm | 0 | 0 | no, lineup is on; haul list matches the T05 sweep |
| Area C | that plan + cap 30 m + Join1m | 73 | 3.646 | 4.557 | 159.77 | 79.84 | 896.62 | 747.18 | 105.97 / 261 | 143.64 / 1311 | 16.977 mm | 0 | 0 | no, both are on; haul list matches the cap row |
| Shop 2 | Andy, Join1m, cap off | 3036 | 158.892 | 198.615 | 6932.68 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 7 | 0 | yes, the haul list matches Finish |
| Shop 2 | Andy, cap 30 m, Current | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes, the cap dropped nothing |

Options-off fingerprints, identical to T05 and to `output/profiles/baseline/baseline.json`. Hours, diesel, roughness, residue, and land plane match the T05 summaries to the recorded digit.

- Shop 2: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`
- Area C: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Area C band 25 mm, floor 25%, sweep on, cap off, Current, matches the T05 sweep hash: `332ddf19d6f9e2c1ed1eb917195f63fda347bc1a753b5aca830757c709cfaae3`.

Area C with the cap at 30 m, with and without `Join1m`: `ef0a798e725abc866910354c245082e0e4864fede19e02cc3cd2516c9e36d4c0`. `Join1m` did not change that haul list.

### Area C step table

The first row is the T05 intermediate plan, re-run on this binary so the blade-up figures are on the same plan. The cap is 30 m. `Join1m` is on only in the rows that say so. Cycle violations are 0 on all four. Drivability warnings are 0 on all four. Hauls under 15% are 0 on all four. Pieces declined is the number of times a growing bowl refused a cut piece.

| Step | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Hauls < 15% | Residue (BCY / cells) | Land plane (BCY / cells) | Roughness | Blade-up total / max (m) | Drivability | Cycle | Pieces declined |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Intermediate, cap off, Current | 75 | 4.617 | 5.771 | 200.37 | 79.52 | 0 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm | 5531.4 / 369.3 | 0 | 0 | 0 |
| Plus cap 30 m | 73 | 4.187 | 5.234 | 181.49 | 79.84 | 0 | 105.97 / 261 | 143.64 / 1311 | 16.977 mm | 3742.5 / 268.5 | 0 | 0 | 562 |
| Plus Join1m | 75 | 3.949 | 4.937 | 173.32 | 79.52 | 0 | 69.64 / 167 | 141.62 / 1298 | 14.711 mm | 3505.5 / 207.4 | 0 | 0 | 0 |
| Plus cap 30 m and Join1m | 73 | 3.646 | 4.557 | 159.77 | 79.84 | 0 | 105.97 / 261 | 143.64 / 1311 | 16.977 mm | 2355.2 / 165.3 | 0 | 0 | 562 |

The cap takes the intermediate plan from 75 hauls and 4.617 h to 73 hauls and 4.187 h. Mean load rises from 79.52% to 79.84%. Residue past the band rises from 69.64 BCY / 167 cells to 105.97 BCY / 261 cells, and roughness from 14.711 mm to 16.977 mm. The soil the cap left off is still on the grid. `Join1m` alone keeps that haul list, that residue, and that roughness, and takes the hours from 4.617 to 3.949. Both together keep the cap's haul list and residue, and take the hours from 4.187 to 3.646. The target of 4.5 deterministic hours with drivability 0 and cycle violations 0 is met by the cap row, the `Join1m` row, and the both row. The intermediate row itself is 4.617 h.

Options-off blade-up, measured the same way, cap off: Area B 9613.1 m total, longest haul 1014.8 m. Area C 13655.2 m total, longest haul 2119.0 m. Shop 2 181911.3 m total, longest haul 2544.2 m. Cross-road 235049.7 m total, longest haul 44948.4 m.

### Shop 2 Finish, then Join1m, then the cap

Finish is the options-off row. `Join1m` keeps the Finish fingerprint, the cut, the dumped volume, the residue, the land plane, and the roughness. Deterministic hours go from 182.000 to 158.892, a drop of 23.107 h. Scheduled hours go from 227.500 to 198.615. Diesel goes from 7823.86 to 6932.68, a drop of 891.18. `whole_plan sequence_failures=0`, and the messages have no failed-route repack. Drivability warnings go from 6 to 7. Cycle violations stay 0.

The Finish warnings are heading jumps where an exit straight meets ManualAssist: five where ExitCut meets ManualAssist (routes 513 and 2558) and one where ExitFill meets ManualAssist (route 1449). With the exit straight gone, the jumps sit on the work: four where Fill meets ManualAssist (routes 180 and 236) and two where Cut meets ManualAssist (routes 2893 and 2953). One warning is new: route 427, a heading jump where TurnToGrade meets LineupGrade. The limits were not loosened. The run returns the plan.

The cap at 30 m on Shop 2, Finish otherwise, declines 0 pieces. The haul list, the hours, the diesel, the roughness, and the drivability warnings are the Finish row. The guided blade-up between cut pieces is still 181911.3 m, longest haul 2544.2 m. The cap looks at the straight gap at the moment a piece is added. On this field those straight gaps stay inside 30 m, so nothing is refused. The guided connector between the same pieces is much longer than that straight gap.

### No haul is split after it is built

`HaulSequenceSplitter` and `BladeUpHaulBudget` are not in the tree. A search of `DotNET` for both names returns nothing. `BladeUpCap.Allows` returns false before the piece is appended. It does not rewrite a pass. The test `BladeUpAndLineupTests.CapOn_LeavesTheFarPieceForAnotherHaul` builds two cut blocks about 5 m apart. With the cap off they share a haul. With the cap at 2 m no pass contains both cells, each cell is still on some pass, and the declined count is above 0. Shop 2 with the cap at 30 m stays at 3036 hauls, the same fingerprint as Finish. The old split, which turned full bowls into pairs of partial loads, did not return.

## Acceptance checks

- Options off, four fingerprints match `baseline.json`, hours unchanged from T05: PASS. Hashes and hours above. Shop 2, Area B, Area C, and cross-road match the T05 numbers to the recorded digit.
- Fast suite no worse than T05: PASS. 345 passed, 10 failed, the same ten names. Five new tests passed.
- Shop 2 slow gate: PASS. `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`, 12 m 55 s.
- No haul is split after it is built: PASS. Checked as written above.
- Area C step table: PASS. Table above. Drivability 0 and cycle violations 0 on every row.
- Shop 2 `Join1m` and cap-30 rows next to Finish: PASS. Table above. `Join1m` keeps the fingerprint and saves 23.107 h. The cap keeps the fingerprint and changes the hours by nothing.
- Target, not a gate, Area C at or under 4.5 deterministic hours with drivability 0 and cycle violations 0: met by the cap row (4.187 h), the `Join1m` row (3.949 h), and both (3.646 h). The intermediate row is 4.617 h. `Join1m` alone keeps the intermediate residue and roughness. The cap rows leave more residue.

## Anything outside the brief

The four settings files used to say `MaxBladeUpTransitM` had no property at HEAD. The property now exists, so that sentence would be false. The reason text says the file does not set it, the default is 0, and the 30 m in the Designer trace is not applied. The files still do not turn the cap on.

`ProfileReport` gained `--max-blade-up-m` and `--lineup-mode`. The summary and `stats.txt` now include the cap, the lineup mode, blade-up total, blade-up max, and pieces declined. The blade-up message is added to the result only when the cap is above 0, so an options-off trace does not grow a new line.

## Questions / concerns for the architect

- The cap is `HaulBuilderOptions.MaxBladeUpTransitM`, default 0. It is not `Optimization.MaxBladeUpTransitM`. Commit `78b9db1` put a 30 m default on the optimizer and then split finished hauls. That split is not in this tree. The settings files still do not apply the Designer's 30 m.
- The distance used to accept or refuse a piece is a straight line: a lane change is the cell gap times the grid size, a top-up adds that strip's own accepted lane-change metres, leftover packing uses the gap it already computed, and the sweep uses the gap between piece centroids. It is not the U-turn arc and it is not the guided connector. That is why Shop 2 at 30 m declines 0 pieces while the guided path between cut pieces still reaches 2544.2 m on the longest haul.
- The reported blade-up is that guided path, measured after guidance, and it does not change the haul list. On cross-road the longest haul is 44948.4 m. The field total is 235049.7 m, which is 13% of the 1,849,476 m guidance distance. Shop 2's 181911.3 m is 10% of its 1,747,218 m guidance distance, and Area C's 13655.2 m is 14% of its 95,631 m. The totals sit in a narrow band. The cross-road maximum is the outlier.
- Pieces declined counts each refusal while a bowl is growing, including a strip that is then refunded and a later try that also refuses. Area C at 30 m reports 562 declines and the published haul count falls by 2, from 75 to 73. The counter is not the number of pieces left off the route. Probe ranking uses the same refusal and does not increment the counter. Fill pieces are not capped.
- `Join1m` shortens the entry to 1 m where the field has room and sets the exit preferred length to 0. Grade runs are adjusted after the fill is reversed. They are not prepared a second time, so the work centreline is not retreated again. `AimRibbonHaul` still drops the ribbon's fill entry and the last cut exit. On Shop 2 that leaves one new heading jump, route 427, where TurnToGrade meets LineupGrade. The other warnings moved from the exit straight onto the work face. The count goes from 6 to 7. Whether Finish jobs should use `Join1m` depends on whether that extra warning is acceptable against the 23.107 h and $891.18.
- A cap of 0 and `LineupMode.Current` do not enter the new branches. The four options-off fingerprints are the evidence.

## Output locations

- `output/profiles/T06/shop2`, `area-b`, `area-c`, `cross-road` — options off. Each has `summary.json`, `trace.txt`, `stats.txt`, `messages.txt`, `drivability.txt`, `cycle.txt`, and `predicted.agd`.
- `output/profiles/T06/area-c-band25-floor-sweep` — the T05 intermediate plan on this binary.
- `output/profiles/T06/area-c-band25-floor-sweep-cap30` — that plan plus the cap at 30 m.
- `output/profiles/T06/area-c-band25-floor-sweep-join1m` — that plan plus `Join1m`.
- `output/profiles/T06/area-c-band25-floor-sweep-cap30-join1m` — that plan plus both.
- `output/profiles/T06/shop2-join1m` — Shop 2 Finish settings with `Join1m`.
- `output/profiles/T06/shop2-cap30` — Shop 2 Finish settings with the cap at 30 m.
- Fast suite and slow gate: `DotNET/HaulBuilder.Tests/bin/T06fast/net8.0`.
- ProfileReport: `DotNET/ProfileReport/bin/T06`.

## Commit

Branch `profiles`. Commit `595bb14a1d98bf5667aa064271f161d5753df75b`. Message: "Add an off-by-default blade-up cap and a 1 m lineup, without changing the default haul lists."
