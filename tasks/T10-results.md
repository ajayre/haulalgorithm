# T10 results

## Summary
This task measured every public haul setting that can change the plan, the hours, or the diesel figure. No planning code changed. `ProfileReport sweep` assigns one property and calls the same `HaulBuilderEngine.Run` path as `run`. Shop 2 Finish, Area C Finish, and Area C Intermediate baselines keep the T09 fingerprints. Area B Finish, used as the third field, keeps the T09 fingerprint as well.

Of the settings that were perturbed, the ones that move hours or residue are the grid, the profile bundle, the grade band, the publish floor, residue sweep, blade-up cap, lineup lengths, the machine description (capacity, swell, cut/fill ratio, depth, blade, speeds, turning diameter, equipment length), minimum work length, and a handful of optimisation switches (reorder window at 0, banding, distance order, cluster load fraction, the optimisation top-up, multi-pass reach, bulk depth, fragments, cleanup sweeps). Field efficiency changes scheduled hours only. Grade speed changes hours and leaves the haul list alone. Fifty-nine settings stayed inside 0.5 percent on every metric on the fields where they were run. The guidance Dubins knobs, the gated optimiser parameters, the land-plane band, and the road and pad scalars were also inside 0.5 percent on Area B Finish. Diesel price and fuel rate scale the dollar and leave the plan alone. One ponding setting, `WhiteBoxToolsWorkDirectory`, is copied and never read.

