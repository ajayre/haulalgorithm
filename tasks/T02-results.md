# T02 results

## Summary

Andy's Designer settings are now the reference, and a depth that has been shown in inches and converted back plans as the whole millimetre it came from. The search was not changed. On entry the engine rounds maximum depth, finish tolerance, and the land-plane band to 0.001 mm on a copy of the options. 61 mm, 10 mm, and 25 mm come back from Designer's five-decimal-inch display as 60.999878, 9.99998, and 24.99995, and all three snap to the whole millimetre. Exact 61, 10, and 25 are unchanged, so the library-default Shop 2 plan is the same plan. With those settings every reference field returns a plan, including Area B and Area C, which threw under library defaults. Shop 2 and the cross-road field hash to the same haul lists as the library-default runs, because the settings the search reads snap to those defaults. Diesel is priced and guidance CSV is off; neither moves the haul list.

## Build and tests

- Build: pass. `dotnet build` of HaulBuilder and ProfileReport, Release, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories.
- `Category!=Slow`: 321 passed, 10 failed, 0 skipped, 331 total, 3 m 4 s. `DepthEntryTests` is in the passed set.
- Slow gate `Shop2DefaultFingerprintMatchesBaseline`: passed in 6 m 8 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`, read from `baseline-library-defaults.json`.
- The suite took over an hour because full Shop 2 plans (and two ten-acre ribbon plans) ran in the default set. Those tests are now `Category=Slow`: the Shop 2 drawing and flow tests, the ten-acre ribbon tests, route 2989, the flow lower-bound dump, the cluster close-up, the two route-2888 drawing tests, the route-2888 spot sheet (it only reads a PNG the slow last-full-load test writes, and that PNG is not checked in), plus the Shop 2 fingerprint test and `MinTurnRadiusTests.TheShop2_Route7_GuidanceStaysInField`, which were already slow. The normal command is `dotnet test --filter Category!=Slow`.

Unmodified `6a98d3a` was run from a detached worktree. That run had not printed a final passed/failed line when this file was written. It was still inside the slow Shop 2 tests, which do not print until they fail or the run ends. Failures already flushed, with the cause:

- `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`: cut exit lineup 0.00 m is shorter than 0.95 times the blade.
- `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`: finish check throws, 44 cells, worst -1222.8 mm at (0, 6).
- `SkipGuidanceTests.Run_IncludeGuidanceCsvFalse_OmitsTextAndKeepsDistance`: test host throws on a drivability heading jump.
- `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages`: same drivability throw.
- `RouteGuidanceImageTests.RouteGuidanceImageCount_EmitsOnePngPerRoute`: same drivability throw.
- `MinimumWorkLengthTests.Run_MinimumWorkLengthOff_MatchesTinyPositiveLength`: same drivability throw.
- `MinimumWorkLengthTests.Run_ReportsCutFillImbalanceWarning`: same drivability throw.
- `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`: same drivability throw.
- `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`: same drivability throw.
- `ClusterCloseupTests.Shop2FirstClusterRoutesAreDrawnClose`: expected stage Clusters, got Correcting.
- `ResidualPairingTests.Shop2Route2888PairsAreDrawn`: expected 2888, got 0. The route fixture is not on this branch.
- `ResidualClusterTests.Shop2Route2888ClustersAreDrawn`: expected 2888, got 0. Same missing fixture.
- `NativeKdTests.NativeKd_BatchK1_Matches_BruteForce`: the worktree test output had no `haul_kdtree.dll`. The same test passed on this tree, where the native library is built and copied.
- `DebugTraceTests.EnabledTraceWritesOptionsAndDecisions`: `FlowRibbon10Acre.agd` is untracked, so a git worktree does not have it. The missing file throws (parameter name `Options`) before the debug-path check. Both debug-trace tests passed on this tree, where the fixture is present.
- `DebugTraceTests.TraceOnWithoutAFileNameIsRejected`: same missing fixture, so the assertion never reaches `DebugTracePath`.

The fast suite on this tree failed the first nine of those, plus `EngineCacheReleaseTests.Run_Twice_LeavesNoCacheEntriesAndRepeatsThePlan`. That test exists unchanged at `6a98d3a`, does not clear `ThrowOnViolation`, and fails here with the same drivability throw. The 6a98d3a run had not printed it yet. Default depths round to themselves, so the entry snap does not change that plan. It was not fixed. The cluster, residual, native, and debug-trace failures are not in the fast-suite list: the first two are Slow, and the last three passed here. No failure in this suite is a new plan difference.

## Reference runs

Settings used:

- Algorithm stamp `930fe8a8c6e04752c16511926eec0bfdc5f9a19e`. That is HEAD at compile time, before this commit. The entry snap is in the binary that produced these runs.
- One file per field under `settings/`. Shop 2 is trace `haulbuilder-c8511d427ffa4c2b8f322745ce4d78c3.txt` (2026-11-30 22:14:14 UTC). Area C is trace `haulbuilder-bee95695d39e4f7495a914c388561637.txt` (2026-11-30 20:39:32 UTC). Area B has no trace and no option dump (the Shop Test Area B output is route images only), so it uses Area C's values, including allow leave field yes. Cross-road uses the Shop 2 file. The runner then adds the T01 east road. That trace has no roads.
- Applied: max depth 60.999878 mm, tolerance 9.99998 mm, guidance CSV off, diesel 12.5 gal/h, 176.35 hp, $4.82/gal. Allow leave field is no on Shop 2 and cross-road, yes on Area B and Area C. The engine snaps the two depths to 61 mm and 10 mm before the search. Land-plane band stays the library 25 mm, which is also what 24.99995 mm snaps to.
- Ignored at HEAD, printed by the runner and stored on each settings file: grade tolerance 25 mm, minimum trip load 15% as a publish floor (HEAD's `MinTripLoadPct` is leftover top-up and already defaults to 0.15), blade-up transit cap 30 m, flow loading Ribbon (ribbon search is already the only search).
- `DrivabilityCheck.ThrowOnViolation`: Designer never sets it. The property defaults to false. The test host sets it true. The runner sets it false for the run and restores the previous value. These runs warn and return.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Andy, settings/shop2.json | 3036 | 183.910 | 229.888 | 7817.38 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 631 | 0 | recorded |
| Shop 2 repeat | same | 3036 | 183.910 | 229.888 | 7817.38 | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 631 | 0 | yes, same hash |
| Area B | Area C settings, allow leave yes | 86 | 6.077 | 7.597 | 262.50 | 64.74 | 856.62 | 713.84 | 22.89 / 52 | 0.91 / 21 | 18.606 mm | 0 | 0 | recorded |
| Area C | Andy, 60.999878 mm | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | recorded |
| Area C | same settings, max depth 61 mm | 163 | 11.193 | 13.991 | 487.43 | 40.63 | 1018.85 | 846.76 | 20.13 / 80 | 9.67 / 236 | 6.774 mm | 0 | 0 | yes, same hash as the row above |
| Cross-road | Shop 2 settings + east road | 3043 | 193.003 | 241.254 | 8191.68 | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 652 | 0 | recorded |

Fingerprints:

- Shop 2 and the repeat: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b`
- Area C, both depths: `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Shop 2 and cross-road match the T01 library-default fingerprints. The trace for each run prints max depth 61 mm and tolerance 10 mm. All four fields returned. Area B and Area C did not throw, so hours and diesel were built, and both have 0 drivability warnings. T01's library-default runs threw in guidance (Area B pass 28, Area C pass 88) and stopped at 76 and 129 hauls. The extra hauls here are the allow-leave plan, which T01 did not use. Cross-road road finish passed. Shop 2 has 631 drivability warnings and cross-road has 652. None of those warnings aborted the run.

Shop 2 also: RMS 10.621 mm, max absolute deviation 415.0 mm, 105 cells beyond 25 mm, 77 beyond 61 mm, 22357 valid cells. Cross-road: RMS 10.704 mm, max 491.8 mm, 81 beyond 25 mm, 44 beyond 61 mm, road finish pass. Area B: RMS 16.974 mm, max 173.4 mm, 36 beyond 25 mm, 15 beyond 61 mm, 675 valid cells. Area C: RMS 5.377 mm, max 68.9 mm, 44 beyond 25 mm, 2 beyond 61 mm, 3121 valid cells. Those cell counts are the source AGD, not Designer's re-export.

## Acceptance checks

- `settings/` files for each field, with the source of each value: PASS. `settings/shop2.json`, `settings/area-b.json`, `settings/area-c.json`, `settings/cross-road.json`. Each file names the trace, or, for Area B, says the values are Area C's.
- `baseline.json` rebuilt with Andy's settings; table including diesel $: PASS. `output/profiles/baseline/baseline.json`. `shop2Deterministic` is true. T01's file is `output/profiles/baseline/baseline-library-defaults.json`. Diesel is in the table.
- Each field returns, and how many drivability warnings: PASS. Shop 2 returns, 631 warnings. Shop 2 repeat returns, 631. Area B returns, 0. Area C returns, 0. Cross-road returns, 652. No field threw.
- Designer vs command line, cause of each difference, and the same Area C fingerprint both ways: PASS for the depth. Area C hashes to `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` at 60.999878 mm and at 61 mm. The cell and volume difference is still a Designer change, written under Questions / concerns. It was not patched by re-reading the source AGD, which would move the library-default Shop 2 fingerprint.
- Normal suite under about 10 minutes; pre-existing and new failures listed separately: PASS. 3 m 4 s. The ten fast-suite failures are the pre-existing drivability, lineup, finish, and cache-release throws. No new plan failure. The 6a98d3a list above is the set that was already failing, plus two environment failures that pass on this tree.
- Library-default Shop 2 fingerprint still reproduces: PASS. Slow gate, 6 m 8 s, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`.
- Shop 2 with Andy's settings matches what HEAD produces for those settings: PASS. Same hash as the library-default plan, which is what those settings snap to. Two runs match each other.

