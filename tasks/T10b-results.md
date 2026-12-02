# T10b results

## Summary
Quiet, broken, and duplicate settings left the public options and became internal constants at today's defaults. `AllowLeaveField` is now a top-level option. `LineupMode` is gone; the two lengths remain. `MinimumWorkLengthFt` is null for half the equipment length, zero to turn the rule off, and a positive length for that length. The packing top-up is `Optimization.PackingMinLoadPct`. The publish floor stays `MinTripLoadPct`. The trace prints options from a catalogue, one row per remaining public setting. Pivot and ponding were not changed. Designer was not edited.

Every acceptance check passed. The five regression runs match T09 in every compared number.

## Build and tests
- Build: pass. `HaulBuilder.sln` and `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: 372 passed, 4 failed, 0 skipped, 376 total. Fast suite, `Category!=Slow`, from `bin/Release/net8.0`. Duration 4 m 6 s. T09 was 372 passed, 4 failed, 376 total.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.

## Removed settings
Each one is now a constant in `HaulSettingConstants`, read where the option used to be read. The value is the old default.

Guidance, quiet on Area C Finish, Area C Intermediate, and Area B Finish: `WaypointTurnThresholdDeg` 60, `ShortJointRadii` 4, `ConnectorTieFraction` 0.02, `ConnectorTieRadii` 0.5, `SteerHeadingDeg` 30, `MaxCorrectingLines` 3, `LeftoverRatio` 10, `MergeRouteRadii` 2, `EndFragmentSpanRadii` 1, `EndFragmentGapRadii` 4, `NearEmptyRadii` 0.5, `NearEmptyBowlFraction` 0.01, `ArcSpeedMph` 5, `GradeLaneSpeedMph` 5. `GuidanceOptions` is deleted. `AllowLeaveField` moved to `HaulBuilderOptions`, default false, and an Intermediate profile still fills it only when the caller did not assign it.

Advanced optimisation, quiet: route consolidation stays on (group 8, 50 cycles), pair refinement stays at 8 rounds, the cluster window stays at 3, and the land-plane move stays at 25 mm. Cycle-chain optimisation stays off. The `if` that called `HaulCycleChainOptimizer` was removed. The class remains. `PrecomputedGuidancePlan` stays null, which is the old off path.

Broken: `EnableMultiRouteExchange` and its four parameters are gone, and the feature stays off. The call was removed. `HaulMultiRouteExchangeOptimizer` remains and is not called. A null result is left in place so the later message checks still compile and stay quiet. Removing the class would have touched those checks for no change in the plan.

Report rendering: `PixelsPerCell` 50, `FlowArrowStrideCells` 2, `ZoneCount` 8, `AnimationStride` 10, `AnimationPixelsPerCell` 8, `RandomSeed` 1234. The Include switches and the image counts stay.

## Merged and renamed settings
- `LineupMode` is removed. `EntryLineupFt` and `ExitStraightFt` are the setting. Unset is the equipment length. Intermediate still writes 1 m and 0 without marking them explicit. Assigning a length, including null, still blocks that write.
- `EnableMinimumWorkLength` is removed. `MinimumWorkLengthFt` is `double?`. Null is half the equipment length, which is today's default with the switch on and the length at 0. Zero turns the rule off. A positive value is that length.
- `Optimization.MinTripLoadPct` is `Optimization.PackingMinLoadPct`, default 0.15. `HaulBuilderOptions.MinTripLoadPct` is still the publish floor.
- `MaxFragmentsPerTrip` no longer treats a value below 1 as 8. Validation already rejects a value below 1, and that check remains.

## Catalogue
`SettingCatalogue` has one row per remaining public setting on `HaulBuilderOptions`, `HaulOptimizationOptions`, `DieselOptions`, and `PondingOptions`. The three group objects are expanded, not listed. `SettingCatalogueTests.Catalogue_ListsEachPublicSettingOnce` requires the names to match, with no duplicate and no extra row. The trace Options section follows this order and prints a heading when the group changes. 118 rows.

| Name | Group | Rank | Units | Description |
|---|---|---|---|---|
| `PlanProfile` | Plan | Primary | — | Finish or Intermediate. |
| `GradeToleranceMm` | Plan | Primary | mm | Grade band. Zero uses the finish tolerance on field cells. |
| `MinTripLoadPct` | Plan | Primary | fraction of bowl | Publish floor. Zero publishes every haul. |
| `ResidueSweep` | Plan | Primary | — | Pack leftover cells that are still inside scraper depth. |
| `MaxBladeUpTransitM` | Plan | Primary | m | Longest blade-up hop. Zero is unlimited. |
| `AllowLeaveField` | Plan | Primary | — | Shorter path may leave the field. |
| `GridSizeFt` | Field | Primary | ft | Grid spacing. |
| `ToleranceMm` | Field | Primary | mm | Finish tolerance. Road cells always use this. |
| `AgdPath` | Field | Secondary | — | AGD surface for this job. |
| `ExcludePolygonSpecs` | Field | Secondary | — | Polygons the machine stays out of. |
| `ScraperCapacityLcy` | Machine | Secondary | LCY | Bowl capacity. |
| `SwellFactor` | Machine | Secondary | LCY/BCY | Swell. |
| `CutFillRatio` | Machine | Secondary | bank cut per bank fill | Cut to fill ratio. |
| `MaxDepthMm` | Machine | Secondary | mm | Deepest cut or fill in one pass. |
| `BladeWidthMm` | Machine | Secondary | mm | Blade width. |
| `CutSpeedMph` | Machine | Secondary | mph | Cut speed. |
| `LoadedTravelSpeedMph` | Machine | Secondary | mph | Loaded travel speed. |
| `FillSpeedMph` | Machine | Secondary | mph | Fill speed. |
| `UnloadedTravelSpeedMph` | Machine | Secondary | mph | Empty return speed. |
| `TurnSpeedMph` | Machine | Secondary | mph | Speed at maximum steering. |
| `GradeSpeedMph` | Machine | Secondary | mph | Grade-return speed. |
| `AccelerationTimeS` | Machine | Secondary | s | Time to reach travel speed. |
| `DecelerationTimeS` | Machine | Secondary | s | Time to stop from travel speed. |
| `MinimumTurningDiameterFt` | Machine | Secondary | ft | Minimum turning diameter. |
| `EquipmentLengthFt` | Machine | Secondary | ft | Tractor and scraper length. An unset lineup uses this. |
| `EquipmentWidthFt` | Machine | Secondary | ft | Width used to buffer obstacles. |
| `EntryLineupFt` | Machine | Secondary | ft | Straight before the blade drops. Empty uses the equipment length. |
| `ExitStraightFt` | Machine | Secondary | ft | Straight after the blade lifts. Empty uses the equipment length. |
| `FieldEfficiency` | Machine | Secondary | fraction | Scheduled hours are deterministic hours divided by this. |
| `Diesel.MaxFuelGalPerHour` | Diesel | Primary | gal/h | Fuel burned in an hour at full load. |
| `Diesel.PricePerGallon` | Diesel | Primary | $/gal | Diesel price. |
| `Diesel.MaxDrawbarHp` | Diesel | Secondary | hp | Drawbar horsepower. Required before a dollar figure is produced. |
| `Diesel.EmptyRigWeightLb` | Diesel | Secondary | lb | Empty rig weight. The pull model uses this. |
| `Diesel.SoilCondition` | Diesel | Secondary | — | Firm, tilled, or soft. The pull model uses this. |
| `Diesel.RollingResistance` | Diesel | Secondary | fraction of weight | Rolling resistance. Empty uses the soil. |
| `Diesel.SoilDensityLbPerBcy` | Diesel | Secondary | lb/BCY | Soil density. Empty uses 2700. |
| `Diesel.LoadFactorLoad` | Diesel | Secondary | fraction of full load | Load-phase load factor. Empty uses 1. |
| `Diesel.LoadFactorHaul` | Diesel | Secondary | fraction of full load | Haul-phase load factor. Empty uses the pull model or the default. |
| `Diesel.LoadFactorDump` | Diesel | Secondary | fraction of full load | Dump-phase load factor. |
| `Diesel.LoadFactorGrade` | Diesel | Secondary | fraction of full load | Grade-phase load factor. |
| `Diesel.LoadFactorReturn` | Diesel | Secondary | fraction of full load | Return-phase load factor. |
| `Diesel.ReducedThrottleLoad` | Diesel | Secondary | — | Part throttle while loading, when the load factor is below 0.70. |
| `Diesel.ReducedThrottleHaul` | Diesel | Secondary | — | Part throttle while hauling. |
| `Diesel.ReducedThrottleDump` | Diesel | Secondary | — | Part throttle while dumping. |
| `Diesel.ReducedThrottleGrade` | Diesel | Secondary | — | Part throttle while grading. |
| `Diesel.ReducedThrottleReturn` | Diesel | Secondary | — | Part throttle on the empty return. |
| `Diesel.IdleHours` | Diesel | Secondary | h | Hours of idle fuel added to the job. |
| `MinimumWorkLengthFt` | AdvancedOptimisation | Secondary | ft | Shortest blade-down run. Empty is half the equipment length. Zero keeps every run. |
| `Optimization.RouteReorderWindow` | AdvancedOptimisation | Secondary | routes | How far a route may move. Zero turns relocation off. |
| `Optimization.EnableEarlyFullStripBanding` | AdvancedOptimisation | Secondary | — | Drive one-strip loads before the field edge. |
| `Optimization.OptimizeRouteOrderByDistance` | AdvancedOptimisation | Secondary | — | Pick the next load by metres. Off uses seconds. |
| `Optimization.ClusterModeLoadFraction` | AdvancedOptimisation | Secondary | fraction of bowl | Load below which the search may leave the flow ribbon. Zero stays on the ribbon. |
| `Optimization.PackingMinLoadPct` | AdvancedOptimisation | Secondary | fraction of bowl | Load below which a short trip is topped up. This is not the publish floor. |
| `Optimization.MultiPassReachFt` | AdvancedOptimisation | Secondary | ft | How far a leftover fragment may sit and still join the trip. Zero is twice the turning diameter. |
| `Optimization.BulkMaxDepthPerPassFt` | AdvancedOptimisation | Secondary | ft | Deepest cut in one pass on a deep cell. Zero keeps the grid cap. |
| `Optimization.MaxFragmentsPerTrip` | AdvancedOptimisation | Secondary | fragments | Cut or fill fragments one packed trip may visit. |
| `Optimization.MaxCleanupSweeps` | AdvancedOptimisation | Secondary | sweeps | Leftover headings swept before finishing. Zero sends them all to finishing. |
| `RoadNrcsMinRoadbedFt` | RoadsAndPads | Secondary | ft | Minimum roadbed. |
| `RoadMinLanes` | RoadsAndPads | Secondary | lanes | Minimum blade-width lanes. |
| `RoadHeightFt` | RoadsAndPads | Secondary | ft | Shoulder height above the finished field. |
| `RoadSideSlope` | RoadsAndPads | Secondary | run:rise | Road side slope. |
| `RoadCrossSlopePct` | RoadsAndPads | Secondary | % | Road cross slope. |
| `RoadMaxGradePct` | RoadsAndPads | Secondary | % | Steepest road grade. |
| `PadDesignTurnRadiusFt` | RoadsAndPads | Secondary | ft | Pad turn radius. |
| `PadClearanceFt` | RoadsAndPads | Secondary | ft | Pad clearance. |
| `PadExclusionRadiusFt` | RoadsAndPads | Secondary | ft | Pad exclusion radius. |
| `PadSlopeAwayPct` | RoadsAndPads | Secondary | % | Pad slope away from the well. |
| `PadSideSlope` | RoadsAndPads | Secondary | run:rise | Pad side slope. |
| `BladeShapingHoursPerFt` | RoadsAndPads | Secondary | h/ft | Blade-shaping time along a road. |
| `BladeShapingHoursPerPad` | RoadsAndPads | Secondary | h | Blade-shaping time on a pad. |
| `RoadMinTripLoadPct` | RoadsAndPads | Secondary | fraction of bowl | Smallest load hauled while building a road. |
| `RoadBladeMoveMaxFt` | RoadsAndPads | Secondary | ft | Longest blade move along a road. |
| `ReserveMaxDepthFt` | RoadsAndPads | Secondary | ft | Soil depth kept back for the road. |
| `Roads` | RoadsAndPads | Secondary | — | Roads placed on this field. |
| `WellPads` | RoadsAndPads | Secondary | — | Well pads placed on this field. |
| `IncludeCutFillPairCsv` | OutputAndImages | Secondary | — | Write the cut and fill pair CSV. |
| `IncludeCutFillPairPng` | OutputAndImages | Secondary | — | Write the cut and fill pair image. |
| `IncludeGuidanceCsv` | OutputAndImages | Secondary | — | Write the guidance CSV. |
| `IncludeGuidancePng` | OutputAndImages | Secondary | — | Write the guidance image. |
| `IncludeAnimationGif` | OutputAndImages | Secondary | — | Write the leveling animation. |
| `IncludeAnimationFrames` | OutputAndImages | Secondary | — | Write the leveling animation frames. |
| `AnimationMode` | OutputAndImages | Secondary | — | Animation colours: cutfill or topology. |
| `SkipHaulPlan` | Debug | Secondary | — | Skip the haul plan. |
| `SkipGuidance` | Debug | Secondary | — | Skip exact guidance and use the time-model hours. |
| `EnableDebugTrace` | Debug | Secondary | — | Write the debug trace. |
| `DebugTracePath` | Debug | Secondary | — | Trace file. |
| `PredictedSurfaceAgdPath` | Debug | Secondary | — | AGD file for the predicted surface. |
| `RandomRouteImageCount` | Debug | Secondary | images | How many random route images to write. |
| `RouteGuidanceImageCount` | Debug | Secondary | images | How many route guidance images to write. |
| `RandomRouteTripletCount` | Debug | Secondary | images | How many random route triplets to write. |
| `EnablePivot` | Pivot | Secondary | — | Schedule around a center pivot. |
| `PivotCenter` | Pivot | Secondary | lat,lon | Pivot center. Empty finds it on the field. |
| `PivotWheelbaseFt` | Pivot | Secondary | ft | Pivot arm wheelbase. |
| `PivotClearanceFt` | Pivot | Secondary | ft | Extra clearance each side of the pivot arm. |
| `PivotMoveCost` | Pivot | Secondary | — | Cost of moving the pivot after guidance conflicts are resolved. |
| `PivotMode` | Pivot | Secondary | — | Pivot image colours: cutfill or topology. |
| `PivotPixelsPerCell` | Pivot | Secondary | pixels | Pivot image pixels per cell. |
| `IncludePivotAnimationGif` | Pivot | Secondary | — | Write the pivot animation. |
| `IncludePivotAnimationFrames` | Pivot | Secondary | — | Write the pivot animation frames. |
| `PivotAnimationStride` | Pivot | Secondary | passes | Passes between pivot animation frames. |
| `Ponding.Optimize` | Ponding | Secondary | — | Sequence passes to reduce ponding. |
| `Ponding.ObjectiveMode` | Ponding | Secondary | — | Ponding objective. |
| `Ponding.Audit` | Ponding | Secondary | — | Audit ponding on the finished sequence. |
| `Ponding.NoImplicitAudit` | Ponding | Secondary | — | Do not audit unless Audit is on. |
| `Ponding.TargetSpillOutlets` | Ponding | Secondary | — | Aim standing water at the spill outlets. |
| `Ponding.SpillToleranceFt` | Ponding | Secondary | ft | How close a spill may sit to the outlet. |
| `Ponding.Weight` | Ponding | Secondary | — | Weight of the ponding objective. |
| `Ponding.CheckpointInterval` | Ponding | Secondary | passes | Passes between ponding checkpoints. |
| `Ponding.WhiteBoxToolsPath` | Ponding | Secondary | — | Whitebox Tools executable. The in-process analyser is used. |
| `Ponding.WhiteBoxToolsWorkDirectory` | Ponding | Secondary | — | Work folder recorded for Whitebox Tools. |
| `Ponding.WarnDepthFt` | Ponding | Secondary | ft | Pond depth that raises a warning. |
| `Ponding.WarnVolumeBcy` | Ponding | Secondary | BCY | Pond volume that raises a warning. |
| `Ponding.DesignRainfallIn` | Ponding | Secondary | in | Design rainfall. |
| `Ponding.FailOnWarn` | Ponding | Secondary | — | Fail the run when a ponding warning fires. |
| `Ponding.IncludeMap` | Ponding | Secondary | — | Write the ponding map. |
| `Ponding.MapPixelsPerCell` | Ponding | Secondary | pixels | Ponding map pixels per cell. |
| `Ponding.OutletSpecs` | Ponding | Secondary | — | Spill outlets. |
| `Ponding.OutletPolygonSpecs` | Ponding | Secondary | — | Spill outlet polygons. |

## Regression
Compared with the T09 `summary.json` for the same field. The comparison skips the run name, build commit, output directory, wall-clock time, the settings-file note, and the lineup label. Entry feet, exit feet, hours, diesel, volumes, residue, land plane, roughness, warnings, and the fingerprint are in the compared set. The lineup label now describes the two lengths because the mode enum is gone. Finish with both lengths unset reads `entry 43 ft, exit 43 ft`. The stored lengths are still 43 ft and 43 ft.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Warnings | Manual assists | Fingerprint | Matches T09? |
|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 8 | 653 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` | yes, every compared number |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 0 | 220 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` | yes, every compared number |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 0 | — | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` | yes, every compared number |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 0 | — | `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` | yes, every compared number |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 0 | — | `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` | yes, every compared number |

