# T11 results

## Summary
`HaulMultiRouteExchangeOptimizer` and `HaulCycleChainOptimizer` are gone, along with the null result that T10b left in the engine, the result properties that named them, their tests, and the bench calls that still named them. `WhiteBoxToolsPath` and `WhiteBoxToolsWorkDirectory` are gone. The ponding stage always uses the in-process analyser. Those deletions do not change a plan. `AllowLeaveField = false` still throws on Area C, and `ClusterModeLoadFraction = 0` still throws on Area C Intermediate. Both are reported below and were left as they are.

The five T10e reference runs match T10e in every summary field that run recorded. Cross-road keeps the T09 haul list. Its hours already differed from the T09 figure before this task, and they are unchanged by this task.

## Build and tests
- Build: pass. `HaulBuilder.sln` and `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: the fast suite (`Category!=Slow`, Release) reported 372 passed, 4 failed, 0 skipped, 376 total, duration 4 m. T10e’s quiet count was 377 passed, 4 failed, 381 total. Five tests were deleted, which is the whole difference.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.

Deleted tests:
- `HaulMultiRouteExchangeOptimizerTests.ThreeRoutePoolMovesRemoteFillToRouteAlreadyWorkingThere`
- `HaulMultiRouteExchangeOptimizerTests.ExchangeIsDeterministic`
- `HaulMultiRouteExchangeOptimizerTests.UnprofitableTransactionLeavesEveryRouteUnchanged`
- `HaulCycleChainOptimizerTests.WholeFillSwapReducesProductionObjectiveAndConservesWork`
- `PondingTests.ExplicitMissingWhiteBoxToolsPath_FailsBeforeRouteMutation`

`DotNET/Bench/Bench.csproj` still does not compile. The remaining errors are in `MakeLevelingAnimation.cs` (`ZoneCount`, `PixelsPerCell`) and in two `RenderCoverageRunsPng` calls that pass `pixelsPerBin`. Those lines were not part of the optimizer removal. The bench no longer names either deleted class.

## What changed
Nothing calls the two optimizers from the engine. The engine kept a null `HaulMultiRouteExchangeOptimizer.Result` so a later message could stay quiet, and it kept `HaulCycleChainOptimization` and `HaulCycleChainPromoted` on the result. Those members, both classes, and both test files are deleted. The bench flags `--multi-route-exchange` and `--joint-chain`, and the code that ran them, are deleted with them. The classes contained their own helpers. No helper in another file existed only for them.

`WhiteBoxToolsWorkDirectory` was assigned in `CopyPonding` and had no other library read. `WhiteBoxToolsPath` was read in `Ponding.CreateAnalyser`: a set path was checked for a file, and the method then returned `new InProcessPondingAnalyser()` either way. Both properties, the catalogue rows, the copy, and that check are removed. `CreateAnalyser` now returns the in-process analyser directly.

## Reference runs
Settings files: `settings/shop2.json`, `settings/area-c.json`, `settings/area-b.json`, `settings/cross-road.json`. Cross-road adds the east road. The entry run uses `--lineup-mode Join1m` (1 m entry, exit 0). Intermediate uses `--plan-profile Intermediate`. Ponding uses `Ponding.Optimize = true` on Area C Finish. Every other option is the settings file and the profile.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness mm | Drivability warnings | Hauls with cut but no dump | Matches T10e? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 8 | 0 | yes, every summary field |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 0 | 0 | yes, every summary field except the printed entry feet |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.629 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 | 0 | 0 | yes, every summary field |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 78.353 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 | 0 | 0 | yes, every summary field |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.745 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 | 0 | 0 | yes, every summary field |
| Cross-road | Finish | 3043 | 191.194 | 238.992 | 8213.97 | 99.214 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 | 10 | 0 | fingerprint matches T09; hours differ from the brief’s 191.122 |

Shop 2 Finish deterministic hours are 182.00968464817942 and diesel is $7824.314742177686. Manual assists are 653. The entry run is 158.98647418805032 h and $6936.826649069335, with 220 assists. Its summary stores the entry at 3.280839895013123 ft. The T10e file stores 3.28083989501312 ft. The fingerprint `44540fe7…` matches, and so does every other summary field. Area C Finish is 11.192883502224522 h and $487.4343500963713, fingerprint `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`. Area C Intermediate is 3.753057837822326 h and $164.98203896521923, fingerprint `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06`. Area B is 6.0774286944519735 h and $262.50340006107353, fingerprint `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`. Each of those deltas against T10e is zero, apart from the entry-feet digits above.

Cross-road deterministic hours are 191.19351696658106 and diesel is $8213.966775850002. Scheduled hours are 238.99189620822634. Mean diesel load is 71.30545058864493 percent. Manual assists are 688. The fingerprint is `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`, the same as T09. The same command on the code from before these edits produced the same hours, the same diesel, the same 688 assists, and the same fingerprint. The brief’s 191.122 h and $8210.96 are the T09 run (191.12178561405696 h, $8210.963899388704). T10e did not publish a cross-road run. This task did not move it.

## Ponding, before and after Part 1
Area C Finish, `Ponding.Optimize` on, same settings file. The summary message is the same before and after the deletions:

`Ponding summary (PeakVolume): penalty=22.963434->10.104717, peak=10.10 BCY at pass 25, mean_avg_depth=0.009453 m, max_depth=0.064 m, outlets=237, T=3277.3->3369.3 s, relocations=159, analyser_failures=0, weight=3600.0.`

Every summary field matches between the two runs, apart from the build commit, the output directory, and the wall-clock time. Both fingerprints are `9f645acb94f4bac2138d758532372932b4726a334507e70e1ade41f1424988c1`. Both runs are 171 hauls, 11.785174383347227 h, and $512.860182897455. The comparison skipped those three labels and found no other difference.

## AllowLeaveField false
Shop 2 Finish is already `allowLeaveField: false` in `settings/shop2.json`. That run completes: 3036 hauls, 182.010 h, $7824.31, 653 manual assists, 8 drivability warnings. The trace does not contain the heading-correction failure.

Area C with the same flag does not complete.

| Field | Allow leave | Result |
|---|---|---|
| Area C Finish | true (T10e / this task) | 163 hauls, 11.193 h, $487.43, 0 assists, 0 drivability warnings |
| Area C Finish | false | throws during the first guidance build |
| Area C Intermediate | true | 75 hauls, 3.753 h, $164.98, 0 assists, 0 drivability warnings |
| Area C Intermediate | false | the first lifecycle finishes; the rebuilt guidance throws |

Area C Finish, first `GuidancePlanner.Build` (`HaulBuilderEngine.BuildGuidance`). Lifecycle pass 88: "fill or grade exit cannot reach the next cut lineup". The heading correction is 118.0 deg at the start and 2.0 deg at the end. The haul table row 88 is Flow, ribbon no, 34.4% load, 5.29 BCY. The trace says manual assists were not built.

Area C Intermediate, the first lifecycle reaches 74/74. `AppendDeferredCleanupRoutes` then finds that cleanup changed a main haul and calls `GuideSettledRoute`. That second build throws on its pass 68: "fill exit cannot reach the grade lineup". The heading correction is 0.0 deg at the start and 180.0 deg at the end. Manual assists were not built.

Both messages are created in one place: `TransitPlanner.AlignmentResult`, when the start or end heading error is above `MAX_MANUAL_HEADING_CORRECTION_DEG` (30). `ConnectUncached` reaches that function after the automatic in-field curves have failed, and only when manual assist is allowed. The result comes back failed. `LifecyclePlanner.AppendTransit` returns false. A pass whose sequenced runs have drive points joins straight. A pass without those drive points fails the lifecycle, and `GuidancePlanner.Build` throws. Pass 88 on Area C Finish is that second kind: the haul row says ribbon no, and the failure text is the non-ribbon branch.

Shop 2’s 653 assists are corrections that same function accepted, because each of them was within 30 deg. The Shop 2 trace has the assist count and does not have this failure sentence. The Area C throws are the operator limit refusing 118 deg and 180 deg, and the non-ribbon lifecycle then treating that refusal as fatal. That is the limit inside the manual-assist path. I did not change it.

## ClusterModeLoadFraction = 0
The property defaults to 0.5. The catalogue line is "Load below which the search may leave the flow ribbon. Zero stays on the ribbon." `FlowRibbonSearch` turns on cost selection only when the window is at least 1 and the fraction is greater than 0. The window constant is 3. A fraction of 0 leaves that switch off. `ClusterMode.TrailingMeanIsUnder` also returns false when the fraction is 0 or below, so the search stays in hauling and `EnteredClusterMode` stays false. The engine then calls `HaulResidualEdgeCompleter.Complete`. That method calls `FlowRibbonSearch.Optimize` with edge deferral off and with any leftover beyond the imbalance forbidden. The main engine call passes edge deferral on, so it is not the call that throws.

The throw is `FlowRibbonSearch.Optimize` at the imbalance check, called from `HaulResidualEdgeCompleter.Complete`. The check allows 0.001 BCY.

Area C Intermediate, fraction 0:

`cut=20.238 fill=0.000 expectedCut=8.703 expectedFill=0.000 passes=7`

Area C Finish with only the 25 mm grade band, fraction 0, throws the same numbers. Area C Finish with the fraction at 0 and the grade band left off completes: 168 hauls, 11.95579430399022 h, $521.3525582101856, residue 32.529 BCY / 126 cells, fingerprint `eee684031a7d86dbfe6416fc0b75c71a1ba52dd4c8815d59a964fdae492ff53f`. Area C Finish with the fraction at 0, a 25% publish floor, and residue sweep, and with the grade band left off, also completes: 81 hauls, 5.75931121451771 h, $250.84849481721093, fingerprint `fd9e43ad2b0d643a233ff8eec4214ca21e85a4f665226e03ce6adc15dbee1884`.

The floor and the sweep run after this search, and those two runs show they do not trip the check. The grade band does. `GradeWork.ReleaseFinished` zeros cells inside the band in the working copy. The residual ledger totals still include those cells, so they stay in the deferred work. Deferred cut is 20.238 BCY against an expected surplus of 8.703 BCY. The gap is 11.535 BCY, past the 0.001 BCY tolerance, after 7 residual passes. No fix.

## Acceptance checks
- Dead optimizers, their tests, the T10b null placeholder, and the bench calls are removed: PASS.
- Whitebox path and work directory confirmed unused for the result, then removed, with no other ponding change: PASS. The before and after ponding summaries match, including the line above.
- AllowLeaveField false diagnosed with pass numbers, and left unchanged because the manual-assist path ran and refused headings of 118 deg and 180 deg: PASS for the diagnosis. Area C with the flag false does not complete. Shop 2 Finish with the flag false still completes at 182.010 h, $7824.31, 653 assists.
- ClusterModeLoadFraction 0 diagnosed and not fixed: PASS. The numbers are in the section above.
- Runs that complete today are unchanged: PASS. Shop 2 Finish 182.010 h, $7824.31, 653 assists. Shop 2 entry 158.986 h. Area C Finish `31992f7c…`. Area C Intermediate `6ef939fe…`. Area B `5b499caa…`. Cross-road fingerprint `9684d1c2…` and hours 191.19351696658106 match a run of the code from before this task.
- Fast-suite failures did not grow: PASS. The standing four failures remain. Five tests were deleted. The total fell from 381 to 376.
- Designer was not edited: PASS.

## Anything outside the brief
The diagnosis runs and the ponding runs used temporary `ProfileReport` switches (`--allow-leave`, `--cluster-load-fraction`, `--ponding-optimize`) and wrote `error.txt` on a throw. Those switches were removed before the commit. `Program.cs` is unchanged.

## Questions / concerns for the architect
Area C Finish with leave-field off fails on lifecycle pass 88, a non-ribbon flow haul, because the connector into the next cut needs 118.0 deg at the start. Area C Intermediate fails later, on the rebuilt guidance after cleanup, pass 68, because the fill exit and the grade lineup differ by 180.0 deg. Shop 2 records 653 assists and never throws this sentence. The refusal is the 30 deg cap in `AlignmentResult`. Say if a heading past that cap should become a manual assist, or a straight join, on a pass that has no ribbon drive points.

`ClusterModeLoadFraction = 0` keeps the search on the ribbon, so the residual edge completer runs. With the 25 mm band, that completer sees 20.238 BCY deferred cut against 8.703 BCY of expected surplus (fill 0, 7 passes). The same throw happens on Finish when the only added option is the 25 mm band. The 25% floor and the residue sweep, without the band, complete. Say whether 0 should skip the residual completer, or whether the band should be allowed to leave that deferred cut.

Cross-road hours on the code this task started from are already 191.19351696658106 h and $8213.966775850002, with the T09 fingerprint and 688 assists. The brief’s 191.122 h and $8210.96 are the T09 run. T10e did not publish a cross-road run. Say if that hour figure should become the new cross-road baseline.

Designer still sets the two removed ponding properties. These files will not compile against this library until they drop the assignments. Designer was not edited.

- `AgGradeDesigner/ViewModels/HaulDialogViewModel.cs` lines 716–717 and 820–821
- `AgGradeDesigner.Core/Haul/HaulOptionsBuilder.cs` lines 346–351
- `AgGradeDesigner.Core/Haul/HaulPondingSettings.cs` lines 38, 41, 85–86, and 115–116
- `AgGradeDesigner.Core/Persistence/AgDesignSerializer.cs` lines 506–507 and 771–772

Designer does not reference `HaulMultiRouteExchangeOptimizer` or `HaulCycleChainOptimizer`.

## Output locations
- `output/profiles/T11/shop2-finish/`
- `output/profiles/T11/shop2-entry1m-exit0/`
- `output/profiles/T11/cross-road-finish/`
- `output/profiles/T11/cross-road-before/` (same command, code from before this task)
- `output/profiles/T11/area-c-finish/`
- `output/profiles/T11/area-c-intermediate/`
- `output/profiles/T11/area-b-finish/`
- `output/profiles/T11/ponding-before/`
- `output/profiles/T11/ponding-after/`
- `output/profiles/T11/area-c-finish-noleave/`
- `output/profiles/T11/area-c-intermediate-noleave/`
- `output/profiles/T11/area-c-finish-cluster0/`
- `output/profiles/T11/area-c-intermediate-cluster0/`
- `output/profiles/T11/area-c-finish-band25-cluster0/`
- `output/profiles/T11/area-c-finish-floor-cluster0/`

Each completed directory has `summary.json`, `stats.txt`, `trace.txt`, and `predicted.agd`. The throws also have `error.txt`.

## Commit
Branch `profiles`. Work commit `523260e`, message "Remove unused route optimizers and the unread Whitebox ponding settings."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.

# T11b

## Summary
A pass with no ribbon drive points now joins straight when the in-field transit does not fit, including a heading past the 30 degree operator limit. The 30 degree limit is unchanged, and a ribbon pass is unchanged. When the grade band is on, the residual completer's balance check uses the working copy after the band release, so a released land-plane cell is not counted as deferred scraper work. With the band off, that check is the previous ledger comparison. Area C Finish and Intermediate with leave-field off both complete. Area C Intermediate at cluster fraction 0, and Area C Finish with a 25 mm band at fraction 0, both complete. The Finish fraction-0 band-off fingerprint stays `eee684031a7d86dbfe6416fc0b75c71a1ba52dd4c8815d59a964fdae492ff53f`. Every run that already completed at T11 matches T11. Cross-road hours moved at T10c. This task did not change them.

## Build and tests
- Build: pass. `ProfileReport` Release, and the fast suite's Release build.
- Tests: the fast suite (`Category!=Slow`, Release) reported 374 passed, 4 failed, 0 skipped, 378 total, duration 4 m 8 s. T11 was 372 passed, 4 failed, 376 total. The two extra passes are `LifecyclePlannerTests.Build_HeadingPastOperatorLimit_JoinsStraight` and `HaulOptimizationCompletionTests.ResidualBalance_IgnoresGradeBandReleasedCut`.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells remain past the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth was reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred list did not contain the expected short run.

## Reference runs
Settings files are the T11 files. Leave-field off uses a copy of `settings/area-c.json` with `allowLeaveField` false. Cluster fraction 0 and ponding optimize were temporary `ProfileReport` switches, removed before the commit. `Program.cs` is unchanged. Intermediate uses `--plan-profile Intermediate`. The 25 mm band uses `--grade-tolerance-mm 25`. The entry run uses `--lineup-mode Join1m`. Cross-road adds the east road.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness mm | Drivability warnings | Hauls with cut but no dump | Matches T11? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 8 | 0 | yes, every summary field |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 0 | 0 | yes, every summary field |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.629 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 | 0 | 0 | yes, every summary field |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 78.353 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 | 0 | 0 | yes, every summary field |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.745 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 | 0 | 0 | yes, every summary field |
| Cross-road | Finish | 3043 | 191.194 | 238.992 | 8213.97 | 99.214 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 | 10 | 0 | yes, every summary field except the run name |
| Area C | Finish, ponding optimize | 171 | 11.785 | 14.731 | 512.86 | 38.890 | 1023.118 | 849.095 | 18.117 / 84 | 8.625 / 226 | 6.059 | 0 | 0 | yes, every summary field |
| Area C | Finish, fraction 0, band off | 168 | 11.956 | 14.945 | 521.35 | 39.125 | 1011.421 | 842.851 | 32.529 / 126 | 12.149 / 316 | 9.069 | 0 | 0 | yes, every summary field except the run name |
| Area C | Finish, fraction 0, 25% floor, residue sweep, band off | 81 | 5.759 | 7.199 | 250.85 | 78.815 | 982.152 | 818.449 | 78.349 / 269 | 14.458 / 372 | 13.299 | 0 | 0 | yes, every summary field |
| Area C | Finish, leave off | 152 | 9.917 | 12.396 | 420.59 | 43.190 | 1010.386 | 840.991 | 37.548 / 144 | 7.464 / 183 | 8.625 | 0 | 0 | new run |
| Area C | Intermediate, leave off | 78 | 3.970 | 4.962 | 171.74 | 76.148 | 913.776 | 761.472 | 74.001 / 181 | 144.158 / 1310 | 14.966 | 0 | 0 | new run |
| Area C | Intermediate, fraction 0 | 72 | 3.767 | 4.709 | 165.84 | 81.127 | 898.640 | 748.854 | 101.558 / 247 | 144.355 / 1335 | 17.932 | 0 | 0 | new run |
| Area C | Finish, 25 mm band, fraction 0 | 136 | 6.286 | 7.858 | 269.87 | 43.622 | 912.712 | 760.594 | 70.533 / 194 | 152.415 / 1397 | 14.141 | 0 | 0 | new run |

Shop 2 Finish is 182.00968464817942 h, scheduled 227.51210581022428 h, diesel $7824.314742177686, 653 assists, fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`. The entry run is 158.98647418805032 h, scheduled 198.73309273506288 h, $6936.826649069335, 220 assists, and the same fingerprint. Area C Finish is 11.192883502224522 h and $487.4343500963713, fingerprint `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`. Area C Intermediate is 3.753057837822326 h and $164.98203896521923, fingerprint `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06`. Area B is 6.0774286944519735 h and $262.50340006107353, fingerprint `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`. Cross-road is 191.19351696658106 h, scheduled 238.99189620822634 h, diesel $8213.966775850002, mean diesel load 71.30545058864493 percent, 688 assists, fingerprint `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`. Ponding is 11.785174383347227 h and $512.860182897455, fingerprint `9f645acb94f4bac2138d758532372932b4726a334507e70e1ade41f1424988c1`. The ponding line is `Ponding summary (PeakVolume): penalty=22.963434->10.104717, peak=10.10 BCY at pass 25, mean_avg_depth=0.009453 m, max_depth=0.064 m, outlets=237, T=3277.3->3369.3 s, relocations=159, analyser_failures=0, weight=3600.0.` The fraction-0 band-off run is 11.95579430399022 h, $521.3525582101856, residue 32.5290541009543 BCY / 126 cells, fingerprint `eee684031a7d86dbfe6416fc0b75c71a1ba52dd4c8815d59a964fdae492ff53f`. The floor-and-sweep run is 5.75931121451771 h, $250.84849481721093, fingerprint `fd9e43ad2b0d643a233ff8eec4214ca21e85a4f665226e03ce6adc15dbee1884`. Each of those matches the T11 summary once `buildCommit`, `outputDirectory`, and `wallClockSeconds` are skipped. The cross-road run name and the fraction-0 band-off run name are the labels passed on the command line.

