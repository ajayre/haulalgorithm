# T13 results

## Summary

When `AllowLeaveField` is false, the published guidance is rewritten after the haul list is fixed and after join repair. The machine footprint (14 ft, 7 ft either side of the centreline) is kept inside the valid-cell mask. A blade-down lane that runs along a wall shifts inward. A blade-down lane that runs toward a wall curves its last part on the tractor's turning circle, blade down. Blade-up connectors are rebuilt with the existing hard-wall join, an in-field Dubins word, the connector planner, or the transit planner with exterior curves refused. Driving stays forward, and a heading correction stays inside the 30° operator limit. A join that none of those builders can keep inside is not drawn. It is a forward manual assist when one of them produces one, otherwise a drivability warning that names the route and the location. Cells the new geometry no longer covers stay on the haul list and are left on the end surface. A run with `AllowLeaveField` true is not rewritten.

Shop 2 Finish, Area C Finish leave-off, Area C Intermediate leave-off, and the cross-road Finish run keep their haul-list fingerprints, and the T12 measure reports 0 m of centreline and 0 m of footprint outside the mask. Leave-on Area C Finish, Area C Intermediate, and Area B match T11b on every `summary.json` number compared below. Residue on every leave-off field rose by more than 25%. Deterministic hours fell, because a deleted join is absent from the timed path. The fast suite has 10 failures, above the budget of 4. Not every acceptance check passed.

## Build and tests

- Build: pass (Release). The pre-existing SixLabors.ImageSharp 2.1.7 NU1902 and NU1903 warnings remain.
- Tests: `HardWallGuidanceTests` and `LifecyclePlannerTests` — 22 passed, 0 failed, 0 skipped (847 ms). The five hard-wall tests cover the inward shift, the curved end, a connector rebuilt inside, a connector that warns and is not drawn outside, and a leave-on run that does not move.
- Fast suite (`Category!=Slow`): 376 passed, 10 failed, 0 skipped, 386 total, 3 m 59 s.
- Failed test names:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — already failed in the earlier fast suite (374 passed, 4 failed, 378 total).
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — same earlier suite.
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — same earlier suite.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — same earlier suite.
  - `MinimumWorkLengthTests.Run_MinimumWorkLengthOff_MatchesTinyPositiveLength` — new. Re-run on this build throws `InvalidOperationException` from `HaulBuilderEngine.PublishDrivability` (`HaulBuilderEngine.cs:1496`). The message is heading jumps where the deleted connector used to join two segments (including 180° where Fill meets Grade), then "no forward path stays inside the field" because the turn exceeds 30°, an anchor is closer to the boundary than the footprint allows, or the footprint does not fit. Tests set `DrivabilityCheck.ThrowOnViolation`.
  - `RouteGuidanceImageTests.RouteGuidanceImageCount_EmitsOnePngPerRoute` — new. Same throw site. The quiet suite run did not print this test's message.
  - `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages` — new. Same throw site. Message not printed by the quiet suite run.
  - `SkipGuidanceTests.Run_IncludeGuidanceCsvFalse_OmitsTextAndKeepsDistance` — new. Same throw site. Message not printed by the quiet suite run.
  - `MinimumWorkLengthTests.Run_ReportsCutFillImbalanceWarning` — new. Same throw site. Message not printed by the quiet suite run.
  - `EngineCacheReleaseTests.Run_Twice_LeavesNoCacheEntriesAndRepeatsThePlan` — new. Same throw site. Message not printed by the quiet suite run.

## Reference runs

Settings: Shop 2 Finish uses `settings/shop2.json` (`allowLeaveField` false). Both Area C leave-off runs use `output/profiles/T11b/area-c-noleave.json` (`allowLeaveField` false). Intermediate adds `--plan-profile Intermediate`. Leave-on Area C uses `settings/area-c.json` (`allowLeaveField` true). Area B uses `settings/area-b.json` (`allowLeaveField` true). Cross-road uses `settings/cross-road.json` (`allowLeaveField` false) with `--east-road`. Shop 2 entry 1 m/0 with leave on was not run: `settings/shop2.json` does not allow leaving. AgGrade Designer was not edited.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish, leave off | 3036 | 165.8935713093921 | 207.3669641367401 | 7205.65763574932 | 99.860 | 46642.145 | 38868.454 | 185.611 / 150 | 13.662 / 455 | 13.950 | 3011 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area C | Finish, leave off | 152 | 7.013014699534842 | 8.766268374418551 | 310.9558907723059 | 43.190 | 1010.386 | 840.991 | 81.799 / 216 | 7.286 / 178 | 14.639 | 637 | 0 | yes, `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7` |
| Area C | Intermediate, leave off | 78 | 3.10374690606809 | 3.8796836325851123 | 138.10574710908185 | 76.148 | 913.776 | 761.472 | 123.415 / 235 | 142.007 / 1294 | 20.992 | 284 | 0 | yes, `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640` |
| Shop 2 | Cross-road Finish, leave off | 3043 | 174.00285816295224 | 217.50357270369028 | 7550.140531948829 | 99.214 | 46447.352 | 38706.126 | 199.051 / 421 | 0.717 / 20 | 16.969 | 3144 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |
| Area C | Finish, leave on | 163 | 11.192883502224522 | 13.991104377780653 | 487.4343500963713 | 40.629 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 | 0 | 0 | yes, identical to T11b `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Area C | Intermediate, leave on | 75 | 3.753057837822326 | 4.691322297277908 | 164.98203896521923 | 78.353 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 | 0 | 0 | yes, identical to T11b `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` |
| Area B | Finish, leave on | 86 | 6.0774286944519735 | 7.596785868064966 | 262.50340006107353 | 64.745 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 | 0 | 0 | yes, identical to T11b `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |

