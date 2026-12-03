# T10e results

## Summary
When a run has options, the scrap-trip pricers and the turning circle now read that run. Residual pairing, the cluster-haul ranking, and the strip-lane cut and fill speeds use the `SmallLoadRules` scope. The half-turn and the extra-band loop use the user's turning diameter and turn speed. The ribbon fillet and the manual-assist cap use the user's turning diameter. The fallback clock uses the scope when one is active. A blade-up grade gap is timed at the fill speed. Built-in values remain only when no scope exists.

Every default acceptance check passed. All five fingerprints, hours, diesel figures, residue figures, and phase lines match T10c. The 75% runs and the 60 ft run moved, which is what a different machine should do.

## Build and tests
- Build: pass. `HaulBuilder.Tests` and `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: the fast suite (`Category!=Slow`, Release) reported 376 passed, 5 failed, 0 skipped, 381 total, duration 4 m. T10c was 374 passed, 4 failed, 378 total. The three extra tests are `MachineSettingScopeTests`. One of the five failures was `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages`, the same progress flake recorded in T10. Run alone afterwards, that test passed in 32 s. The quiet count is 377 passed, 4 failed, 381 total.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.

The 75% and 60 ft runs used a temporary `T10E_SPEED_SCALE` and `T10E_TURNING_DIAMETER_FT` hook in `ProfileReport`, applied after the settings file. Unset, it left the options alone. `git checkout` restored `Program.cs` before the commit. The settings files still do not carry a speed or a turning diameter.

## What changed
`ResidualPairing` load, loaded, empty, and spread speeds, and `T_TURN_S`, read the scope on every access. `T_TURN_S` is a half circle: π × radius / turn speed, with radius = diameter × 0.5 × feet-to-metres. `ClusterHauling` ranks a pair at the user's loaded and empty speeds plus the existing 12 s acceleration and 12 s deceleration. `StripLanes` cut and fill speeds read the scope. The extra-band charge is 35 s × (diameter / 45 ft) × (4 mph / turn speed), which is 35 s at the default machine.

`FlowRibbonSearch.DefaultClock` builds cut, loaded, fill, empty, and turn from the scope when one is active. Acceleration, deceleration, and field efficiency stay 12 s, 12 s, and 0.8, because those three are not on the scope. With no scope it keeps the built-in clock.

`CoveragePlanner` fillets a ribbon at the user's turning radius. `EstimateRunOverheadM` still uses the coverage constants. `TransitPlanner.Connect` resolves the manual-assist cap before the cache key. The omitted 45 ft argument becomes the user's diameter when a scope is active and the diameter is not 45 ft. Any other requested length is kept. At 45 ft the caller's bits are returned unchanged.

`TripGuidance.AddStraight` times a blade-up grade gap at `TimeParams.FillSpeedMph`.

Each of those reads records one line in a new "Machine quantities" section of the debug trace.

## Regression
Compared with the T10c `summary.json` and the phase lines in the T10c trace. The comparison skips the run name, build commit, output directory, wall-clock time, the settings-file note, and the lineup label. `--expect` also checked the fingerprint. Hours, diesel, residue, warnings, and the fingerprint are in the compared set. Every compared field and every phase line matched. No default number moved, so the runs were not adjusted.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness mm | Drivability warnings | Hauls with cut but no dump | Matches T10c? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 8 | 0 | yes, every compared number |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 0 | 0 | yes, every compared number |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.629 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 | 0 | 0 | yes, every compared number |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 78.353 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 | 0 | 0 | yes, every compared number |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.745 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 | 0 | 0 | yes, every compared number |

Shop 2 Finish deterministic hours are 182.00968464817942 and diesel is $7824.314742177686. The entry 1 m row is 158.98647418805032 h and $6936.826649069335. Area C Finish is 11.192883502224522 h and $487.4343500963713. Area C Intermediate is 3.753057837822326 h and $164.98203896521923. Area B Finish is 6.0774286944519735 h and $262.50340006107353. Each delta against T10c is zero. Manual assists are 653 on Shop 2 Finish and 220 on the entry run, and 0 on Area C and Area B.

The default traces record the scope at the built-in machine: cluster haul loaded 10 mph and empty 13 mph, strip cut 4 mph, strip fill 5 mph, strip loop 35 s at 45 ft and 4 mph, manual-assist cap 45 ft. All of those lines say `(scope)`.

## 75% speeds, beside T10d
Same probe as T10d: cut 3 mph, loaded 7.5, fill 3.75, empty 9.75, turn 3. Grade speed stayed 8 mph. Acceleration and deceleration stayed 12 s. Route order is still by distance. These rows are not an identity check. T10d's 75% Finish kept the default haul list because the scrap pricers still used the built-in speeds. They now use the slower machine, so the haul list can change.

| Field | Run | Hauls | Det. h | Sched. h | Diesel $ | Residue (BCY / cells) | Fingerprint |
|---|---|---|---|---|---|---|---|
| Area C Finish | T10d 75% | 163 | 14.548390476503045 | 18.185488095628802 | 634.7438882747023 | 20.130 / 80 | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Area C Finish | T10e 75% | 168 | 13.027940689664751 | 16.28492586208094 | 562.4274930162297 | 28.034 / 103 | `c5b3745fb549de1136cfcc4b1a7e437c642f9faf5dc7fd9bad145b4da0783eda` |
| Area C Intermediate | T10d 75% | 77 | 5.127480760906288 | 6.4093509511328595 | 225.2781115985878 | 71.955 / 178 | `28db7d7ab6121c11bdfcaab157ea8bb9d3126351a728cdcc88064ffac55422a0` |
| Area C Intermediate | T10e 75% | 75 | 5.026056615988709 | 6.282570769985885 | 220.9998045133575 | 104.591 / 245 | `cac1b87e92d8262f041c2205935244dbb612bdcac21d884d087784b3110854f2` |

Finish phase lines, T10d 75% then T10e 75%:

| Phase | T10d 75% | T10e 75% |
|---|---|---|
| Lineup cut | 0.4814 h, 3311.0043 m | 0.4355 h, 2969.7807 m |
| Cut | 1.7602 h, 8497.9772 m | 1.3761 h, 6643.8128 m |
| Exit cut | 0.2384 h, 1640.586 m | 0.2224 h, 1533.8298 m |
| Transit | 5.3975 h, 35169.6907 m | 4.6405 h, 30341.4917 m |
| Fill | 1.223 h, 7281.7359 m | 1.0479 h, 6233.2729 m |
| Exit fill | 0.3491 h, 2538.603 m | 0.3298 h, 2394.8517 m |
| Lineup fill | 0.2496 h, 1852.4982 m | 0.1939 h, 1439.4942 m |
| Turn to grade | 1.6961 h, 8192.525 m | 1.7481 h, 8443.8295 m |
| Lineup grade | 0.3184 h, 2538.603 m | 0.3013 h, 2394.8517 m |
| Grade | 0.8629 h, 7281.7359 m | 0.7435 h, 6233.2729 m |
| Exit grade | 0.2263 h, 1852.4982 m | 0.1737 h, 1439.4942 m |
| Transit to next cut | 1.7456 h, 15473.9807 m | 1.8151 h, 16290.1897 m |

Intermediate phase lines, T10d 75% then T10e 75%. The three exit lines are 0 h, 0 m on both.

| Phase | T10d 75% | T10e 75% |
|---|---|---|
| Lineup cut | 0.0215 h, 106.1223 m | 0.0203 h, 99.77 m |
| Cut | 0.7313 h, 3530.2261 m | 0.7355 h, 3550.294 m |
| Transit | 1.7501 h, 9842.3798 m | 1.6966 h, 9507.656 m |
| Fill | 0.547 h, 3238.1425 m | 0.5332 h, 3153.8951 m |
| Lineup fill | 0.0107 h, 56.6017 m | 0.01 h, 53.1356 m |
| Turn to grade | 0.7999 h, 3863.7489 m | 0.7792 h, 3763.7005 m |
| Lineup grade | 0.0475 h, 127 m | 0.0463 h, 124 m |
| Grade | 0.4504 h, 3238.1425 m | 0.4368 h, 3153.8951 m |
| Transit to next cut | 0.7691 h, 6682.6259 m | 0.7682 h, 6643.5293 m |

Both 75% traces say `(scope)` and the user's speeds: cluster haul loaded 7.5 mph and empty 9.75 mph, strip cut 3 mph, strip fill 3.75 mph, strip loop 46.667 s at diameter 45 ft and turn 3 mph, manual-assist cap 45 ft. The loop is 35 × (4 / 3). The assist cap stays 45 ft because the diameter was not changed.

## Turning diameter 60 ft
Area C Finish, speeds left at the defaults, `MinimumTurningDiameterFt` = 60. Hauls 162, deterministic 13.302602037835513 h, scheduled 16.62825254729439 h, diesel $573.0461466902829, residue 25.572 BCY / 84 cells, roughness 7.765 mm, fingerprint `3d8b92ca58de2a8f00600c28b69d0e36b49092b1973c71e72b73b0c5c92277e3`. The default of this same field is 163 hauls, 11.193 h, and $487.43.

The trace says strip loop 46.667 s at diameter 60 ft and turn 4 mph `(scope)`, and manual assist cap 60 ft `(scope)`. The loop is 35 × (60 / 45). Cluster haul stayed at loaded 10 mph and empty 13 mph. Strip cut stayed 4 mph and strip fill stayed 5 mph.

## Tests added
`MachineSettingScopeTests` has three facts.
- `NoScope_UsesTheBuiltInMachine`. Residual speeds are 4, 10, 13, and 5 mph. The half-turn matches a 45 ft circle at 4 mph. Strip cut is 4 mph, strip fill is 5 mph, and the loop is 35 s. A 100 m cluster haul is 24 s plus 100 m at 10 mph plus 100 m at 13 mph. The fallback clock is cut 4, loaded 10, fill 5, empty 13, turn 4. The fillet radius is the 45 ft circle. A 45 ft assist request stays 45 ft. A 100 m grade gap at fill 5 mph is 100 / (5 mph).
- `Scope_UsesTheUsersMachine`. Options are cut 3, loaded 7.5, fill 3.75, empty 9.75, turn 3, diameter 60 ft. Each site above returns that machine. The strip loop is 35 × (60 / 45) × (4 / 3). After the scope is disposed, the loop is 35 s again and a 45 ft assist request stays 45 ft.
- `Scope_KeepsAnExplicitAssistLength`. With a 60 ft diameter, an explicit 10 m assist request stays 10 m.

## Sites the field runs did not call
None of the eight traces contains a residual-pairing line, a ribbon-fillet line, a default-clock line, or a grade-gap line. Area C and Shop 2 planned through cluster and strip packing, so `ResidualPairing` and `DefaultClock` were not asked. No ribbon centerline was filleted. No blade-up grade gap was timed. The unit tests are the evidence for those four sites. The traces do confirm cluster haul, strip cut, strip fill, strip loop, and the manual-assist cap.

## Acceptance checks
- Default settings match T10c in every compared number: PASS. Shop 2 Finish 182.010 h and $7824.31. Shop 2 entry 1 m / exit 0 is 158.986 h and $6936.83. Area C Finish `31992f7c…`. Area C Intermediate `6ef939fe…`. Area B `5b499caa…`.
- 75% probe reported beside the T10d 75% runs: PASS. Hauls, hours, diesel, residue, and fingerprints are in the table above. The traces show the user's speeds at every site these runs called.
- Area C Finish at a 60 ft turning diameter: PASS for the assist cap and the strip loop, both of which follow 60 ft in the trace. The fillet and `T_TURN_S` were not called on this field. The unit test shows both at 60 ft.
- Each site uses the scope when one is active, and the fallback when not: PASS. The three new tests passed.
- Fast-suite failures did not grow: PASS. The standing four failures remain. The fifth suite failure passed when run alone.
- Designer was not edited: PASS.

## Anything outside the brief
The debug trace gained a "Machine quantities" section so the acceptance runs can show the value each site used. It does not change a price or a path.

## Questions / concerns for the architect
At 75%, Finish went from T10d's unchanged 163 hauls and 14.548 h to 168 hauls and 13.028 h. The metres fell with the new haul list, so the hours are lower than T10d's 75% run even though the machine is slower. Intermediate went from 77 hauls to 75. The strip loop at 75% is 46.667 s, and the cluster ranking now uses 7.5 and 9.75 mph, so a different scrap trip can win.

The 60 ft run shows the assist cap and the strip loop. It does not show the ribbon fillet or `T_TURN_S`, because Area C never called them. `DefaultClock` and the grade-gap branch were also never called on these jobs.

## Output locations
- `output/profiles/T10e/shop2-finish/`
- `output/profiles/T10e/shop2-entry1m-exit0/`
- `output/profiles/T10e/area-c-finish/`
- `output/profiles/T10e/area-c-intermediate/`
- `output/profiles/T10e/area-b-finish/`
- `output/profiles/T10e/area-c-finish-75/`
- `output/profiles/T10e/area-c-intermediate-75/`
- `output/profiles/T10e/area-c-finish-60ft/`

Each directory has `summary.json`, `stats.txt`, `trace.txt`, and `predicted.agd`.

## Commit
Branch `profiles`. Work commit `4e35b4a`, message "Read scrap-trip speeds and the turning circle from the user's settings."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.