Area C Finish with leave off is 9.917044229602318 h, scheduled 12.396305287002898 h, diesel $420.59254693024, 156 manual assists, fingerprint `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7`. Area C Intermediate with leave off is 3.9698058251455612 h, scheduled 4.962257281431952 h, diesel $171.7399847015956, 26 manual assists, fingerprint `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640`. Both `drivability.txt` files say `count=0` and list no locations. The leave-on T11 runs beside them are Area C Finish 163 hauls, 11.192883502224522 h, scheduled 13.991104377780653 h, $487.4343500963713, 0 assists, 0 warnings, and Area C Intermediate 75 hauls, 3.753057837822326 h, scheduled 4.691322297277908 h, $164.98203896521923, 0 assists, 0 warnings.

Area C Intermediate at fraction 0 is 3.7673222882724615 h, scheduled 4.709152860340577 h, diesel $165.84117449833164, 0 assists, fingerprint `d46163c2c9ab80a827c9180cd02a95b6c25a456512f16cd38d0757b69f42b42b`. Area C Finish with the 25 mm band at fraction 0 is 6.286195658621374 h, scheduled 7.857744573276717 h, diesel $269.86698319860415, 0 assists, fingerprint `2af1aced9c76ef2adb07502b1f07475392a33e7e352bb023e39b5ec62fb95b31`.