## Anything outside the brief

- `InternalsVisibleTo("ProfileReport")` so the runner can set `DrivabilityCheck.ThrowOnViolation`, which is internal. Designer leaves the default, false. The runner now forces that for a reference run and records `drivabilityThrows: false` on the summary.
- The route-2888 spot check was marked Slow. It does not plan a field. It reads `route-2888.png`, which is written by the slow last-full-load drawing test and is not in source control. Leaving it in the fast suite made a missing-sheet failure after that drawing test moved to Slow.

## Questions / concerns for the architect

- Area B has no Designer trace. `settings/area-b.json` is a copy of Area C, including allow leave field yes. That is why Area B now returns 86 hauls instead of throwing at guidance pass 28 with 76 hauls.
- An earlier Area C trace, `haulbuilder-1527f41ffcac405a82e4e1e62c45b2ca.txt`, was written five minutes before the reference and turned route consolidation, banding, and distance ordering off. It was not used.
- The trace's 15% minimum trip load was not applied. At HEAD that property is leftover top-up, already 0.15. The later publish floor, which leaves hauls unpublished, does not exist here.
- Cross-road geometry is the T01 east road (one lane, 8.5 ft roadbed, due west from the east edge of the centre row, pad design turn 42 ft, clearance 3 ft, height 1 ft, side slope 3). Andy's Shop 2 trace says roads: none.
- `ThrowOnViolation` does not appear in Designer. Default is false. The test host is what turns warnings into exceptions.
- Entry rounding is 3 decimal millimetres, midpoint away from zero, on the cloned options only. 3 decimal places is finer than a whole millimetre and coarser than the worst five-decimal-inch error, 0.000127 mm. A caller who passes 60.999878 still sees 60.999878 on their own object. The trace and the grid see 61.
- Shop 2 with Andy's settings hashes to the library-default plan. Guidance CSV off and the diesel price are applied. They do not change the haul list. The same is true of the cross-road field: same hash as T01, with diesel $8191.68 now filled in.
- The depth difference is fixed in this repo. The cell and volume difference is not, and it must not be fixed by teaching the engine to imitate Designer's re-export.

