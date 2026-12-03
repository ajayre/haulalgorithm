# T04 results

## Summary

`GradeToleranceMm` is a new option, default 0. At 0 the planner uses the finish tolerance exactly as it does today, and the four reference haul lists hash the same as T03. Above 0, a cell is scraper work only while the remaining cut or fill is past the band. Road and pan cells stay on the finish tolerance (10 mm). The published join repair is unchanged. A second repair that refuses curves which leave the field is kept only so the warning count can be compared. That count is reported for Shop 2 and the cross-road field.

Band off: all four fingerprints match `baseline.json`. The fast suite is the same 10 failures as T03, plus 6 new passing tests. The Shop 2 slow gate passed. Area C at 25 mm, Shop 2 at 25 mm, and cross-road at 25 mm all finished. The cross-road finish check passed, and the pan cells on that check are inside 10 mm.

## Build and tests

- Build: pass. Release builds of HaulBuilder, HaulBuilder.Tests, and ProfileReport, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories. The fast suite was built to `DotNET/HaulBuilder.Tests/bin/T04fast2/net8.0` so the sample AGD path still resolves. The slow gate used `bin/T04slow/net8.0`. ProfileReport for the band-on runs is `DotNET/ProfileReport/bin/T04b`.
- `Category!=Slow`: 335 passed, 10 failed, 0 skipped, 345 total, 3 m 6 s. The six new tests are `GradeToleranceTests`. They were re-run after the stitch-distance correction below.
- Slow gate `Shop2DefaultFingerprintMatchesBaseline`: passed in 14 m 42 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`. That is the library-default Shop 2 plan, not the Andy settings file.

Failed tests, the same ten as T03:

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

Settings files are the T03 files. `GradeToleranceMm` stays 0 in those files. The Designer trace value of 25 mm is recorded under `ignoredAtHead` and is not applied. Band-on runs pass `--grade-tolerance-mm 25` after the settings file, so 25 wins. `DrivabilityCheck.ThrowOnViolation` and the cycle check stay false. Band-off residue and land plane use the 10 mm finish tolerance, so those columns match T03. Band-on residue is volume still past the band. Road cells stay on 10 mm. Land-plane volume is inside the band and off grade.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Andy, band off | 3036 | 182.000 | 227.500 | 7823.86 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 6 | 0 | yes |
| Area B | Area C settings, allow leave yes, band off | 86 | 6.077 | 7.597 | 262.50 | 64.74 | 856.62 | 713.84 | 22.89 / 52 | 0.91 / 21 | 18.606 mm | 0 | 0 | yes |
| Area C | Andy, band off | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | yes |
| Cross-road | Shop 2 settings + east road, band off | 3043 | 191.122 | 238.902 | 8210.96 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 5 | 0 | yes |
| Area C | same settings, band 25 mm | 133 | 6.764 | 8.455 | 291.84 | 44.48 | 910.10 | 758.42 | 76.89 / 203 | 150.33 / 1370 | 15.307 mm | 0 | 0 | no, band is on |
| Shop 2 | same settings, band 25 mm | 2993 | 176.777 | 220.972 | 7586.08 | 99.86 | 45981.04 | 38317.53 | 360.33 / 473 | 983.95 / 9119 | 20.308 mm | 4 | 0 | no, band is on |
| Cross-road | same settings + east road, band 25 mm | 3037 | 301.473 | 376.842 | 12933.04 | 99.26 | 46377.49 | 38647.91 | 118.32 / 359 | 127.85 / 3278 | 12.192 mm | 4 | 0 | no, band is on |

Band-off fingerprints, identical to T03 and to `output/profiles/baseline/baseline.json`:

- Shop 2: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`
- Area C: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Band-on fingerprints:

- Area C 25 mm: `a0b31383cb82b73b7dba4d30a4b36244f6908f96f490937ee4db2dd4127eb074`
- Shop 2 25 mm: `66d188fe4f643b55c36a997e2d8fbe31d2e56f0131d4b500f41c2890cd644d23`
- Cross-road 25 mm: `7535ab3d24a14887160108492696ed4fdcd74df0786796f8743590ce4d6c95e3`

