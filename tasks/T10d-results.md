# T10d results

## Summary
This is a report. No library change is committed. The published guidance clock already uses the user's cut, fill, loaded, empty, and turn speeds. Several scrap-trip pricers still time the work at the built-in speeds, and a ribbon fillet still uses the built-in turning circle. On Area C Finish, 75% of the four travel speeds and the turn speed kept the haul list and raised the hours. On Area C Intermediate the haul list changed.

## Build and tests
- Build: `ProfileReport` Release was rebuilt for the measurement, then the probe was removed. The tree matches `profiles` aside from this report.
- Tests: not run. No production code remains changed.
- Failed test names: none from this task.

The probe was an environment variable `T10D_SPEED_SCALE` in `ProfileReport`, applied after the settings file. It is not in the commit. `git checkout` restored `Program.cs`.

## Reference runs
Settings: `settings/area-c.json`. That file does not set a speed, so the baseline is the library default: cut 4 mph, loaded 10, fill 5, empty 13, turn 4. Grade speed stayed 8 mph. Acceleration and deceleration stayed 12 s. The 75% run is cut 3, loaded 7.5, fill 3.75, empty 9.75, turn 3. Route order is by distance (`Optimize route order by distance: yes`), so those speeds do not reorder the route.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Fingerprint | Matches default? |
|---|---|---|---|---|---|---|---|
| Area C | Finish, default speeds | 163 | 11.193 | 13.991 | 487.43 | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` | yes, same as T10c |
| Area C | Finish, speeds at 75% | 163 | 14.548 | 18.185 | 634.74 | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` | haul list yes; hours and diesel no |
| Area C | Intermediate, default speeds | 75 | 3.753 | 4.691 | 164.98 | `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` | yes, same as T10c |
| Area C | Intermediate, speeds at 75% | 77 | 5.127 | 6.409 | 225.28 | `28db7d7ab6121c11bdfcaab157ea8bb9d3126351a728cdcc88064ffac55422a0` | no |

Finish raw hours are 11.192883502224522 and 14.548390476503045 (ratio 1.300). Diesel is $487.4343500963713 and $634.7438882747023. A pure 4/3 scale of every phase would be 1.333. The haul list did not change, and every phase kept the same metres. Cut and the turn-to-grade scaled by 4/3. Transit and grade scaled by less. Grade speed was still 8 mph. Grade time rose because acceleration is the empty speed divided by the 12 s acceleration time, and the empty speed was 75%.

| Finish phase | Default h | 75% h | Metres (both) |
|---|---|---|---|
| Lineup cut | 0.384 | 0.4814 | 3311.0043 |
| Cut | 1.3202 | 1.7602 | 8497.9772 |
| Exit cut | 0.1901 | 0.2384 | 1640.586 |
| Transit | 4.1305 | 5.3975 | 35169.6907 |
| Fill | 0.9193 | 1.223 | 7281.7359 |
| Exit fill | 0.2772 | 0.3491 | 2538.603 |
| Lineup fill | 0.1988 | 0.2496 | 1852.4982 |
| Turn to grade | 1.2722 | 1.6961 | 8192.525 |
| Lineup grade | 0.2581 | 0.3184 | 2538.603 |
| Grade | 0.6928 | 0.8629 | 7281.7359 |
| Exit grade | 0.1843 | 0.2263 | 1852.4982 |
| Transit to next cut | 1.3654 | 1.7456 | 15473.9807 |

Intermediate raw hours are 3.753057837822326 and 5.127480760906288. The haul list changed (75 hauls to 77), so the phase metres changed too. Cut 3525.8377 m to 3530.2261 m. Transit 9189.556 m to 9842.3798 m. Fill and grade 3153.8948 m to 3238.1425 m. That change comes from the cost search, which prices the next trip with the user's clock. It does not come from route order.

## Where a machine quantity bypasses the options
`HaulBuilderOptions` itself starts at `Constants.DEFAULT_*`. That is the option default, not a bypass. The rows below read a constant or a literal on a path that can run after the user has set the option.

A "different answer at 75%" means the number that site computed on these runs was the default speed, while the user's speed was 75%. Sites that already read the option used 75% and would not differ.

### Listed in the brief