## Build and tests
- Build: pass. `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: 372 passed, 4 failed, 0 skipped, 376 total. Fast suite, `Category!=Slow`, Release. The suite was started while Area B and Shop 2 were also running. That pass reported 371 passed and 5 failed in 4 m 8 s. The extra failure was `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages` (percentages were not monotonic at line 111). Run alone afterwards, that test passed in 36 s. The standing four failures are unchanged.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — cells off the finish tolerance.
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — deferred cells are labelled field-edge heading, not the short-run reason.

## Reference runs
The sweep builds options the way `run` does: the settings file, then `--plan-profile`. It leaves the debug trace and the predicted AGD off, and it forces `DrivabilityCheck.ThrowOnViolation` and `CycleCheck.ThrowOnViolation` false for the timed call (the reference files already leave both false). Each baseline row is the unperturbed plan.

Settings files set `allowLeaveField` (true on Area B and Area C, false on Shop 2), `includeGuidanceCsv` false, `maxDepthMm` 60.999878, `toleranceMm` 9.99998, and diesel `maxFuelGalPerHour` 12.5, `maxDrawbarHp` 176.35, `pricePerGallon` 4.82. Grade tolerance, the publish floor, blade-up, and residue sweep are listed under `ignoredAtHead` and are not applied by the JSON. The profile fills them.

Finish profile, where the caller has not assigned the option: grade band 0 mm (off), publish floor 0 (off), residue sweep off, blade-up cap 0 (unlimited). Allow-leave stays the settings-file value. Lineup lengths stay unset, so both are the equipment length, 43 ft.

Intermediate profile: grade band 25 mm, publish floor 0.25, residue sweep on, blade-up cap 0, entry 1 m (`LineupLengths.JOIN_ENTRY_FT`), exit 0. It does not set `LineupMode`. Allow-leave stays the settings-file value because that file already set it.

| Field | Profile | Hauls | Det. h | Sched. h | Diesel $ | Guided cut BCY | Residue BCY | Roughness | Warnings | Cycle violations | Fingerprint |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 46639.491 | 118.590 | 8.479 mm | 8 | 0 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 978.770 | 20.130 | 6.774 mm | 0 | 8 | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 833.453 | 92.255 | 16.492 mm | 0 | 0 | `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 774.939 | 22.890 | 18.606 mm | 0 | 0 | `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |

These four fingerprints, haul counts, hours, diesel dollars, residue volumes, roughness, and warning counts match the T09 published figures. Mean load, cut BCY, dumped BCY, land-plane volume, residue cell count, and hauls with cut but no dump were not recorded by the sweep. T09 published those for the same fingerprints.

## How a setting was moved
One setting at a time, from that field's baseline. Numeric values at about −50% and +50% of the value after the settings file and the profile. Integers round half away from zero and clamp to the legal range. A value that lands back on the baseline is skipped. Booleans flip. Enums take each other name.

Zeros and nulls do not use half of zero:

| Setting | Baseline meaning | Values used |
|---|---|---|
| `GradeToleranceMm` | 0 is off (use `ToleranceMm`) | 25 mm and 50 mm on Finish. Intermediate baseline is 25 mm, so ±50% (12.5 and 37.5) |
| `MinTripLoadPct` (publish floor) | 0 is off | 0.15 and 0.25. Intermediate also ran the explicit 0 |
| `MaxBladeUpTransitM` | 0 is unlimited | 30 m and 60 m |
| `Optimization.MultiPassReachFt` | 0 is twice the turning diameter (90 ft at 45 ft) | 45 ft and 135 ft |
| `Optimization.BulkMaxDepthPerPassFt` | 0 keeps the grid depth cap | 0.1 ft and 0.3 ft |
| `MinimumWorkLengthFt` | 0 with the switch on is half the equipment length (21.5 ft) | ±50% of 21.5 ft |
| `Optimization.LandPlaneMaxMoveMm` | 0 is also 25 mm | ±50% of 25, and 0 |
| `EntryLineupFt` | unset means the equipment length | ±50% of that length, floored at 3.28 ft |
| `ExitStraightFt` | unset means the equipment length; 0 is a real zero | ±50% of 43 ft on Finish. Intermediate baseline is 0, so 10 ft and 43 ft |
| `FieldEfficiency` | must be in (0, 1] | −50% is 0.4. +50% of 0.8 clamps to 1.0 |
| `Optimization.ClusterModeAverageWindow` | comment says 0 keeps the ribbon; validation rejects below 1 | 2 and 5. Zero was not run |
| `Optimization.MaxFragmentsPerTrip` | comment says below 1 means 8; validation rejects below 1 | ±50% of 8. Zero was not run |
| `Optimization.RouteReorderWindow` | 0 disables relocation | ±50% of 200 (100 and 300), and 0 |
| `Optimization.PairRefinementRounds` | 0 skips refinement on a non-ribbon plan | ±50% of 8, and 0 |
| `Diesel.EmptyRigWeightLb` and the five load-factor overrides | unset | weight 40000 lb and 80000 lb; each load factor 0.5 and 1.0 |
| `Diesel.RollingResistance` | unset uses 0.06 | ±50% of 0.06 |
| `Diesel.SoilDensityLbPerBcy` | unset uses 2700 | ±50% of 2700 |
| `Diesel.IdleHours` | 0 | 0.5 h and 1 h |
| `BladeShapingHoursPerFt` / `PerPad` | 0 | 0.01 and 0.05 h/ft; 0.25 and 1 h/pad |
| `Diesel.SoilCondition` | unset | Firm, Tilled, Soft |

`machine` in the tables means the setting describes the rig: speeds, capacity, swell, cut/fill ratio, blade, depth, turning diameter, equipment length, lineup lengths, and the diesel inputs.

A thrown run has an empty fingerprint. The one-line log prints `fp=same` for that empty string. The `error` field in `sweep.jsonl` is the record. Those rows are changes, not quiet rows.

## What moved
Largest hours-or-residue move on Area C Finish, one row per setting. Percents are of that field's baseline. The full assignment and the unrounded percents are in `output/profiles/T10/area-c-finish/sweep.jsonl`. `SkipHaulPlan` and `SkipGuidance` are run switches and are listed after the table.

| Setting | Value | Hauls | Det. h % | Sched. h % | Residue % | Fingerprint | machine |
|---|---|---|---|---|---|---|---|
| `GridSizeFt` | −50% (4.25 ft) | 175 | +201.37 | +201.37 | +69.64 | changed | |
| `GradeToleranceMm` | 50 mm | 69 | −71.08 | −71.08 | +1242.66 | changed | |
| `PlanProfile` | Intermediate | 75 | −66.47 | −66.47 | +358.29 | changed | |
| `MinTripLoadPct` | 0.25 | 72 | −57.11 | −57.11 | +817.86 | changed | |
| `TurnSpeedMph` | −50% | 157 | +47.17 | +47.17 | +8.29 | changed | machine |
| `BladeWidthMm` | −50% | 220 | +37.79 | +37.79 | +128.10 | changed | machine |
| `Optimization.MaxCleanupSweeps` | 0 | 121 | −37.36 | −37.36 | +136.60 | changed | |
| `CutFillRatio` | −50% | 73 | −33.94 | −33.94 | +2524.01 | changed | machine |
| `UnloadedTravelSpeedMph` | −50% | 198 | +31.47 | +31.47 | +62.53 | changed | machine |
| `SwellFactor` | +50% | 179 | −9.98 | −9.98 | +92.15 | changed | machine |
| `MaxDepthMm` | +50% | 148 | −13.57 | −13.57 | +85.81 | changed | machine |
| `EnableMinimumWorkLength` | off | 133 | −12.05 | −12.05 | −83.23 | changed | |
| `ScraperCapacityLcy` | +50% | 155 | +14.62 | +14.62 | +181.73 | changed | machine |
| `MinimumWorkLengthFt` | +50% of 21.5 ft | 162 | +5.99 | +5.99 | +58.92 | changed | |
| `EntryLineupFt` | +50% | 171 | +11.31 | +11.31 | +52.34 | changed | machine |
| `ExitStraightFt` | +50% | 171 | +11.31 | +11.31 | +52.34 | changed | machine |
| `Optimization.ClusterModeLoadFraction` | 0 | 168 | +6.82 | +6.82 | +61.59 | changed | |
| `Optimization.MultiPassReachFt` | 45 ft | 181 | +8.90 | +8.90 | +53.29 | changed | |
| `FillSpeedMph` | −50% | 172 | +17.21 | +17.21 | +43.16 | changed | machine |
| `LineupMode` | Join1m | 194 | +2.17 | +2.17 | +42.46 | changed | |
| `EquipmentLengthFt` | +50% | 164 | +7.65 | +7.65 | +42.39 | changed | machine |
| `LoadedTravelSpeedMph` | −50% | 156 | +5.14 | +5.14 | +42.09 | changed | machine |
| `ToleranceMm` | −50% | 164 | +17.19 | +17.19 | +41.76 | changed | |
| `AccelerationTimeS` | −50% | 168 | −12.45 | −12.45 | +39.26 | changed | machine |
| `DecelerationTimeS` | −50% | 168 | −12.48 | −12.48 | +39.26 | changed | machine |
| `MaxBladeUpTransitM` | 30 m | 263 | +20.91 | +20.91 | +35.00 | changed | |
| `MinimumTurningDiameterFt` | −50% | 184 | −8.00 | −8.00 | +34.76 | changed | machine |
| `CutSpeedMph` | −50% | 166 | +22.72 | +22.72 | +32.55 | changed | machine |
| `Optimization.BulkMaxDepthPerPassFt` | 0.3 ft | 156 | −4.32 | −4.32 | +29.38 | changed | |
| `ResidueSweep` | on, floor still 0 | 172 | +8.61 | +8.61 | −27.38 | changed | |
| `Optimization.OptimizeRouteOrderByDistance` | off | 168 | +6.59 | +6.59 | +26.59 | changed | |
| `Optimization.MinTripLoadPct` | −50% of 0.15 | 176 | +9.17 | +9.17 | +19.06 | changed | |
| `Optimization.MaxFragmentsPerTrip` | −50% | 177 | +9.44 | +9.44 | +15.92 | changed | |
| `Optimization.EnableEarlyFullStripBanding` | off | 168 | +0.54 | +0.54 | −0.65 | changed | |
| `Optimization.RouteReorderWindow` | 0 | 168 | +5.74 | +5.74 | +1.27 | changed | |
| `FieldEfficiency` | 0.4 | 163 | 0 | +100 | 0 | same | |
| `GradeSpeedMph` | −50% | 163 | +4.61 | +4.61 | 0 | same | machine |
| `Optimization.EnableMultiRouteExchange` | on | — | throw | throw | throw | no result | |
| `Guidance.AllowLeaveField` | false | — | throw | throw | throw | no result | |

`Optimization.EnableEarlyFullStripBanding` off changes the Finish fingerprint with hours +0.54% and residue −0.65% (168 hauls). On Intermediate the haul count stays 75, deterministic hours are −2.28%, and residue is −6.42%.

`SkipHaulPlan` true empties the plan: 0 hauls, deterministic hours −100%, residue +9255% on Area C Finish, fingerprint changed. `SkipGuidance` true on Area C Finish: 165 hauls, deterministic hours −39.69%, residue −83.23%, fingerprint changed. On Intermediate it is 74 hauls and 4.523 det h. Both are debug switches. They are excluded from the Shop 2 top ten.

Intermediate differs from Finish on a few settings. `ToleranceMm` ±50% leaves the Intermediate fingerprint and hours unchanged (the grade band owns the field cells). `Optimization.MaxCleanupSweeps` at 0, 1, and 3 leaves Intermediate unchanged and moves Finish. `LineupMode` Join1m leaves Intermediate unchanged because the profile already stored 1 m and 0. `Optimization.ClusterModeLoadFraction` 0 throws on Intermediate: "The flow ribbon left work deferred beyond the exact material imbalance. cut=20.238 fill=0.000 expectedCut=8.703 expectedFill=0.000 passes=7". On Finish that same 0 changes the plan (168 hauls).

`Guidance.AllowLeaveField` false throws on both Area C profiles before a result returns. Finish: "Pass 88 fill or grade exit cannot reach the next cut lineup: Required endpoint heading correction (118.0/2.0 deg) exceeds the 30.0 deg operator limit." Intermediate: "Pass 68 fill exit cannot reach the grade lineup: Required endpoint heading correction (0.0/180.0 deg) exceeds the 30.0 deg operator limit." Shop 2 Finish keeps allow-leave false and its baseline still completes.

`Optimization.EnableMultiRouteExchange` true throws on both Area C profiles: "Optimized haul allocation failed ledger validation: DUPLICATE_CELL". The same throw happens when the gate is on and rounds are 1 or 3, and when the gate is on and the improvement is 0.5 m or 1.5 m.

## Shop 2 Finish, one value of the ten largest hour-movers
Ranked on Area C Finish only, so the replayed value is a change from a Finish baseline. `SkipHaulPlan` and `SkipGuidance` are excluded. The winning value is the one with the largest hour move, then residue. Shop 2 is one perturbed value each, plus the baseline.

The architect stopped the Shop 2 replays. They were not run.

## Area B Finish
Area B was the third field for settings that were inside 0.5 percent on both Area C profiles and whose readers say the value is used when the geometry or the gate hits it. That set is the guidance Dubins knobs, `Guidance.ArcSpeedMph`, `Guidance.GradeLaneSpeedMph`, `WaypointTurnThresholdDeg`, `EquipmentWidthFt`, the consolidation and pair-refinement settings, the multi-route-exchange parameters while the gate stays off, the cycle-chain switch and its parameters, `Optimization.ClusterModeAverageWindow`, `Optimization.LandPlaneMaxMoveMm`, and every road and pad scalar. 88 perturbations plus the baseline. The baseline fingerprint is the T09 value. Every perturbation kept that fingerprint, the haul count 86, and deterministic hours 6.077. No metric on those rows moved past 0.5 percent. Area B has no road and no pad, so the road and pad result is the same zero Area C produced.

## Evidence summary

### Dead settings
`PondingOptions.WhiteBoxToolsWorkDirectory` is the only public setting whose library hits are a copy and nothing else. The only line is `HaulBuilderEngine.CopyPonding`, `HaulBuilderEngine.cs:4646` (`Destination.WhiteBoxToolsWorkDirectory = Source.WhiteBoxToolsWorkDirectory`). Designer does set it (`HaulOptionsBuilder` and `HaulPondingSettings`). Pivot and ponding were not classified further. This is the unread one the amendment asks for.

`PondingOptions.WhiteBoxToolsPath` is read. `Ponding.CreateAnalyser` (`Ponding.cs:1168`) throws if the path is set and the executable is missing, then returns `new InProcessPondingAnalyser()` either way (`Ponding.cs:1179`). The path is checked. The analyser does not change with the path.

### No measurable effect
Fingerprint unchanged, every recorded metric within 0.5 percent, warning and cycle deltas zero, on every field where the setting was run. Area B is included for the settings that were run there.

Guidance details: `WaypointTurnThresholdDeg`, `Guidance.ShortJointRadii`, `Guidance.ConnectorTieFraction`, `Guidance.ConnectorTieRadii`, `Guidance.SteerHeadingDeg`, `Guidance.MaxCorrectingLines`, `Guidance.LeftoverRatio`, `Guidance.MergeRouteRadii`, `Guidance.EndFragmentSpanRadii`, `Guidance.EndFragmentGapRadii`, `Guidance.NearEmptyRadii`, `Guidance.NearEmptyBowlFraction`, `Guidance.ArcSpeedMph`, `Guidance.GradeLaneSpeedMph`.

`Guidance.ArcSpeedMph` is read. `TripGuidance` takes `ArcMph = Min(lane speed, ArcSpeedMph)` (`TripGuidance.cs:4319`). Default arc speed is 5 mph. Cut speed is 4 mph and fill speed is 5 mph, so a higher arc speed cannot exceed the lane speed. The −50% value is below the lane speed and still left hours within 0.5 percent on Area C and Area B. `Guidance.GradeLaneSpeedMph` is the grade-lane speed inside that same method. `GradeSpeedMph`, the production guidance clock, is a different setting and does move hours.

Advanced optimisation, quiet on these ribbon plans: `Optimization.EnableRouteConsolidation`, `RouteConsolidationGroupSize`, `RouteConsolidationMaximumCycles`, `PairRefinementRounds` (including 0), `MultiRouteExchangeRounds`, `MultiRouteExchangeGroupSize`, `MultiRouteExchangeMaximumGroups`, `MultiRouteExchangeMinimumImprovementM` (the gate stayed off), `EnableCycleChainOptimization` (turning it on was also quiet), `CycleChainRounds`, `CycleChainCandidatesPerRoute`, `CycleChainMinimumImprovementSeconds`, `ClusterModeAverageWindow`, `LandPlaneMaxMoveMm` (12.5 mm, 37.5 mm, and 0).

Roads and pads, quiet on Area C and Area B: `RoadNrcsMinRoadbedFt`, `RoadMinLanes`, `RoadHeightFt`, `RoadSideSlope`, `RoadCrossSlopePct`, `RoadMaxGradePct`, `PadDesignTurnRadiusFt`, `PadClearanceFt`, `PadExclusionRadiusFt`, `PadSlopeAwayPct`, `PadSideSlope`, `BladeShapingHoursPerFt`, `BladeShapingHoursPerPad`, `RoadMinTripLoadPct`, `RoadBladeMoveMaxFt`, `ReserveMaxDepthFt`. `EquipmentWidthFt` is in this quiet set too. It is the obstacle buffer (`HaulBuilderEngine.cs:1051`) and the pivot arm buffer. These fields have no obstacle exclusion that this width changes.

Reports and output, quiet: `PixelsPerCell`, `FlowArrowStrideCells`, `ZoneCount`, `RandomSeed`, `IncludeCutFillPairCsv`, `IncludeGuidanceCsv`, `AnimationStride`, `AnimationPixelsPerCell`, `AnimationMode`.

Diesel inputs that leave the dollar unchanged as well as the plan: `Diesel.MaxDrawbarHp`, `Diesel.SoilCondition`, `Diesel.RollingResistance`, `Diesel.SoilDensityLbPerBcy`, `Diesel.ReducedThrottleLoad`. The dollar change on Area C Finish and Intermediate is 0.00, not a rounded 0.5. See "read but the value does not change the outcome" below.

### Small effect
The small band is under 2 percent on deterministic hours, scheduled hours, and residue, on every perturbation and every field. These thirteen move the diesel dollar and leave hours, residue, and the fingerprint at the baseline:

| Setting | What the dollar did on Area C Finish |
|---|---|
| `Diesel.MaxFuelGalPerHour` | ±50% moves the dollar ±50% |
| `Diesel.PricePerGallon` | ±50% moves the dollar ±50% |
| `Diesel.EmptyRigWeightLb` | 40000 lb is −16.73%; 80000 lb is −5.21% |
| `Diesel.LoadFactorLoad`, `LoadFactorHaul`, `LoadFactorDump`, `LoadFactorGrade`, `LoadFactorReturn` | assigning 0.5 or 1.0 moves the dollar; hours stay |
| `Diesel.ReducedThrottleHaul`, `Dump`, `Grade`, `Return` | the flag moves the dollar; hours stay |
| `Diesel.IdleHours` | 0.5 h is +0.62% on Finish and +1.83% on Intermediate; 1 h is +1.24% and +3.65%. Hours and residue stay 0 |

`IdleHours` at 1 h is over 2 percent on the Intermediate dollar and under 2 percent on hours and residue, so it stays in this band. The price and the fuel rate are a large dollar effect with no plan effect.

### Interactions
Eleven paired cases. A pair is the only place two settings changed together.

| Pair | Area C Finish | Area C Intermediate |
|---|---|---|
| Exchange gate on, rounds 1 and rounds 3 | throws `DUPLICATE_CELL` | throws `DUPLICATE_CELL` |
| Exchange gate on, improvement 0.5 m and 1.5 m | throws `DUPLICATE_CELL` | throws `DUPLICATE_CELL` |
| Cycle-chain gate on, candidates 2 | fingerprint and hours unchanged | unchanged |
| Cycle-chain gate on, improvement 0.125 s and 0.375 s | unchanged | unchanged |
| Publish floor 0.25 and residue sweep on | 80 hauls, det −49.06%, residue +330.65%, fingerprint changed | unchanged (the preset already has both) |
| Load fraction 0 and reorder window 10 | 168 hauls, det +6.82%, residue +61.59%, same direction as fraction 0 alone | same imbalance throw as fraction 0 alone |
| `LineupMode` Join1m and entry 43 ft | 172 hauls, det −2.58%, residue −7.80%. Explicit entry wins; exit follows the mode (0) | 72 hauls, det +12.10%, residue +13.09% |
| Minimum-work switch off and length 10 ft | matches the switch-off row: 133 hauls, det −12.05%, residue −83.23% | 74 hauls, det +32.77%, residue −58.78% |

While `EnableMultiRouteExchange` is false, its four parameters are quiet. Turning the gate on throws, so those parameters were not observed changing a finished plan. While `EnableCycleChainOptimization` is false, its parameters are quiet, and turning the gate on is also quiet on these two fields. `ClusterModeLoadFraction` 0 on Finish matches the pair that also sets the reorder window to 10, which is the "fraction 0 keeps the ribbon, so the window is unread" case on this field. Consolidation and pair refinement stay quiet on these ribbon plans, including pair rounds 0.

`EnableMinimumWorkLength` false ignores `MinimumWorkLengthFt`. The pair matches the switch-off row on Finish.

### Duplicates and near-duplicates
Two different `MinTripLoadPct` properties. `HaulBuilderOptions.MinTripLoadPct` is the publish floor. Zero is off. The profile and `PublishFloor` read it (`HaulBuilderEngine.cs:175`, `SmallLoadRules.cs:471`, `PublishFloor.cs:54`). `HaulOptimizationOptions.MinTripLoadPct` is the top-up threshold, default 0.15 (`SmallLoadRules.DEFAULT_MIN_TRIP_LOAD_PCT`). The engine passes that one into the search at `HaulBuilderEngine.cs:392`. Designer sets the publish floor. It does not set `Optimization.MinTripLoadPct`. The scanner's `.MinTripLoadPct` hits mix the two; the lines above are the split.

`ToleranceMm` and `GradeToleranceMm`. Grade 0 means the field uses `ToleranceMm`. Above 0, field cells use the grade band and road cells still use `ToleranceMm` (`HaulBuilderOptions` summary on `GradeToleranceMm`; `GradeWork` binds the road tolerance). On Intermediate, `ToleranceMm` ±50% did not move the plan. On Finish, `ToleranceMm` −50% moved hours +17.19% and residue +41.76%.

`TurnSpeedMph` (default 4) and `Guidance.ArcSpeedMph` (default 5, `TripGuidance.TURN_SPEED_MPH`). Turn speed moves the plan and the hours. Arc speed did not, on these fields.

`GradeSpeedMph` (default 8) and `Guidance.GradeLaneSpeedMph` (default fill speed, 5). Grade speed moves hours about 4.61% and leaves the fingerprint. Grade-lane speed did not move these fields.

`LineupMode`, `EntryLineupFt`, `ExitStraightFt`, and the profile lengths. An explicit length wins. Join1m applies only when the mode was explicitly set and the lengths were not (`LineupLengths`). Intermediate writes the lengths and leaves the mode alone, so setting Join1m on Intermediate is a no-op. On Finish, Join1m is 194 hauls and 11.436 det h, the T09 Join1m row.

`EquipmentLengthFt` is the unset-lineup length and, through half of that length, the default minimum work length.

Road scalar defaults (`RoadHeightFt`, `RoadSideSlope`, and the rest) and the same names on a placed `RoadCentreline` or `WellPad`. The scalars were swept. The placed-object fields were not. Area C and Area B have neither a road nor a pad.

### Read, and the value does not change the outcome
`Diesel.MaxDrawbarHp` must be positive or the estimate is blocked (`DieselCost.cs:714`). Gallons for a phase are `MaxFuelGalPerHour * hours * fraction` (`DieselCost.cs:1299`). With the default load factors, horsepower cancels out of that product. Changing it ±50% from 176.35 moved the Area C dollar by 0.00. Horsepower is an input to the pull solve (`LoadFromPull`, `DieselCost.cs:1229`). That solve runs when `EmptyRigWeightLb` is set (`CanCalculate`, `DieselCost.cs:1014`). The weight-plus-horsepower combination was not measured.

`Diesel.SoilCondition`, `RollingResistance`, and `SoilDensityLbPerBcy` are resolved on every estimate (`DieselCost.cs:695`). They feed the same pull solve. With weight unset, Firm, Tilled, Soft, and ±50% of the 0.06 and 2700 stand-ins each moved the dollar by 0.00.

`Diesel.ReducedThrottleLoad` is read in `PricePhase`. Part throttle applies only when the flag is on and the load factor is below 0.70 (`DieselCost.cs:1292`, `THROTTLE_BACK_MAX_LOAD`). The default load factor is 1.00 (`X_LOAD`). The flag moved the dollar by 0.00. The haul, dump, grade, and return flags do move the dollar, because those default factors are below 0.70.

`Optimization.MaxFragmentsPerTrip` below 1 is described as "use default 8" and `ValidateOptimizationOptions` rejects a value below 1. The fallback is unreachable. `Optimization.ClusterModeAverageWindow` below 1 is described as keeping the flow ribbon and validation rejects it. Zero was not run for either.

`Optimization.LandPlaneMaxMoveMm` 0 means 25, and 12.5, 37.5, and 0 were all inside 0.5 percent on Area C Finish, Area C Intermediate, and Area B Finish.

### Not swept
Pivot and ponding, by the amendment. Image renders (`IncludeGuidancePng`, `IncludeCutFillPairPng`, `IncludeAnimationGif`, `IncludeAnimationFrames`, `RandomRouteImageCount`, `RouteGuidanceImageCount`, `RandomRouteTripletCount`, and the pivot animation flags) write pictures; the plan sweep left them alone. `AgdPath`, `EnableDebugTrace`, `DebugTracePath`, and `PredictedSurfaceAgdPath` are run inputs. The sweep forces the trace off and the predicted path empty so the measurement does not write those artefacts. `Roads`, `WellPads`, `ExcludePolygonSpecs`, and the per-object `RoadCentreline` and `WellPad` fields are the placed geometry. The group objects `Optimization`, `Guidance`, `Ponding`, and `Diesel` are the containers.

`EnableMinimumWorkLength` is read by its bare name inside `HaulBuilderOptions.ResolveMinimumWorkLengthFt` (`HaulBuilderOptions.cs:423`). The dot-scanner only saw the copy. The sweep did flip it, and the plan moved, so it is not dead.

### Draft grouping
Pivot and ponding stay in the groups they already have. They are not in this draft. `machine` marks the rig.

| Group | Settings |
|---|---|
| machine | Capacity, swell, cut/fill ratio, max depth, blade width, the five travel speeds, acceleration, deceleration, turn speed, grade speed, turning diameter, equipment length, equipment width, entry lineup, exit straight, arc speed, grade-lane speed, and every diesel input |
| field/design | `GridSizeFt`, `ToleranceMm` |
| plan goal | `PlanProfile`, `GradeToleranceMm`, publish-floor `MinTripLoadPct`, `ResidueSweep`, `MaxBladeUpTransitM`, `LineupMode`, `Guidance.AllowLeaveField`, `FieldEfficiency` |
| advanced optimisation | The `HaulOptimizationOptions` properties, including the top-up `MinTripLoadPct` |
| guidance details | `MinimumWorkLengthFt`, `EnableMinimumWorkLength`, `WaypointTurnThresholdDeg`, and the Dubins knobs on `GuidanceOptions` |
| reports/output | Pixels, flow-arrow stride, zone count, random seed, the CSV switches, animation stride, animation pixels, animation mode, and the image counts that were not swept |
| roads and pads | The road and pad scalars, blade-shaping hours, road min trip, road blade move, reserve depth, plus the placed `Roads` and `WellPads` |
| debug | `SkipHaulPlan`, `SkipGuidance`, `EnableDebugTrace`, `DebugTracePath` |

## Inventory
165 public properties on `HaulBuilderOptions`, `HaulOptimizationOptions`, `GuidanceOptions`, `DieselOptions`, `PondingOptions`, `RoadCentreline`, and `WellPad`. The appendix table is the scanner count. The file:line index is `output/profiles/T10/readers-compact.txt`, and the raw hits are `output/profiles/T10/readers.json`.

The scanner matches `.Name`. That misses a bare name in the declaring file, and it misses a Designer object-initializer left-hand side that has no dot. It also attaches every `.Name` hit to the property, so short names are noise: `WellPad.X` and `WellPad.Y` (about a thousand library hits each), `PondingOptions.Weight`, and any `MinTripLoadPct`. Designer hit counts in the appendix are that same scan. A Designer reference is recorded so Designer can be fixed later. It is not a reason to keep a setting.

Eight properties use a block setter, so the scanner did not list them. They were swept. Readers that change the plan:

| Setting | Type, default | Finish preset | Intermediate preset | Readers |
|---|---|---|---|---|
| `HaulBuilderOptions.GradeToleranceMm` | double, mm, 0 | 0 (off) | 25 mm | Plan: `SmallLoadRules.cs:468`, `ResidueSweep.cs:56`, `HaulBuilderEngine.cs:4274`. Reports: `EndSurfaceReport.cs:159`, `DebugTrace.cs:178`. Validation: `HaulBuilderEngine.cs:4784`. Profile: `PlanProfilePresets.cs:107` |
| `HaulBuilderOptions.MinTripLoadPct` | double, fraction of bowl, 0 | 0 (off) | 0.25 | Plan: `HaulBuilderEngine.cs:175`, `SmallLoadRules.cs:471`, `PublishFloor.cs:54`. Validation: `HaulBuilderEngine.cs:4788`. Profile: `PlanProfilePresets.cs` (the floor fill). Trace: `DebugTrace.cs:179` |
| `HaulBuilderOptions.ResidueSweep` | bool, false | false | true | Plan: `HaulBuilderEngine.cs:175`, `ResidueSweep.cs:43`, `PublishFloor.cs:71`. Profile: `PlanProfilePresets.cs:119` |
| `HaulBuilderOptions.MaxBladeUpTransitM` | double, m, 0 | 0 (unlimited) | 0 | Plan: `HaulBuilderEngine.cs:867`, `BladeUpCap.cs:39`, `SmallLoadRules.cs:473`, `LeftoverPacker.cs:797`. Profile: `PlanProfilePresets.cs:125` |
| `HaulBuilderOptions.LineupMode` | enum, Current | unset | unset (profile writes lengths, not the mode) | Plan: `LineupLengths.cs:190`. Validation: `HaulBuilderEngine.cs:4797` |
| `HaulBuilderOptions.EntryLineupFt` | double?, ft, null means equipment length | null | 1 m | Plan: `LineupLengths.cs:38`. Profile: `PlanProfilePresets.cs:135` |
| `HaulBuilderOptions.ExitStraightFt` | double?, ft, null means equipment length | null | 0 | Plan: `LineupLengths.cs:49`. Profile: `PlanProfilePresets.cs:142` |
| `GuidanceOptions.AllowLeaveField` | bool, false | settings file (true on Area B and Area C, false on Shop 2) | same, because the file already set it | Plan: `GuidancePlanner.cs:234`, `TripGuidance.cs:4472`, `HaulBuilderEngine.cs:63`. Profile: `PlanProfilePresets.cs:145` |

Designer sets the publish floor, residue sweep, grade band, blade-up, allow-leave, and the lineup lengths through `HaulOptionsBuilder` under Designer's own names where the names differ (`LoadingSpeedMph` is `CutSpeedMph`, `HaulSpeedMph` is `LoadedTravelSpeedMph`, `DumpingSpeedMph` is `FillSpeedMph`, `ReturnSpeedMph` is `UnloadedTravelSpeedMph`, `AccelTimeS` is `AccelerationTimeS`, `DecelTimeS` is `DecelerationTimeS`, `TurningCircleFt` is `MinimumTurningDiameterFt`, `TurnThresholdDeg` is `WaypointTurnThresholdDeg`). Designer does not set `PlanProfile`, `LineupMode`, `Optimization.MinTripLoadPct`, `MultiPassReachFt`, `BulkMaxDepthPerPassFt`, `MaxFragmentsPerTrip`, `MaxCleanupSweeps`, or `LandPlaneMaxMoveMm`. The four reference JSON files set only allow-leave, include-guidance CSV, max depth, tolerance, and the three diesel tractor inputs. `FieldSettings` can also apply grade, the publish floor, residue sweep, blade-up, lineup mode, the two lengths, and the plan profile. These reference files do not.

Every other pivot and ponding setting has a library read besides the copy. `EnablePivot` gates `BuildPivot` (`HaulBuilderEngine.cs:3266`). The other pivot properties are read in that build (`HaulBuilderEngine.cs` around 3275–3340) or in validation. Ponding `Optimize` and `Audit` gate the pass (`HaulBuilderEngine.cs:715`). The remaining ponding fields are read in `Ponding.cs` or in the ponding summary. `WhiteBoxToolsWorkDirectory` is the exception, above.

## Acceptance checks
- Inventory of every public setting, with readers, Designer, and settings files: PASS. 165 scanner rows plus the eight block-setter properties above. Reader lines are in `readers-compact.txt`, with the scanner limits stated in Inventory.
- One setting at a time on Area C Finish and Area C Intermediate: PASS. 224 Finish cases and 225 Intermediate cases, including the eleven interactions. Baselines match T09.
- Area B Finish for quiet settings whose readers say they should matter: PASS. 88 perturbations, all inside 0.5 percent, baseline fingerprint `5b499caa…`.
- Shop 2 Finish, one value of the top ten hour-movers: not run. The architect stopped the Shop 2 replays.
- Fingerprints stay at the T09 values: PASS for Shop 2 Finish, Area C Finish, and Area C Intermediate. The measurement code did not move them.
- No planning-code change: PASS. The only product edits are `ProfileReport` `sweep` and `SettingsSweep`.
- Designer was not edited: PASS.
- Pivot and ponding were not classified, grouped, or swept. Unread ones are listed: PASS. `WhiteBoxToolsWorkDirectory` is the unread setting.
- Fast-suite failures did not grow: PASS. The same four failures. The fifth appeared under CPU contention and passed alone.

## Anything outside the brief
The sweep harness, the reader scan, and the classifier scripts. They are measurement only. The planner was not edited.

## Questions / concerns for the architect
`WhiteBoxToolsWorkDirectory` is copied at `HaulBuilderEngine.cs:4646` and has no other library read. `WhiteBoxToolsPath` is checked at `Ponding.cs:1168` and the method then always returns `InProcessPondingAnalyser`. Should the work directory be wired to that analyser, or are both WhiteBox inputs unused for the result?

`MaxFragmentsPerTrip` below 1 and `ClusterModeAverageWindow` below 1 are described as aliases in comments, and `ValidateOptimizationOptions` rejects both. Which description should win?

There are two `MinTripLoadPct` settings, the publish floor and the 0.15 top-up. Designer sets the floor. Which one should a user see?

`ToleranceMm` does not move Intermediate field cells while the grade band is on. Road cells still use `ToleranceMm`. How should those two tolerances be presented?

`EnableMultiRouteExchange` true throws `DUPLICATE_CELL` on Area C Finish and Intermediate, including when its rounds or its improvement change with the gate on. The four parameters do nothing while the gate is off. What should happen to this switch?

`AllowLeaveField` false throws a lifecycle heading error on Area C Finish and Intermediate before a plan returns. Shop 2 Finish keeps it false and completes. Is that throw expected on these two fields?

Road and pad scalars did not move Area C or Area B. Neither field has a road or a pad. Cross-road was not in this sweep. Should a field that contains a road be measured before those settings are judged?

`MaxDrawbarHp`, soil, rolling resistance, and density moved the diesel dollar by 0.00 while rig weight was unset. Weight alone moved the dollar (40000 lb is −16.73% on Area C Finish). The weight-plus-horsepower combination was not measured. `ReducedThrottleLoad` moved the dollar by 0.00 because the default load factor is 1.00 and part throttle applies only below 0.70. Should the weight-plus-pull combination be measured?

The guidance Dubins knobs, arc speed, grade-lane speed, the waypoint threshold, equipment width, the land-plane band, consolidation, pair refinement, cycle-chain, and the cluster window stayed within 0.5 percent on Area C Finish, Area C Intermediate, and Area B Finish. The readers use those values when the geometry or the gate hits them. Is Area B enough of a third field?

`LandPlaneMaxMoveMm` at 12.5 mm, 37.5 mm, and 0 (the alias of 25) stayed within 0.5 percent on those three fields.

`ClusterModeLoadFraction` 0 throws the material-imbalance error on Intermediate and changes the Finish plan (168 hauls, det +6.82%, residue +61.59%).

`CutFillRatio` −50% on Area C Finish is residue +2524.01% (73 hauls, det −33.94%). That percent is the measured residue against a 20.130 BCY baseline.

The quiet list and the diesel dollar-only list are the evidence for a shorter public surface. Which of those, if any, should leave the public options? Designer still sets a large share of them. Designer compatibility is not a reason to keep one.

## Output locations
- `output/profiles/T10/area-c-finish/sweep.jsonl` — 224 cases, Area C Finish.
- `output/profiles/T10/area-c-intermediate/sweep.jsonl` — 225 cases, Area C Intermediate.
- `output/profiles/T10/area-b-finish/sweep.jsonl` — 89 cases, Area B Finish.
- `output/profiles/T10/shop2-finish/sweep.jsonl` — Shop 2 Finish baseline only. The ten replays were not run.
- `output/profiles/T10/readers-compact.txt` and `readers.json` — reader index.
- `output/profiles/T10/classify-with-b.txt` — quiet, small, and move classification.
- No debug trace and no predicted AGD were written. The sweep leaves both off so the measurement does not emit those artefacts. The T09 traces remain the trace record for these fingerprints.

## Processes
The Shop 2 sweep was stopped. No dotnet, testhost, or ProfileReport process from this task is still running.

## Commit
Branch `profiles`. Work commit `929a269`, message "Measure every haul setting and record which ones move the plan."

## Appendix — scanner inventory
Hit counts are the `.Name` scan. See Inventory for the limits, and `readers-compact.txt` for file:line. Measured is MOVE, QUIET, or SMALL from the Area C sweeps plus Area B. "out of scope" is pivot or ponding. "not swept" was not perturbed.

| Setting | Designer hits | Settings files | Library hits | Measured |
|---|---|---|---|---|
| `HaulBuilderOptions.AgdPath` | 0 | — | 7 | not swept |
| `HaulBuilderOptions.GridSizeFt` | 17 | — | 3 | MOVE |
| `HaulBuilderOptions.ToleranceMm` | 14 | area-b.json, area-c.json, cross-road.json, shop2.json | 17 | MOVE |
| `HaulBuilderOptions.PlanProfile` | 0 | — | 5 | MOVE |
| `HaulBuilderOptions.ScraperCapacityLcy` | 21 | — | 16 | MOVE |
| `HaulBuilderOptions.SwellFactor` | 10 | — | 22 | MOVE |
| `HaulBuilderOptions.CutFillRatio` | 11 | — | 3 | MOVE |
| `HaulBuilderOptions.MaxDepthMm` | 15 | area-b.json, area-c.json, cross-road.json, shop2.json | 35 | MOVE |
| `HaulBuilderOptions.BladeWidthMm` | 28 | — | 21 | MOVE |
| `HaulBuilderOptions.FieldEfficiency` | 9 | — | 27 | MOVE |
| `HaulBuilderOptions.CutSpeedMph` | 2 | — | 18 | MOVE |
| `HaulBuilderOptions.LoadedTravelSpeedMph` | 2 | — | 21 | MOVE |
| `HaulBuilderOptions.FillSpeedMph` | 2 | — | 18 | MOVE |
| `HaulBuilderOptions.UnloadedTravelSpeedMph` | 2 | — | 30 | MOVE |
| `HaulBuilderOptions.AccelerationTimeS` | 2 | — | 15 | MOVE |
| `HaulBuilderOptions.DecelerationTimeS` | 2 | — | 15 | MOVE |
| `HaulBuilderOptions.PixelsPerCell` | 1 | — | 9 | QUIET |
| `HaulBuilderOptions.FlowArrowStrideCells` | 2 | — | 5 | QUIET |
| `HaulBuilderOptions.ZoneCount` | 1 | — | 5 | QUIET |
| `HaulBuilderOptions.IncludeCutFillPairCsv` | 0 | — | 2 | QUIET |
| `HaulBuilderOptions.IncludeCutFillPairPng` | 0 | — | 2 | not swept |
| `HaulBuilderOptions.IncludeGuidancePng` | 0 | — | 3 | not swept |
| `HaulBuilderOptions.IncludeGuidanceCsv` | 1 | area-b.json, area-c.json, cross-road.json, shop2.json | 3 | QUIET |
| `HaulBuilderOptions.TurnSpeedMph` | 7 | — | 15 | MOVE |
| `HaulBuilderOptions.GradeSpeedMph` | 7 | — | 5 | MOVE |
| `HaulBuilderOptions.MinimumTurningDiameterFt` | 3 | — | 31 | MOVE |
| `HaulBuilderOptions.EquipmentLengthFt` | 18 | — | 9 | MOVE |
| `HaulBuilderOptions.MinimumWorkLengthFt` | 18 | — | 4 | MOVE |
| `HaulBuilderOptions.EnableMinimumWorkLength` | 16 | — | 1 | MOVE |
| `HaulBuilderOptions.WaypointTurnThresholdDeg` | 1 | — | 6 | QUIET |
| `HaulBuilderOptions.IncludeAnimationGif` | 0 | — | 3 | not swept |
| `HaulBuilderOptions.IncludeAnimationFrames` | 0 | — | 3 | not swept |
| `HaulBuilderOptions.AnimationStride` | 0 | — | 4 | QUIET |
| `HaulBuilderOptions.AnimationPixelsPerCell` | 0 | — | 4 | QUIET |
| `HaulBuilderOptions.AnimationMode` | 0 | — | 5 | QUIET |
| `HaulBuilderOptions.EnablePivot` | 1 | — | 3 | out of scope |
| `HaulBuilderOptions.PivotCenter` | 1 | — | 2 | out of scope |
| `HaulBuilderOptions.PivotWheelbaseFt` | 7 | — | 4 | out of scope |
| `HaulBuilderOptions.PivotClearanceFt` | 7 | — | 5 | out of scope |
| `HaulBuilderOptions.PivotMoveCost` | 7 | — | 5 | out of scope |
| `HaulBuilderOptions.PivotMode` | 0 | — | 6 | out of scope |
| `HaulBuilderOptions.PivotPixelsPerCell` | 0 | — | 5 | out of scope |
| `HaulBuilderOptions.IncludePivotAnimationGif` | 0 | — | 3 | out of scope |
| `HaulBuilderOptions.IncludePivotAnimationFrames` | 0 | — | 3 | out of scope |
| `HaulBuilderOptions.PivotAnimationStride` | 0 | — | 4 | out of scope |
| `HaulBuilderOptions.EquipmentWidthFt` | 12 | — | 5 | QUIET |
| `HaulBuilderOptions.Optimization` | 20 | — | 44 | not swept |
| `HaulBuilderOptions.Guidance` | 46 | — | 25 | not swept |
| `HaulBuilderOptions.Ponding` | 18 | — | 11 | not swept |
| `HaulBuilderOptions.Diesel` | 15 | area-b.json, area-c.json, cross-road.json, shop2.json | 4 | not swept |
| `HaulBuilderOptions.ExcludePolygonSpecs` | 0 | — | 3 | not swept |
| `HaulBuilderOptions.RoadNrcsMinRoadbedFt` | 1 | — | 5 | QUIET |
| `HaulBuilderOptions.RoadMinLanes` | 1 | — | 5 | QUIET |
| `HaulBuilderOptions.RoadHeightFt` | 1 | — | 5 | QUIET |
| `HaulBuilderOptions.RoadSideSlope` | 10 | — | 4 | QUIET |
| `HaulBuilderOptions.RoadCrossSlopePct` | 1 | — | 3 | QUIET |
| `HaulBuilderOptions.RoadMaxGradePct` | 1 | — | 3 | QUIET |
| `HaulBuilderOptions.PadDesignTurnRadiusFt` | 1 | — | 4 | QUIET |
| `HaulBuilderOptions.PadClearanceFt` | 2 | — | 3 | QUIET |
| `HaulBuilderOptions.PadExclusionRadiusFt` | 1 | — | 3 | QUIET |
| `HaulBuilderOptions.PadSlopeAwayPct` | 1 | — | 3 | QUIET |
| `HaulBuilderOptions.PadSideSlope` | 0 | — | 3 | QUIET |
| `HaulBuilderOptions.BladeShapingHoursPerFt` | 0 | — | 3 | QUIET |
| `HaulBuilderOptions.BladeShapingHoursPerPad` | 0 | — | 3 | QUIET |
| `HaulBuilderOptions.RoadMinTripLoadPct` | 0 | — | 4 | QUIET |
| `HaulBuilderOptions.RoadBladeMoveMaxFt` | 0 | — | 3 | QUIET |
| `HaulBuilderOptions.ReserveMaxDepthFt` | 0 | — | 3 | QUIET |
| `HaulBuilderOptions.Roads` | 34 | — | 11 | not swept |
| `HaulBuilderOptions.WellPads` | 6 | — | 12 | not swept |
| `HaulBuilderOptions.SkipHaulPlan` | 0 | — | 2 | MOVE |
| `HaulBuilderOptions.SkipGuidance` | 2 | — | 3 | MOVE |
| `HaulBuilderOptions.RandomRouteImageCount` | 0 | — | 5 | not swept |
| `HaulBuilderOptions.RouteGuidanceImageCount` | 0 | — | 5 | not swept |
| `HaulBuilderOptions.RandomRouteTripletCount` | 0 | — | 5 | not swept |
| `HaulBuilderOptions.RandomSeed` | 0 | — | 4 | QUIET |
| `HaulBuilderOptions.EnableDebugTrace` | 6 | — | 3 | not swept |
| `HaulBuilderOptions.DebugTracePath` | 13 | — | 8 | not swept |
| `HaulBuilderOptions.PredictedSurfaceAgdPath` | 0 | — | 3 | not swept |
| `HaulOptimizationOptions.EnableRouteConsolidation` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.RouteConsolidationGroupSize` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.RouteConsolidationMaximumCycles` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.PairRefinementRounds` | 7 | — | 6 | QUIET |
| `HaulOptimizationOptions.EnableMultiRouteExchange` | 7 | — | 3 | MOVE |
| `HaulOptimizationOptions.MultiRouteExchangeRounds` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.MultiRouteExchangeGroupSize` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.MultiRouteExchangeMaximumGroups` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.MultiRouteExchangeMinimumImprovementM` | 7 | — | 5 | QUIET |
| `HaulOptimizationOptions.EnableCycleChainOptimization` | 9 | — | 3 | QUIET |
| `HaulOptimizationOptions.CycleChainRounds` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.CycleChainCandidatesPerRoute` | 7 | — | 4 | QUIET |
| `HaulOptimizationOptions.CycleChainMinimumImprovementSeconds` | 7 | — | 5 | QUIET |
| `HaulOptimizationOptions.RouteReorderWindow` | 7 | — | 5 | MOVE |
| `HaulOptimizationOptions.EnableEarlyFullStripBanding` | 7 | — | 3 | MOVE |
| `HaulOptimizationOptions.OptimizeRouteOrderByDistance` | 7 | — | 7 | MOVE |
| `HaulOptimizationOptions.ClusterModeAverageWindow` | 9 | — | 4 | QUIET |
| `HaulOptimizationOptions.ClusterModeLoadFraction` | 7 | — | 6 | MOVE |
| `HaulOptimizationOptions.MinTripLoadPct` | 16 | — | 28 | MOVE |
| `HaulOptimizationOptions.MultiPassReachFt` | 0 | — | 12 | MOVE |
| `HaulOptimizationOptions.BulkMaxDepthPerPassFt` | 0 | — | 9 | MOVE |
| `HaulOptimizationOptions.MaxFragmentsPerTrip` | 0 | — | 8 | MOVE |
| `HaulOptimizationOptions.MaxCleanupSweeps` | 0 | — | 11 | MOVE |
| `HaulOptimizationOptions.LandPlaneMaxMoveMm` | 0 | — | 7 | QUIET |
| `GuidanceOptions.ShortJointRadii` | 8 | — | 5 | QUIET |
| `GuidanceOptions.ConnectorTieFraction` | 8 | — | 3 | QUIET |
| `GuidanceOptions.ConnectorTieRadii` | 8 | — | 3 | QUIET |
| `GuidanceOptions.SteerHeadingDeg` | 10 | — | 6 | QUIET |
| `GuidanceOptions.MaxCorrectingLines` | 8 | — | 5 | QUIET |
| `GuidanceOptions.LeftoverRatio` | 8 | — | 3 | QUIET |
| `GuidanceOptions.MergeRouteRadii` | 8 | — | 3 | QUIET |
| `GuidanceOptions.EndFragmentSpanRadii` | 8 | — | 6 | QUIET |
| `GuidanceOptions.EndFragmentGapRadii` | 8 | — | 5 | QUIET |
| `GuidanceOptions.NearEmptyRadii` | 8 | — | 3 | QUIET |
| `GuidanceOptions.NearEmptyBowlFraction` | 8 | — | 6 | QUIET |
| `GuidanceOptions.ArcSpeedMph` | 13 | — | 4 | QUIET |
| `GuidanceOptions.GradeLaneSpeedMph` | 8 | — | 3 | QUIET |
| `DieselOptions.MaxFuelGalPerHour` | 19 | area-b.json, area-c.json, cross-road.json, shop2.json | 13 | SMALL |
| `DieselOptions.MaxDrawbarHp` | 19 | area-b.json, area-c.json, cross-road.json, shop2.json | 11 | QUIET |
| `DieselOptions.PricePerGallon` | 19 | area-b.json, area-c.json, cross-road.json, shop2.json | 10 | SMALL |
| `DieselOptions.EmptyRigWeightLb` | 0 | — | 10 | SMALL |
| `DieselOptions.LoadFactorLoad` | 0 | — | 5 | SMALL |
| `DieselOptions.LoadFactorHaul` | 0 | — | 7 | SMALL |
| `DieselOptions.LoadFactorDump` | 0 | — | 5 | SMALL |
| `DieselOptions.LoadFactorGrade` | 0 | — | 5 | SMALL |
| `DieselOptions.LoadFactorReturn` | 0 | — | 8 | SMALL |
| `DieselOptions.SoilCondition` | 0 | — | 6 | QUIET |
| `DieselOptions.RollingResistance` | 0 | — | 5 | QUIET |
| `DieselOptions.SoilDensityLbPerBcy` | 0 | — | 9 | QUIET |
| `DieselOptions.ReducedThrottleLoad` | 0 | — | 4 | QUIET |
| `DieselOptions.ReducedThrottleHaul` | 0 | — | 4 | SMALL |
| `DieselOptions.ReducedThrottleDump` | 0 | — | 4 | SMALL |
| `DieselOptions.ReducedThrottleGrade` | 0 | — | 4 | SMALL |
| `DieselOptions.ReducedThrottleReturn` | 0 | — | 4 | SMALL |
| `DieselOptions.IdleHours` | 0 | — | 9 | SMALL |
| `PondingOptions.Optimize` | 9 | — | 18 | out of scope |
| `PondingOptions.ObjectiveMode` | 10 | — | 7 | out of scope |
| `PondingOptions.Audit` | 9 | — | 3 | out of scope |
| `PondingOptions.NoImplicitAudit` | 7 | — | 2 | out of scope |
| `PondingOptions.TargetSpillOutlets` | 7 | — | 2 | out of scope |
| `PondingOptions.SpillToleranceFt` | 7 | — | 5 | out of scope |
| `PondingOptions.Weight` | 7 | — | 10 | out of scope |
| `PondingOptions.CheckpointInterval` | 10 | — | 5 | out of scope |
| `PondingOptions.WhiteBoxToolsPath` | 8 | — | 3 | out of scope |
| `PondingOptions.WhiteBoxToolsWorkDirectory` | 8 | — | 1 | out of scope |
| `PondingOptions.WarnDepthFt` | 7 | — | 5 | out of scope |
| `PondingOptions.WarnVolumeBcy` | 7 | — | 5 | out of scope |
| `PondingOptions.DesignRainfallIn` | 7 | — | 6 | out of scope |
| `PondingOptions.FailOnWarn` | 7 | — | 2 | out of scope |
| `PondingOptions.IncludeMap` | 7 | — | 2 | out of scope |
| `PondingOptions.MapPixelsPerCell` | 7 | — | 4 | out of scope |
| `PondingOptions.OutletSpecs` | 9 | — | 2 | out of scope |
| `PondingOptions.OutletPolygonSpecs` | 7 | — | 2 | out of scope |
| `RoadCentreline.HeightFt` | 4 | — | 11 | not swept |
| `RoadCentreline.SideSlope` | 20 | — | 9 | not swept |
| `RoadCentreline.CrossSlopePct` | 2 | — | 4 | not swept |
| `RoadCentreline.MinRoadbedFt` | 3 | — | 7 | not swept |
| `RoadCentreline.MinLanes` | 3 | — | 5 | not swept |
| `RoadCentreline.MaxGradePct` | 2 | — | 6 | not swept |
| `WellPad.X` | 246 | — | 993 | not swept |
| `WellPad.Y` | 254 | — | 991 | not swept |
| `WellPad.HeightFt` | 4 | — | 11 | not swept |
| `WellPad.SlopeAwayPct` | 1 | — | 4 | not swept |
| `WellPad.SideSlope` | 20 | — | 9 | not swept |
| `WellPad.DesignTurnRadiusFt` | 4 | — | 4 | not swept |
| `WellPad.ClearanceFt` | 3 | — | 4 | not swept |
| `WellPad.ExclusionRadiusFt` | 1 | — | 4 | not swept |
