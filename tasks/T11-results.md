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