Shop 2 Finish deterministic hours are 182.00968464817942 in the summary, the same raw value as T09. The entry 1 m row is 158.98647418805032 h and $6936.826649069335, the same raw values as T09. Manual assists are the trace line. Area C and Area B manual assists were not a T09 acceptance figure for these rows; the summaries match including cycle violations (Area C Finish 8, Intermediate 0, Area B 0).

## Designer references broken
Designer was not edited. These lines name a setting that is no longer a public library option. `HaulBuilderOptions.MinTripLoadPct`, the publish floor, is still there, and Designer lines that set that floor are not in this list. Ponding `MapPixelsPerCell` is still there and is not in this list. 322 lines.

- `Application/AgGradeDesigner/ViewModels/EquipmentSettingsEditor.cs`: 82, 105, 344, 369
- `Application/AgGradeDesigner/ViewModels/HaulDialogViewModel.cs`: 215, 275, 279, 283, 287, 291, 295, 299, 303, 307, 311, 315, 327, 331, 335, 339, 343, 347, 351, 355, 359, 363, 367, 371, 375, 379, 395, 498, 645, 671, 672, 673, 674, 675, 676, 677, 678, 679, 680, 681, 683, 685, 686, 688, 689, 690, 691, 692, 693, 694, 695, 696, 697, 698, 699, 700, 704, 756, 777, 778, 779, 780, 781, 782, 783, 784, 785, 786, 787, 788, 789, 790, 792, 793, 794, 795, 796, 797, 798, 799, 800, 801, 802, 803, 804, 808
- `Application/AgGradeDesigner.Core/Haul/HaulData.cs`: 246
- `Application/AgGradeDesigner.Core/Haul/HaulFlowFieldResolver.cs`: 100
- `Application/AgGradeDesigner.Core/Haul/HaulGuidanceSettings.cs`: 5, 10, 13, 16, 19, 22, 25, 28, 31, 34, 37, 40, 43, 46, 49, 56, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107
- `Application/AgGradeDesigner.Core/Haul/HaulOptimizationSettings.cs`: 17, 20, 23, 29, 32, 35, 38, 41, 44, 47, 50, 53, 56, 77, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 108, 122, 123, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 138
- `Application/AgGradeDesigner.Core/Haul/HaulOptionsBuilder.cs`: 65, 69, 74, 80, 81, 82, 273, 277, 278, 279, 280, 281, 282, 283, 284, 285, 286, 287, 288, 289, 290, 304, 305, 306, 307, 308, 309, 310, 311, 312, 313, 314, 315, 316, 320
- `Application/AgGradeDesigner.Core/Haul/HaulSettings.cs`: 58, 63, 68, 69, 124, 190, 240, 288, 311
- `Application/AgGradeDesigner.Core/Persistence/AgDesignSerializer.cs`: 399, 441, 442, 443, 444, 445, 446, 447, 448, 449, 450, 451, 452, 453, 454, 468, 469, 470, 471, 472, 473, 474, 475, 476, 477, 478, 479, 480, 484, 647, 693, 694, 695, 696, 697, 698, 699, 700, 701, 702, 703, 704, 705, 706, 724, 725, 726, 727, 728, 729, 730, 731, 732, 733, 734, 735, 736, 740
- `Application/AgGradeDesigner.Core.Tests/Haul/HaulIntegrationTests.cs`: 39, 42, 43, 44, 57, 59, 60, 61, 106, 107, 108, 367, 369, 370, 381, 383, 384, 604, 606, 607, 611, 612, 613, 614, 615, 616, 617, 618, 619, 620, 621, 622, 623, 624, 645, 648, 649, 650, 664, 666, 667, 668