Cross-road at `ee813e4` (T10b) is 191.12178561405696 h, scheduled 238.90223201757118 h, diesel $8210.963899388704, 688 assists, fingerprint `9684d1c2…`. Cross-road at `c4cec7d` (T10c) and at `4e35b4a` (T10e) is 191.19351696658106 h, scheduled 238.99189620822634 h, diesel $8213.966775850002, 688 assists, and the same fingerprint. T10c is the commit that moved the hours. The haul list and the phase distances are the same. Three phase hour lines moved, and the rest of the phase block is the same:

| Phase | T10b | T10c and T10e |
|---|---|---|
| Transit | 50.0009 h, 555532.8346 m | 50.0201 h, 555532.8346 m |
| Turn to grade | 23.7236 h, 152404.31 m | 23.7658 h, 152404.31 m |
| Transit to next cut | 31.6095 h, 423648.2263 m | 31.6198 h, 423648.2263 m |

Diesel moved from 1703.5195 gal and $8210.9639 to 1704.1425 gal and $8213.9668. The current code matches the T10c figures and the T11 summary. The hours were left as they are.

## Acceptance checks
- Area C Finish with `AllowLeaveField` false completes, and the numbers are reported beside the leave-on run: PASS. 152 hauls, 9.917044229602318 h, $420.59254693024, 156 assists, 0 drivability warnings.
- Area C Intermediate with `AllowLeaveField` false completes, and the numbers are reported beside the leave-on run: PASS. 78 hauls, 3.9698058251455612 h, $171.7399847015956, 26 assists, 0 drivability warnings.
- Area C Intermediate at cluster fraction 0 completes: PASS. 72 hauls, 3.7673222882724615 h, $165.84117449833164.
- Area C Finish with a 25 mm band at cluster fraction 0 completes: PASS. 136 hauls, 6.286195658621374 h, $269.86698319860415.
- Finish fraction 0 with the band off stays fingerprint `eee68403…`: PASS.
- Shop 2 Finish, Shop 2 entry 1 m / exit 0, cross-road Finish, Area C Finish, Area C Intermediate, Area B, and the ponding-after run match T11: PASS.
- Fast-suite failures stay at 4: PASS. 374 passed, 4 failed, 378 total.
- One unit test per fix: PASS.