Cycle violations, unchanged on the band-off runs: Area B 1, Area C 16, Shop 2 0, cross-road 0. Area C at 25 mm has 0.

Area C at 25 mm, split of the table cells. Residue is past the band. Land plane is inside it. Cut is ground still above the design. Fill is ground still below it.

- Residue cut 48.00 BCY, residue fill 28.89 BCY.
- Land-plane cut 73.25 BCY, land-plane fill 77.08 BCY, largest land-plane deviation 25.000 mm.

Shop 2 at 25 mm, roughness and cells past 25 mm, next to the band-off baseline. This row is the report the brief asked for. It is not asked to match the T01 texture run.

- Band off: roughness 8.479 mm, 105 cells beyond 25 mm.
- Band 25 mm: roughness 20.308 mm, 473 cells beyond 25 mm.
- T01, commit `69160a4` as Andy ran it (grade 25 mm plus the 15% publish floor and the 30 m blade-up cap): roughness 19.684 mm, 618 cells beyond 25 mm.

Shop 2 at 25 mm land plane: cut 427.34 BCY, fill 556.61 BCY, largest deviation 25.000 mm. Residue is all cut, 360.33 BCY, and no fill.

Cross-road at 25 mm. The road finish check passed. The worst pan cell on that check is 7.36 mm. The worst non-pan cell on that check is 9.91 mm. Both are inside the 10 mm road tolerance. Land plane: cut 68.15 BCY, fill 59.70 BCY, largest deviation 9.91 mm. Residue: cut 20.75 BCY, fill 97.58 BCY. Cells beyond 25 mm: 81, the same count as the band-off run.

### Connectors that leave the field

Measured on the band-off runs, which are the T03 repair. The published path is the one that may leave. A step with both ends outside counts its full length. A step with one end inside counts half. A connector that touches two sides is counted on both, so the side counts add to more than the connector count. Area B and Area C allow leaving, so the refused-repair warning count was not measured there.

Shop 2, leave not allowed. Published drivability warnings: 6.

- Connectors whose centreline leaves the field: 822.
- Metres of those centrelines outside the mask: 27,749.7 m.
- Farthest point: 18.74 m, west.
- Sides: north 114, east 335, south 172, west 436.
- If those curves are refused and the join falls back: 631 drivability warnings.
- Warnings that come back: 625 (631 minus the 6 that are still published). 631 is the same count T03 recorded before any join was rebuilt.

Cross-road, leave not allowed. Published drivability warnings: 5. Road finish passed on this same run.

- Connectors whose centreline leaves the field: 868.
- Metres outside: 28,919.5 m.
- Farthest point: 20.85 m, west.
- Sides: north 130, east 350, south 189, west 441.
- If those curves are refused: 651 drivability warnings.
- Warnings that come back: 646 (651 minus 5). T03 recorded 652 heading-jump warnings before the repair, so this counterfactual is one warning lower.

## Acceptance checks

- Item 0, Shop 2 leave-field numbers: PASS. 822 connectors, 27,749.7 m outside, farthest 18.74 m west, all four sides, 625 warnings come back (631 if leaving is refused, 6 published).
- Item 0, cross-road leave-field numbers: PASS. 868 connectors, 28,919.5 m outside, farthest 20.85 m west, all four sides, 646 warnings come back (651 if leaving is refused, 5 published).
- Band off, four fingerprints equal `baseline.json`: PASS. Hashes above.
- Fast suite no worse than T03's 10 failures: PASS. Same 10 names. 335 passed, 10 failed.
- Shop 2 slow gate: PASS. `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`.
- Area C band 25 mm table row: PASS. Row above. Land-plane max 25.000 mm. Cycle violations 0.
- Shop 2 band 25 mm roughness and cells beyond 25 mm, next to baseline: PASS. 20.308 mm and 473 cells, against 8.479 mm and 105 cells.
- Cross-road band 25 mm road finish, road cells to 10 mm: PASS. Finish check passed. Worst pan cell 7.36 mm. Worst non-pan cell on that check 9.91 mm.