| Site | What it computes | Effect | User value reachable? | At 75% on Area C |
|---|---|---|---|---|
| `FlowRibbonSearch.cs:953-959` `DefaultClock` | Cut 4, loaded 10, fill 5, empty 13, accel 12, decel 12, efficiency 0.8. Turn speed falls through `TimeModel.cs:31` to 4. | Seconds per yard when `Optimize` is called with no clock. That can change which trip is kept. | The engine passes a clock built from the options (`HaulBuilderEngine.cs:269-277`), including turn speed. | Not the engine path. `HaulResidualEdgeCompleter.cs:85` and the cleanup `Optimize` at `HaulDeferredCleanupCompleter.cs:152` omit the clock. Cleanup's `Optimize` is skipped while `SmallLoadRules` is active, which the engine always pushes. The edge call is skipped once cluster mode starts. Area C's trace built cluster and thin-cut trips, so this clock was not the one that priced the search. If it had run, it would have used 4/10/5/13 against the user's 3/7.5/3.75/9.75. |
| `FlowRibbonSearch.cs:235,251-256` | Default blade width and turning circle when the argument is 0. | Planning geometry. | Callers can pass both. The engine does. | Used the user's blade and circle. No difference at 75% (those were not scaled). |
| `ResidualPairing.cs:19-28` and `:1598-1600` | Load 4, haul 10, empty 13, spread 5 mph. `T_TURN_S` is a half-turn at the 45 ft circle and 4 mph, computed once. | Pair cost inside cluster and thin-cut (`BowlCycle`, `WorkSeconds`). Can change which scrap trip is built. Not the published guidance hours. | No. The constants are the only speeds. | Used 4/10/5/13/4 on both runs. The user's 75% would change the seconds. A ranking that also adds a fixed loop can change the trip. These runs did not show that other ranking. |
| `SmallLoadRules.cs:386-402` | Fallback cut, turn, loaded, empty, and fill speeds. | Used only when no scope is set, or the option is not positive. | `Push` (`:449-461`) copies the option when it is positive. The engine calls `Push`. | Used 3, 3, 7.5, 9.75, and 3.75. No difference. |
| `SmallLoadRules.cs:355,378,382,422,485` | Fallback blade, equipment length, and turning circle. | Same fallback rule. | `Push` copies a positive option. | Not part of the speed scale. Area C leaves them at the option defaults, so the fallback number equals the option. |
| `GuidanceTiming.cs:148,152` | Property initializers: acceleration and deceleration from 13 mph over 12 s. | Only `new Options()` with no source. | `Options(HaulBuilderOptions)` at `:102-105` overwrites both from the user's empty speed and the user's accel and decel times. `GuidancePlanner` uses that constructor (`:318`, `:446`, `:491`). | The initializer was not the value used. Production accel fell with the empty speed (9.75 mph / 12 s). That is why Finish grade hours rose on an unchanged distance. |
| `GuidanceTiming.cs:110-130` | The same class's speed and radius initializers. | Same. The constructor overwrites them from the options. | Yes, through the constructor. | Used the user's 75% speeds. The published phase table is that clock. |
| `Routing.cs:54-55,71-72,121-122,514-515` | Default empty speed 13 mph and turn speed 4 mph, and the 45 ft circle, on `TransitionCostEvaluator`, `SequencePasses`, and `RefineRouteOrder`. | Route order, when order is by seconds. | The engine and `BandProductionRoute` pass `Opt.UnloadedTravelSpeedMph`, `Opt.TurnSpeedMph`, and `Opt.MinimumTurningDiameterFt` (`HaulBuilderEngine.cs:538-558`, `:1245-1255`, `:4521-4535`). `HaulCycleChainOptimizer.cs:123-129` also passes its arguments through. That optimizer is not called. | The arguments were the user's 9.75 and 3 mph. Order on these runs is by metres, so the speeds did not change the sequence. |
| `TimeModel.cs:31` | `TurnSpeedMph` parameter default, 4 mph. | Dubins arc time on a clock that omits the argument. | Every clock the engine and `RoadPadBuild` build from options passes `TurnSpeedMph`. `DefaultClock` does not. | The published phases used the user's 3 mph turn. `DefaultClock` would still say 4. |
| `TripGuidance.cs:5356` `AddStraight` | A blade-up grade gap at fill speed 5 mph. | Seconds on that gap only. `TripGuidance.Build` is the road stage. | The clock is in scope and is not read. The lane and the arcs already use the clock (T10c). | Area C has `statusRoad` 0, so this gap was not timed. If it had run it would have stayed at 5 mph against the user's 3.75. |

### Other production bypasses