## Anything outside the brief
none

## Questions / concerns for the architect
Both leave-off runs complete with `drivability.txt` at `count=0` and no warning locations. Finish records 156 manual assists and Intermediate records 26. The leave-on runs record 0 assists and 0 warnings. The lifecycle writes the straight join, and the join repair that already runs after the haul list is fixed can replace that segment. Say if the straight segment should stay so the drivability check is what reports it.

The grade-to-grade failure path was left as it was. A ribbon pass does not join straight there. Both Area C leave-off runs completed without reaching it.

## Output locations
- `output/profiles/T11b/shop2-finish/`
- `output/profiles/T11b/shop2-entry1m-exit0/`
- `output/profiles/T11b/cross-road-finish/`
- `output/profiles/T11b/cross-road-t10b/`
- `output/profiles/T11b/cross-road-t10c/`
- `output/profiles/T11b/cross-road-t10e/`
- `output/profiles/T11b/area-c-finish/`
- `output/profiles/T11b/area-c-intermediate/`
- `output/profiles/T11b/area-b-finish/`
- `output/profiles/T11b/ponding-after/`
- `output/profiles/T11b/area-c-finish-noleave/`
- `output/profiles/T11b/area-c-intermediate-noleave/`
- `output/profiles/T11b/area-c-finish-cluster0/`
- `output/profiles/T11b/area-c-intermediate-cluster0/`
- `output/profiles/T11b/area-c-finish-band25-cluster0/`
- `output/profiles/T11b/area-c-finish-floor-cluster0/`

Each completed directory has `summary.json`, `stats.txt`, `trace.txt`, `drivability.txt`, and `predicted.agd`.

## Commit
Branch `profiles`. Work commit `6daeb8a`, message "Join a missed turn straight, and keep released grade-band cells out of the residual balance."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.