`HaulOptionsBuilder.ApplyGuidance` takes `HaulBuilder.GuidanceOptions`, which no longer exists, and copies the Dubins fields. `ApplyOptimization` still assigns the consolidation, exchange, cycle-chain, and cluster-window properties. The object initializer assigns `WaypointTurnThresholdDeg`, `EnableMinimumWorkLength`, `ZoneCount`, `PixelsPerCell`, `FlowArrowStrideCells`, and `RandomSeed`. `HaulData` and `HaulFlowFieldResolver` read `Options.FlowArrowStrideCells`.

## Tests changed
Deleted:
- `TripGuidanceTests.NearEmptyLane_StaysWhenTheRuleIsOff`. The near-empty radii are a constant and cannot be turned off.

Rewritten:
- `HaulBuilderApiTests.GuidanceOptionsMatchTheMeasuredRules` is `FixedGuidanceRulesMatchTheMeasuredDefaults`. The expected property lists drop the removed names, add `AllowLeaveField`, and use `PackingMinLoadPct`.
- `PlanProfileTests` checks `AllowLeaveField` on the options. Finish leaves both lengths unset. Intermediate still writes 1 m and 0.
- `LineupLengthTests` sets the two lengths instead of `LineupMode`. Assigning null still blocks the Intermediate write, so the equipment length stays.
- `BladeUpAndLineupTests` and `Join1mShortExitTests` set the two lengths. The leave-field ambient is `LeaveField.Push`.
- `MinimumWorkLengthTests` treats an unset length as half the equipment length and zero as off.
- `HaulCycleOptimizerTests` asserts the fixed consolidation, pair-round, and window constants.
- `DepthEntryTests` no longer rounds `LandPlaneMaxMoveMm`. Depth and tolerance rounding are unchanged.
- `DebugTraceTests` looks for `Packing min load: 15%`.
- `ConnectorPlannerTests` and `TripGuidanceTests` pass the leave-field bool. Course builds that used to pass `GuidanceOptions` pass that bool.
- Fast and slow tests that assigned consolidation, pair rounds, cycle-chain, or the cluster window no longer assign them. A window that was read from the option now reads the constant 3. Slow Shop 2 drawings that forced a window of 20 now use 3. They are not in the fast suite.