## Anything outside the brief

The cleanup stitch was already repairing the join between the main plan and the cleanup plan, then storing the sum of the two old lengths. Timing compares that stored length with the repaired centreline. Area C at 25 mm missed the check (`Timed distance does not reconcile with lifecycle distance`) and the run threw before hours were built. The stored length is now the repaired centreline. The geometry of the join is the same. Band-off fingerprints were measured before that one-line change and already matched. The fast suite was run again after it.

`RequireFinish` takes an optional grade band, default 0. When the band is wider than the finish tolerance, a non-pan cell that no road owns is checked against the band. Pan cells and owned road cells stay on the finish tolerance. Without that, the cross-road band-25 run would throw on open field that the band is allowed to leave.

The end-surface report now also stores land-plane cut, land-plane fill, the largest land-plane deviation, and residue cut and fill. Band off, the existing residue and land-plane totals are unchanged. ProfileReport writes those figures, the leave-field count, and the finish-check errors into `summary.json` and `stats.txt`.

## Questions / concerns for the architect

- Road cells are pan cells (`PanM` above 1e-5) and cells with an owner index. The rest of the field uses the band. The global grade tolerance is not overwritten with the road tolerance. Marking every valid cell as a road would have turned the band off on the whole cross-road field.
- `LandPlaneMaxMoveMm` stays at its own default (25 mm). It was not tied to `GradeToleranceMm`. Tying them would have changed band-off plans.
- A cell already inside the band is cleared before thin-cut and correcting. A cell still past the band that those stages reach is finished toward the existing tolerance, which includes the tail inside the band. Shop 2 and Area C at 25 mm have a land-plane max of 25.000 mm, so a lot of ground stops on the band. Cross-road at 25 mm has a land-plane max of 9.91 mm.
- Beyond-band scraps that cleanup cannot pack stay unplanned residue. They are not handed to the finishing list. Sub-band scraps are stripped off the published trips and are not packed into a new scraper haul.
- Area C at 25 mm hauls less (cut 1018.85 BCY down to 910.10) and the residue past 25 mm (76.89 BCY, 203 cells) is larger than the band-off residue past 10 mm (20.13 BCY, 80 cells). The wider band did not only relabel soil. Some ground past 25 mm is no longer on a haul.
- Cross-road at 25 mm keeps almost the same cut (46447 BCY to 46377) and goes from 191.122 h and $8210.96 to 301.473 h and $12933.04. Leaving connectors go from 868 to 1429. The extra time is path, not volume.
- Shop 2 at 25 mm is rougher than the T01 Andy run (20.308 mm and 473 cells past 25 mm, against 19.684 mm and 618 cells). This task did not bring the 15% publish floor or the 30 m blade-up cap from `78b9db1`.
- Outside metres use half the length of a sample that straddles the mask. The sample spacing is the connector's own spacing.
- The refused-repair warning count is one issue per failing route, the same unit as the published 6 and 5.
- The cross-road finish check and the roughness report still score different cells. T03 already noted that. The finish check skips excluded cells and scores the pan on its own target. The roughness report scores every valid cell against `Grid.Target`. Band off, the finish check's worst non-pan cell was 1.44 mm while the roughness report still had 379 cells past 10 mm.

## Output locations

- `output/profiles/T04/shop2`, `area-b`, `area-c`, `cross-road` — band off. Each has `summary.json`, `trace.txt`, `stats.txt`, `messages.txt`, `drivability.txt`, `cycle.txt`, and `predicted.agd`.
- `output/profiles/T04/area-c-band25`, `shop2-band25`, `cross-road-band25` — band 25 mm, same files.
- Fast suite: `DotNET/HaulBuilder.Tests/bin/T04fast2/net8.0`. Slow gate: `bin/T04slow/net8.0`.

## Commit

Branch `profiles`. Commit `2971e57fae2c1a5dd087d7e096844edeee091888`. Message: "Add an off-by-default grade band and measure leaving connectors, without changing the default haul lists."