| Site | What it computes | Effect | User value reachable? | At 75% on Area C |
|---|---|---|---|---|
| `ClusterHauling.cs:348-351` | Haul seconds from `ResidualPairing` loaded and empty speeds, plus 12 s accel and 12 s decel. | Which cluster pair wins. | No. | Used 10 mph, 13 mph, and 24 s. The user's 7.5 and 9.75 would change the seconds. The fixed 24 s means a uniform speed change can also change the winner. |
| `StripLanes.cs:26-32` and `:300` | Cut 4 mph, fill 5 mph, and 35 s per extra band. | Seconds on a strip, which feed the same pairing. | A caller can pass `_Speed`. The residual ground used here does not pass the user's speed, so the constant wins. | Used 4 and 5 mph and 35 s. The user's speeds would change the seconds. The 35 s loop would not scale, so the chosen band can change. |
| `StripLanes.cs:14-17` and `:1049-1063` | Cut cap 61 mm and spread cap 100 mm, then the smaller of that and the grid's max depth. | How deep one scrap trip may cut or fill. | The grid max depth is the option. The 61 mm and 100 mm caps are not. | Not scaled. Area C's max depth is 61 mm, so the cut cap matches the option. The 100 mm spread cap loses to the 61 mm grid. |
| `StripLanes.cs:20,38` | Turn radius 8 m, marked unused by area trips, and the default blade width. | Blade width splits bands. | The blade constant is not the option. | Not scaled. Area C's blade is the option default, so the number matches. |
| `ThinCut.cs:78` and `:200` | `ResidualPairing.Plan` is given the default blade width. | Band width for thin-cut pairs. | The user's blade is not passed. | Same as the option default on Area C. |
| `CoveragePlanner.cs:29` and `:861` | Ribbon centerline is filleted at half of the 45 ft circle. | The driven centerline of a ribbon. Can change guidance distance. | `PlanRibbon` does take a turning circle, and guidance passes the user's circle into that call. This fillet does not read it. | Not scaled. Both runs used the 45 ft circle. |
| `CoveragePlanner.cs:23-32` and `:1853` | Lineup, exit, and radius inside `EstimateRunOverheadM`. | Overhead metres. | No. | Tests call it. Production guidance does not. |
| `TransitPlanner.cs:156-157` | Manual-assist cap 45 ft. Edge allowance defaults to the default blade. | Whether a connector is accepted, and how far it may leave the grid. | Callers can pass both. The production `Connect` calls found omit them, so 45 ft and the default blade are what run. Some later `FieldEdgePolicy` calls pass the grid size or the real blade instead. | Not scaled. |
| `DubinsConnector.cs:221` `DefaultRadiusM` | Half of the 45 ft circle. | Test courses. | Callers pass a radius into `Connect`. | No production caller. |
| `Swaths.cs:672-677` | Equipment length 43 ft and the default circle when the caller leaves the sentinel. | Legacy guidance metrics. | The argument can be passed. | The engine's guidance is `GuidancePlanner`, not `Swaths.BuildGuidance`. |
| `GuidancePlanner.cs:65-79` and `:403-405` | Radius, lineup, minimum run, and stitch radius fall back to the 45 ft circle and the 43 ft machine. | Planning geometry. | The active geometry and a positive `MinimumTurningDiameterFt` replace them. Production sets both. | Used the option. Not scaled. |
| `HaulBuilderEngine.cs:1459-1461` | Drivability radius falls back to the 45 ft circle. | Warnings, not the haul list. | Used when the option is not positive. | Option is 45 ft. Not scaled. |
| `HaulBuilderEngine.cs:1592` | Cycle check starts at compaction 1.2, then uses `Grid.Compaction` when that is positive. | The cycle check. | The grid value is the option's cut/fill ratio. | Not scaled. |

`HaulBuilderOptions` constructor (`:16-37`) and `EquipmentWidthFt = 14.0` (`:42`) are the option defaults. Nothing in the 75% run bypassed them.

## Acceptance checks
- Every machine quantity taken from `Constants.DEFAULT_*` or a hardcoded machine number, instead of the run's options, is listed: PASS. Option-constructor defaults are identified as defaults, not bypasses.
- Each row says what it computes, whether it can change a plan or the published hours, and whether the user's value can reach it: PASS.
- Production callers of the defaulted parameters are named: PASS.
- Area C Finish and Intermediate at 75% of the four travel speeds and the turn speed: PASS. Finish hours rose and the fingerprint stayed. Intermediate hours rose and the fingerprint changed.
- Listed sites that would differ at 75% are called out in the table: PASS.
- No code change committed: PASS. The speed probe was reverted.
- Designer was not edited: PASS.

## Anything outside the brief
none

## Questions / concerns for the architect
The published hours already follow the user's speeds. The Finish grade line rose on an unchanged distance because acceleration is the empty speed over 12 s, not because grade speed changed.

The clocks that still ignore a changed machine, on a path Area C does run, are `ResidualPairing` (including `T_TURN_S`), `ClusterHauling.cs:348-351`, and `StripLanes` cut, fill, and 35 s loop. They price scrap trips. The cost search then reprices the built trip with the user's clock, which is why Intermediate's haul list moved while those pricers stayed on the default speeds. Wiring the pricers would let the user's speeds change which scrap trip is built, not only how the built trip is scored.

`CoveragePlanner` fillets a ribbon centerline at the 45 ft circle. `TripGuidance.AddStraight` still times a grade gap at 5 mph. `TransitPlanner` still caps a manual assist at 45 ft. Say which of those should read the option.

## Output locations
- `output/profiles/T10d/area-c-finish/`
- `output/profiles/T10d/area-c-finish-75/`
- `output/profiles/T10d/area-c-intermediate/`
- `output/profiles/T10d/area-c-intermediate-75/`

Each directory has `summary.json`, `stats.txt`, `trace.txt`, and `predicted.agd`.

## Commit
Branch `profiles`. Work commit `546b6fa`, message "Record which machine constants still ignore the user's speeds."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.