Added:
- `SettingCatalogueTests.Catalogue_ListsEachPublicSettingOnce`.

## Acceptance checks
- Quiet guidance, quiet optimiser, and report-rendering settings are internal constants at today's defaults: PASS. The five regression fingerprints match T09.
- `AllowLeaveField` is top level and `GuidanceOptions` is deleted: PASS. Intermediate still turns it on only when the caller did not set it. `PlanProfileTests.Clone_KeepsExplicitMarks_AndDoesNotApplyToTheCaller` passed.
- Multi-route exchange stays off and its switch is gone: PASS. The optimizer class remains and is not called.
- `LineupMode` is gone. The two lengths remain: PASS. Shop 2 entry 1 m / exit 0 matches the T09 row in every compared number, including 0 warnings and 220 manual assists.
- `MinimumWorkLengthFt` null is half the equipment length, 0 is off, a positive value is that length: PASS. `LineupLengthTests.MinimumWorkLength_StaysHalfTheEquipmentLength` and the two resolve tests passed. Defaults still produce the T09 plans.
- Packing top-up is `PackingMinLoadPct`. The publish floor name is unchanged: PASS.
- The below-1 fallback on `MaxFragmentsPerTrip` is gone. Validation still rejects a value below 1: PASS.
- Catalogue lists every remaining public setting once, and the trace Options section is grouped: PASS. `SettingCatalogueTests` passed. Group headings are Plan, Field, Machine, Diesel, Advanced optimisation, Roads and pads, Output and images, Debug, Pivot, Ponding.
- Regression identical to T09: PASS. Table above.
- Fast-suite failures did not grow: PASS. Same four failures. 372 passed, 4 failed, 376 total.
- Designer was not edited. Broken references are listed: PASS.