Manual assists, from the published lifecycle trace: Shop 2 184 (T12 was 653), Area C Finish leave-off 46 (T12 was 156), Area C Intermediate leave-off 2 (T12 was 26), cross-road 189 (T11b was 688). `hardwall.txt` counts the assists this rewrite added: Shop 2 183, Area C Finish 46, Intermediate 2, cross-road 189. The Shop 2 trace is one higher than the added count.

Cross-road has `allowLeaveField` false, so it is a hard-wall run. It is not in the leave-on identity set. Its haul list, cut, dumped volume, mean load, land plane, and cycle-violation count match T11b. Its hours, diesel, residue, roughness, assists, and warnings do not.

## Acceptance checks

- Shop 2 Finish fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`: PASS. Centreline outside 0 m, footprint outside 0 m (0 stretches). Deterministic hours 165.8935713093921 versus T12 182.00968464817942 (−8.8545%). Scheduled 207.3669641367401 versus 227.51210581022428. Diesel $7205.65763574932 versus $7824.314742177686. Manual assists 184 versus 653. Drivability warnings 3011 versus 8. Of those 3011, 1494 are heading jumps, 1509 are "no forward path stays inside", and 8 are curvature on Fill. T12's 8 were heading jumps.
- Area C Finish leave-off fingerprint `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7`: PASS. Centreline outside 0 m, footprint outside 0 m. Deterministic hours 7.013014699534842 versus T12 9.917044229602318 (−29.2832%). Scheduled 8.766268374418551 versus 12.396305287002898. Diesel $310.9558907723059 versus $420.59254693024. Manual assists 46 versus 156. Warnings 637 versus 0 (304 heading jumps, 333 "no forward path stays inside"). Cycle violations stay 4.
- Area C Intermediate leave-off fingerprint `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640`: PASS. Centreline outside 0 m, footprint outside 0 m. Deterministic hours 3.10374690606809 versus T12 3.9698058251455612 (−21.8162%). Scheduled 3.8796836325851123 versus 4.962257281431952. Diesel $138.10574710908185 versus $171.7399847015956. Manual assists 2 versus 26. Warnings 284 versus 0 (172 heading jumps, 112 "no forward path stays inside").
- Decision 2 and 3 cells left on the end surface, from `hardwall.txt`. Planned cells are cells that carry haul depth. BCY is that depth times the cell area. Geometric cells are the uncovered set before that volume filter. Edge cells are planned offset cells on the mask edge.
  - Shop 2: offset 17 cells (16 edge, 17 geometric) 41.19699 BCY; curved 0 cells, 0 BCY; clipped (decision 5, not drawn) 16 cells (16 geometric) 25.823725 BCY. Withheld 33. Residue 185.61067681223574 BCY / 150 cells versus T12 118.58996171511757 / 121 (+56.5147%). Roughness 13.950129362081363 mm versus 8.47858957805003 mm. Land plane unchanged at 13.662039880771395 BCY / 455 cells.
  - Area C Finish leave-off: offset 54 cells (43 edge, 54 geometric) 36.088098 BCY; curved 2 cells (2 geometric) 1.259827 BCY; clipped 21 cells (22 geometric) 6.72497 BCY. Withheld 78. Residue 81.7993992342114 / 216 versus T12 37.54818522052344 / 144 (+117.8518%). Roughness 14.639356762490241 mm versus 8.624906179961043 mm. Land plane 7.286072167870079 / 178 versus 7.464390450124803 / 183.
  - Area C Intermediate leave-off: offset 67 cells (56 edge, 68 geometric) 47.26301 BCY; curved 0; clipped 0. Withheld 68. Residue 123.41507717416404 / 235 versus T12 74.00148521972218 / 181 (+66.7738%). Roughness 20.992288892575086 mm versus 14.965752787619762 mm. Land plane 142.0074029169264 / 1294 versus 144.15798508348212 / 1310.
- Cross-road fingerprint `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`: PASS, same as T11b. Centreline outside 0 m, footprint outside 0 m. Deterministic hours 174.00285816295224 versus T11b 191.19351696658106 (−8.9912%). Scheduled 217.50357270369028 versus 238.99189620822634. Diesel $7550.140531948829 versus $8213.966775850002. Residue 199.05131865179314 / 421 versus 120.3397364635835 / 379 (+65.4078%). Roughness 16.96908735690358 mm versus 11.93067511187578 mm. Land plane unchanged at 0.7174111652318224 BCY / 20 cells. Offset 18 cells (17 edge) 38.70679 BCY; curved 1 cell 3.558313 BCY; clipped 23 cells 36.446479 BCY. Warnings 3144 versus 10 (1541 heading jumps, 1602 "no forward path stays inside", 1 curvature on Fill).
- Leave-on identical to T11b: PASS for Area C Finish, Area C Intermediate, and Area B. Every `summary.json` field matches except the run name, output directory, wall-clock seconds, and build commit. Shop 2 entry 1 m/0 leave-on: skipped, because `settings/shop2.json` has `allowLeaveField` false.
- Hours rise above 10%: did not occur. Hours fell on every leave-off field. The shorter clock is the deleted joins missing from `GuidanceTiming`. It is not a shorter drive.
- Residue rise above 25%: occurred on Shop 2 (+56.5147%), Area C Finish leave-off (+117.8518%), Area C Intermediate leave-off (+66.7738%), and cross-road (+65.4078%). Reported for the architect. The runs were finished.
- Fast suite failures not above 4: FAIL. 10 failed, 376 passed, 386 total. Six are new throws from decision 5 on the minimal synthetic field. The four named above were already failing.
- Unit tests for decisions 1–5: PASS. Five tests, included in the 22 above.

## Anything outside the brief

`TransitPlanner.Connect` takes `RefuseExteriorCurves`, default false, and the connect cache key includes it. Haul search does not pass it, so search stays on the previous path. The published hard-wall rebuild passes true.

New geometry is inset by an extra 0.05 m so a 0.1 m sample does not sit on a cell edge that fails `ContainsWorldXy`. Keeping an existing path uses the T12 measure (`ContainsWorldXy` on the centreline and both lateral offsets) and does not require that extra inset.

A replacement connector is also required to meet the existing 8° heading-join check. That check is inside the 30° operator limit. A published replacement then does not itself fail `DrivabilityCheck`.

Cells whose geometry was removed because it could not stay inside (decision 5) are withheld from the end-surface replay in their own count, separate from the offset strip and the curved end. They stay on the haul passes, so the fingerprint does not change. `LifecyclePlanner.Build` takes the equipment width so this stage can read it. Leave-on runs do not read it.

`Build_HeadingPastOperatorLimit_JoinsStraight` no longer expects the two cuts and the transit that sat outside the footprint. It expects the lifecycle to succeed, a warning, and 0 m outside on the centreline and the footprint.

## Questions / concerns for the architect

Deleting a connector that cannot stay inside removes the only join those four builders produced. The published path then has heading jumps, often 180° where Fill meets Grade. Designer runs warn and continue (Shop 2 3011, Area C Finish 637, Intermediate 284, cross-road 3144). Tests throw, so the fast suite is 10 failures. On the synthetic field the builders return nothing because the required heading correction is past 30° (measured corrections in an earlier diagnostic include 159.9°, 180.0°, and 30.0° against 175.0°), every minimum-radius Dubins word leaves the field, or the footprint does not fit. No other connector was added.

The deterministic clock fell (Shop 2 −8.8545%, Area C Finish −29.2832%, Intermediate −21.8162%, cross-road −8.9912%) because those missing joins are not in the timed path.

Residue rose past 25% on all four leave-off fields, and roughness rose with it. Shop 2 land plane did not change. Most of the Shop 2 volume withheld from the end surface is clipped geometry (25.823725 BCY), not a curved lane end (0 BCY). Curved-end residue is 2 cells on Area C Finish and 1 cell on cross-road.

A lane shifted parallel to a straight wall still covers the interior cell centres the old swath covered. The offset strips above are the cells that do not.

Cross-road is a hard-wall run because its settings forbid leaving. Shop 2 entry 1 m/0 leave-on was skipped for the same reason.

## Output locations

- `output/profiles/T13/shop2-finish/` — `summary.json`, `boundary.txt`, `hardwall.txt`, `trace.txt`, `drivability.txt`, `stats.txt`, `predicted.agd`
- `output/profiles/T13/area-c-finish-noleave/` — same set
- `output/profiles/T13/area-c-intermediate-noleave/` — same set
- `output/profiles/T13/cross-road-finish/` — same set
- `output/profiles/T13/area-c-finish-leave/` — `summary.json` and the usual report (no `hardwall.txt`; leaving is allowed)
- `output/profiles/T13/area-c-intermediate-leave/` — same
- `output/profiles/T13/area-b-finish/` — same

`boundary.txt` is the T12 measure. `hardwall.txt` is the offset, curved, and clipped counts. Output dumps were not committed.

## Commit

Branch `profiles`. Work commit hash is filled in by the follow-up commit. Message: "Keep the machine footprint inside the field when leave-field is off, without changing the haul list."