Designer hands the engine a different field. `HaulEngineService.Generate` does not open the source AGD. It writes `%TEMP%\aggrade-haul-{guid}.agd` with `AgdService.Export` of the design grid, then `HaulOptionsBuilder.Build`, then `HaulBuilderEngine.Run`.

`AgdService.BuildGridFromAgdRows` bins the source points at `FieldConstants.BIN_SIZE_M` (0.6096 m, 2 ft) and averages existing and proposed elevations in each bin. `AgdService.Export` writes those bin centroids with latitude and longitude at `F8` and elevations at `F3` (1 mm). The haul engine bins those centroids again at 8.5 ft.

A one-off binning of the source files the same way (not committed, not left in the repo) produced:

- Area C source: 3121 valid cells, supply 1030.1828 BCY, demand 1035.8699 BCY.
- Area C re-export: 3122 valid, supply 1032.9371 BCY, demand 1034.4571 BCY.
- Designer trace `haulbuilder-bee95695…`: 3122 valid, supply 1032.9371 BCY, demand 1034.4573 BCY.
- Shop 2 source: 22357 valid, supply 46768.7072 BCY, demand 46648.9723 BCY.
- Shop 2 re-export: 22358 valid, supply 46772.7489 BCY, demand 46652.3675 BCY.
- Designer trace `haulbuilder-c8511d…`: 22358 valid on the haul grid, supply 46772.7413 BCY, demand 46652.3809 BCY. The Designer log's 398532 figure is the 0.61 m grid before the 8.5 ft rebin; the one-off wrote 398532 bins at that step.