## Anything outside the brief
`ProfileReport` still accepts `--lineup-mode Join1m` and a settings-file `lineupMode` of `Join1m` or `Current`. `Join1m` stores the 1 m entry and a zero exit, and an explicit length written after that replaces it. `Current` stores nothing. The public enum is gone. The reference JSON files do not set `lineupMode`.

The ignored-at-HEAD sentence in `settings/area-c.json`, `settings/area-b.json`, `settings/shop2.json`, and `settings/cross-road.json` now says `Optimization.PackingMinLoadPct`. It does not change the options the file applies.

The sweep catalog no longer offers the removed settings, and its minimum-length case treats null as half the equipment length and zero as off.

## Questions / concerns for the architect
Slow tests that used to turn consolidation off, set pair rounds to 0, or set the cluster window to 20 now run with the constants: consolidation on, 8 pair rounds, window 3. They are outside the fast suite and were not re-run.

`HaulMultiRouteExchangeOptimizer` and `HaulCycleChainOptimizer` are still in the library and are not called. Say if either class should be deleted.

## Output locations
- `output/profiles/T10b/shop2-finish/`
- `output/profiles/T10b/shop2-entry1m-exit0/`
- `output/profiles/T10b/area-c-finish/`
- `output/profiles/T10b/area-c-intermediate/`
- `output/profiles/T10b/area-b-finish/`

Each directory has `summary.json`, `stats.txt`, `trace.txt`, and `predicted.agd`.

## Commit
Branch `profiles`. Work commit `ee813e4`, message "Turn quiet and broken haul settings into internal constants."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.

