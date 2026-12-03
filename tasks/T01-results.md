# T01 results

## Summary

Reporting was added on top of the current finish plan (HEAD `6a98d3a`, the ebc0aa0 algorithm plus the debug trace). Nothing in the search was changed. Each run now records a stable hash of the published haul list, a trace header (build commit, AGD path, AGD SHA-256, every option), and an end-of-plan roughness report. The Shop 2 default plan hashed the same on two runs and on the slow regression test. Area B and Area C throw during guidance before the engine returns, so their fingerprints are the haul list at that throw, before bowl close, and their hours were not built. The 69160a4 Shop 2 surface, run with that commit's own defaults, is much rougher than this baseline.

## Build and tests

- Build: pass. `dotnet build` of HaulBuilder and ProfileReport, Release, 0 errors. SixLabors.ImageSharp 2.1.7 NU1902/NU1903 warnings are the existing package advisories.
- New tests: PlanReportTests 6 passed. `Shop2DefaultFingerprintMatchesBaseline` passed in 5 m 53 s. Fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`.
- The `Category!=Slow` suite was still running more than an hour after it started, with no final passed/failed line. Twelve failures had already been printed. Their stacks are in the planner or in missing fixtures, not in the new report. They were not re-run on an unmodified `6a98d3a` tree.
- Failed test names:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`: cut exit lineup 0.00 m is shorter than 0.95 times the blade.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`: finish check throws, 44 cells, worst -1222.8 mm at (0, 6).
  - `SkipGuidanceTests.Run_IncludeGuidanceCsvFalse_OmitsTextAndKeepsDistance`: drivability throw, heading jumps.
  - `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages`: same class of drivability throw.
  - `RouteGuidanceImageTests.RouteGuidanceImageCount_EmitsOnePngPerRoute`: same class of drivability throw.
  - `MinimumWorkLengthTests.Run_MinimumWorkLengthOff_MatchesTinyPositiveLength`: same class of drivability throw.
  - `MinimumWorkLengthTests.Run_ReportsCutFillImbalanceWarning`: same class of drivability throw.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`: same class of drivability throw.
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`: same class of drivability throw.
  - `ClusterCloseupTests.Shop2FirstClusterRoutesAreDrawnClose`: expected stage Clusters, got Correcting.
  - `ResidualPairingTests.Shop2Route2888PairsAreDrawn`: expected 2888, got 0. The route fixture is not on this branch.
  - `ResidualClusterTests.Shop2Route2888ClustersAreDrawn`: expected 2888, got 0. Same missing fixture.

## Reference runs

Settings used:

- Algorithm commit `6a98d3ab99b768653ebb21982b92c80cd92c5ec9`. Library defaults. Tolerance 10 mm. Diesel inputs unset, so diesel is not calculated. Debug trace on for these runs. Guidance CSV left at its default (on). Guidance PNG and animations left off.
- Cross-road field is The Shop 2 plus the east road and centre well pad from `Shop2EastRoad` in the main checkout. Shop 2 has no boundary ring, so the road runs due west from the east edge of the centre row. One lane, 8.5 ft roadbed, height 1 ft, side slope 3. Pad design turn radius 42 ft, clearance 3 ft, height 1 ft, side slope 3.
- Texture runs are commit `69160a4fa5d9d5a6cd0d295f89bbb4c4658bb947` plus the same reporting, not committed on that worktree. "As Andy ran it" means that commit's library defaults: grade tolerance 25 mm, minimum trip load 15% of the bowl, blade-up transit cap 30 m, residue sweep left on. Band off sets grade tolerance to the finish tolerance (10 mm) and leaves the 15% floor. Floor off sets the minimum trip load fraction to 0 and leaves the 25 mm grade band. At that commit the same fraction also feeds leftover packing top-up, so floor off turns that top-up off as well.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | HEAD defaults | 3036 | 183.910 | 229.888 | not calculated | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 631 | 0 | recorded |
| Shop 2 repeat | same | 3036 | 183.910 | 229.888 | not calculated | 99.86 | 46642.14 | 38868.45 | 118.59 / 121 | 13.66 / 455 | 8.479 mm | 631 | 0 | yes, same hash |
| Area B | HEAD defaults | 76 | not built | not built | not calculated | 73.37 | 857.91 | 714.92 | 20.14 / 47 | 1.29 / 36 | 17.480 mm | 0 | 0 | recorded, see note |
| Area C | HEAD defaults | 129 | not built | not built | not calculated | 51.53 | 1022.67 | 852.23 | 7.76 / 31 | 10.75 / 247 | 4.113 mm | 0 | 0 | recorded, see note |
| Cross-road | HEAD defaults + east road | 3043 | 193.003 | 241.254 | not calculated | 99.21 | 46447.35 | 38706.13 | 120.34 / 379 | 0.72 / 20 | 11.931 mm | 652 | 0 | recorded |

Fingerprints:

- Shop 2 and the repeat: `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`
- Area B: `d0ab408f6829f132e0346cc48b1680a26347865b581bb4bd18324a4b530ebd70`
- Area C: `31d6fc8c9e55290d23ccf113aa7ce984c4824ca2ac358aca22838c0fdde895f3`
- Cross-road: `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`

Area B threw: guidance lifecycle, pass 28, heading correction 166.1/63.4 deg over the 30 deg limit. Area C threw the same way on pass 88 (118.0/2.0 deg). The haul list and the surface numbers above were taken from the trace written before the exception left the engine. Bowl close and the hour model had not run. The cross-road run returned, so its road finish check passed.

Shop 2 also: RMS 10.621 mm, max absolute deviation 415.0 mm, 105 cells beyond 25 mm, 77 beyond 61 mm, 22357 valid cells. Cross-road: RMS 10.704 mm, max 491.8 mm, 81 cells beyond 25 mm, 44 beyond 61 mm. Area B: RMS 15.971 mm, max 154.5 mm, 34 beyond 25 mm, 9 beyond 61 mm, 675 valid cells. Area C: RMS 3.612 mm, max 78.8 mm, 14 beyond 25 mm, 1 beyond 61 mm, 3121 valid cells.

Texture on The Shop 2, same AGD, commit 69160a4:

| Profile/options | Hauls | Roughness | Cells >25 mm | Cells >61 mm | Cells beyond 10 mm tolerance | Mean load % |
|---|---|---|---|---|---|---|
| HEAD baseline | 3036 | 8.479 mm | 105 | 77 | 121 | 99.86 |
| 69160a4 as Andy ran it (grade 25 mm, min load 15%, blade-up 30 m) | 3572 | 19.684 mm | 618 | 243 | 5816 | 83.68 |
| Band off (grade 10 mm, min load 15%) | 3625 | 11.515 mm | 227 | 94 | 335 | 83.46 |
| Floor off (grade 25 mm, min load 0) | 3785 | 19.723 mm | 467 | 225 | 5572 | 79.00 |

Andy's settings and the floor-off run are much rougher than the baseline, in roughness and in both cell counts. Turning the grade band off (grade tolerance equal to the 10 mm finish tolerance) brings roughness down to 11.515 mm. It is still above the baseline, and the 61 mm count (94) is only a little above the baseline (77). The 25 mm grade band, not the load floor, is what keeps the old surface rough.

## Acceptance checks

- Build passes: PASS. 0 errors.
- Existing tests pass, or failures that already failed are listed: the twelve failures above are listed. The suite had not printed a summary when this file was written. The new report tests passed.
- Shop 2 twice, identical fingerprints: PASS. Both `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`.
- baseline.json for all four fields: PASS. `output/profiles/baseline/baseline.json`. `shop2Deterministic` is true.
- Slow regression test asserts the Shop 2 fingerprint: PASS. 5 m 53 s.
- Texture table, baseline vs 69160a4 as Andy ran it vs band off vs floor off: PASS. Numbers in the table above. Andy's run is much rougher. Band off is the run that drops most of that roughness.

## Anything outside the brief

- `PredictedSurfaceAgdPath` on the options. Empty by default. The planner does not read it. It exists so a run that throws after the hauls exist still writes `predicted.agd`. The runner sets it.
- `ProfileReport`, a small command-line runner for one field or for assembling the baseline file. The baseline file for this task was assembled from the per-field `summary.json` files rather than by launching the runner's `baseline` command, which would have planned every field again.
- The Shop 2 regression test clears `DrivabilityCheck.ThrowOnViolation` for that one run and restores it afterwards. The test host turns undrivable routes into exceptions. Shop 2's default plan has 631 such warnings and still returns when the flag is clear, which is how the baseline run was made. Clearing the flag does not change the haul list.
- When a run throws, the runner copies the fingerprint and the surface figures back out of the trace. Hours stay unset.

## Questions / concerns for the architect

- The cross-road field is The Shop 2 with the east road and centre pad from `Shop2EastRoad`. No path for a "cross-road field" was in the brief. `TheShop2_2ft_Roads.agd` bakes a north-edge road into the design and does not exercise the road planner. The road finish check passed on this placement (the run returned).
- Area B and Area C do not return under HEAD defaults. Guidance lifecycle throws. The saved fingerprints are the haul lists at the throw, before bowl close. Hours were not built. A later task that expects a returned plan for those fields will not get one from these defaults.
- The cross-road finish check passed while the roughness report still counts 379 valid cells more than 10 mm off the design. `RequireFinish` skips excluded cells (open ends and the well casing) and scores the pan separately. The roughness report scores every valid cell against `Grid.Target`. Those two counts are not the same set.
- Fingerprint version 1 includes stage name and cells in published order, with bank volume rounded to 6 decimal BCY, away from zero. The finishing flag is not in the hash. A null or empty pass list hashes the text `v1\n`.
- A cell is on grade when the absolute deviation is at most 0.000001 mm. Land plane is off grade and within the finish tolerance. Residue is beyond the finish tolerance. Residue and land-plane volumes are the absolute deviation in metres times the cell area, converted to cubic yards. Cut and dumped volumes are the bank volumes of the cut and fill cells. Compaction is not applied.
- Mean load is the average of each haul's load as a percent of the bowl. The bowl is scraper capacity divided by the swell factor.
- Diesel stayed unset. The cost column is "not calculated". No dollar figure was invented.
- The build-commit stamp is `git rev-parse HEAD` at compile time. Uncommitted reporting does not change it, so these binaries still say `6a98d3a`. The next build after this commit will stamp the new hash.
- At 69160a4, `MinTripLoadPct` of 0 also disables the leftover packing top-up. Floor off is both.
- Shop 2 cut (46642 BCY) is well above dumped fill (38868 BCY) on the published cells. That imbalance is in the baseline.
- The texture worktree at `C:\Users\andy\AppData\Local\Temp\haul-prefix` has the reporting files as uncommitted local edits on detached `69160a4`. They were not committed.

## Output locations

- Baseline: `output/profiles/baseline/baseline.json`
- Shop 2: `output/profiles/T01/shop2/` (`summary.json`, `stats.txt`, `trace.txt`, `predicted.agd`, `messages.txt`)
- Shop 2 repeat: `output/profiles/T01/shop2-repeat/`
- Area B: `output/profiles/T01/area-b/`
- Area C: `output/profiles/T01/area-c/`
- Cross-road: `output/profiles/T01/cross-road/`
- Texture: `output/profiles/T01/texture-andy/`, `texture-band-off/`, `texture-floor-off/`
- Traces, predicted AGDs, and the runner build under `output/profiles/T01/` are local run output and are not part of the commit. The baseline JSON is.

## Commit

Branch `profiles`. Commit `37ce3322b6773d5d7e2e78ea37d4f12f4dc31ad2`. Message: "Record the current finish plan and a roughness number without changing how hauls are chosen."