The leftover few thousandths of a BCY are UTM and compact-grid details the one-off did not copy. The extra cell, and almost all of the volume shift, are the 2 ft average plus the `F8`/`F3` write.

Change to make, in AgGrade Designer only. Do not edit the haul engine's AGD reader.

- In `HaulEngineService.Generate`, when the design is still the imported surface, pass the source AGD path into `HaulOptionsBuilder.Build` and skip `AgdService.Export`.
- When the design has been edited, change `AgdService.Export` so the data rows are the original points at full precision (`G17`), with the edited proposed elevation, not 2 ft bin centroids at `F8`/`F3`.
- The depth dialog can store whole millimetres. That is optional for the haul list: `HaulDisplayUnits.DepthMmFromDisplay` (5 decimal inches, times 25.4) still produces 60.999878, and the engine now plans that as 61.

The reference runs in this file used the source AGD on purpose. Their valid-cell counts are 22357, 675, and 3121, not Designer's re-exported counts.

## Output locations

- Settings: `settings/shop2.json`, `settings/area-b.json`, `settings/area-c.json`, `settings/cross-road.json`.
- Baselines: `output/profiles/baseline/baseline.json` (Andy's settings), `output/profiles/baseline/baseline-library-defaults.json` (T01).
- Runs: `output/profiles/T02/shop2`, `shop2-repeat`, `area-b`, `area-c`, `area-c-whole-mm`, `cross-road`. Each has `summary.json`, `trace.txt`, `stats.txt`, and `predicted.agd`.
- The fast suite was `dotnet test DotNET/HaulBuilder.Tests/HaulBuilder.Tests.csproj -c Release --filter Category!=Slow` with output under `DotNET/HaulBuilder.Tests/bin/T02fast/net8.0`. The fingerprint gate used `bin/T02slow/net8.0`.

## Commit

Branch `profiles`. Commit `b87459752012bc798e2e8863068e945603aea883`. Message: "Record Andy's settings and round display depths on entry without changing how hauls are chosen."
