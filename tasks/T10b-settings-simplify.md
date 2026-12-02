# T10b — Simplify the haul settings (architect decisions)

Read PROFILES_PLAN.md (Roles) and tasks/T10-results.md. Implement exactly these decisions. Designer compatibility is not a constraint (Andy); do not edit Designer, but list every Designer reference you break in the results so Designer can be fixed later. Pivot and Ponding are untouched.

Principle: a setting leaves the public options when T10 showed no measurable effect on any field, when it is broken, or when it duplicates another. A removed setting becomes an internal constant at its current default, so behaviour does not change.

## 1. Remove (become internal constants at today's default)
Guidance details (quiet on Area C Finish, Area C Intermediate and Area B):
`WaypointTurnThresholdDeg`, `Guidance.ShortJointRadii`, `ConnectorTieFraction`, `ConnectorTieRadii`, `SteerHeadingDeg`, `MaxCorrectingLines`, `LeftoverRatio`, `MergeRouteRadii`, `EndFragmentSpanRadii`, `EndFragmentGapRadii`, `NearEmptyRadii`, `NearEmptyBowlFraction`, `ArcSpeedMph`, `GradeLaneSpeedMph`.
Then move `Guidance.AllowLeaveField` to the top level and delete `GuidanceOptions`.

Advanced optimisation (quiet):
`EnableRouteConsolidation`, `RouteConsolidationGroupSize`, `RouteConsolidationMaximumCycles`, `PairRefinementRounds`, `EnableCycleChainOptimization`, `CycleChainRounds`, `CycleChainCandidatesPerRoute`, `CycleChainMinimumImprovementSeconds`, `ClusterModeAverageWindow`, `LandPlaneMaxMoveMm`.

Broken (turning it on throws DUPLICATE_CELL on both Area C profiles): `EnableMultiRouteExchange` and its four parameters. Remove the switch and parameters; the feature stays off. Leave the exchange code in place but unreachable only if removing it is risky; say which you did.

Report rendering tuning (output only, quiet): `PixelsPerCell`, `FlowArrowStrideCells`, `ZoneCount`, `AnimationStride`, `AnimationPixelsPerCell`, `RandomSeed`. Keep the Include*/image-count switches.

## 2. Merge duplicates
- Remove `LineupMode` (the two lengths replace it; kept only for compatibility in T09). The Intermediate preset already uses the lengths.
- Merge `EnableMinimumWorkLength` into `MinimumWorkLengthFt`: null = half the equipment length (today's default), 0 = off, a positive value = that length. Defaults must give today's behaviour.
- Rename `Optimization.MinTripLoadPct` (the packing top-up threshold, default 0.15) to `Optimization.PackingMinLoadPct`, so it is not confused with the publish floor `MinTripLoadPct`.
- Remove the unreachable "below 1 means default 8" text/fallback on `MaxFragmentsPerTrip` (validation already rejects it).

## 3. Keep, unchanged in behaviour
Everything else, including the Diesel group (as its own group like Pivot and Ponding), roads and pads (not testable on these fields), `ToleranceMm` and `GradeToleranceMm` (different jobs), the remaining optimisation settings, and the debug/run switches.

## 4. Groups and primary/secondary — as metadata, not by moving properties
Add a settings catalogue in the library (one entry per public setting: name, group, primary or secondary, units, one-line description) that Designer can later use to build its dialog, and print the trace's Options section grouped in this order:

Primary (changed per job):
- Plan: `PlanProfile`, `GradeToleranceMm`, `MinTripLoadPct` (publish floor), `ResidueSweep`, `MaxBladeUpTransitM`, `AllowLeaveField`
- Field: `GridSizeFt`, `ToleranceMm`
Secondary:
- Machine (set once per rig): capacity, swell, cut/fill ratio, max depth, blade width, cut/loaded/fill/unloaded/turn/grade speeds, acceleration, deceleration, turning diameter, equipment length, equipment width, entry lineup, exit straight, field efficiency
- Diesel: fuel rate and price primary within the group; the pull model (rig weight, drawbar hp, soil, rolling resistance, density, load factors, reduced-throttle flags, idle hours) secondary
- Advanced optimisation: the remaining `Optimization` settings plus `MinimumWorkLengthFt`
- Roads and pads
- Output and images
- Debug and run switches (`SkipHaulPlan`, `SkipGuidance`, trace, predicted surface path, random route images)
- Pivot, Ponding (unchanged)
Every remaining public setting must appear in the catalogue exactly once; add a unit test that enforces it.

## 5. Regression (must be identical in every number to T09)
- Shop 2 Finish `44540fe7…` (182.010 h, $7824.31, 8 warnings, 653 manual assists).
- Shop 2 Finish with entry 1 m / exit 0 (158.986 h, $6936.83, 0 warnings) — replaces the old Join1m row.
- Area C Finish `31992f7c…`, Area C Intermediate `6ef939fe…` (3.753 h), Area B Finish `5b499caa…`.
Fast test suite: failures must not grow beyond the current 4 (tests of removed settings are deleted or rewritten; list them).

## Results
tasks/T10b-results.md in the template format: removed settings, merged/renamed settings, the catalogue table, regression table, Designer references broken (file:line), tests changed. Commit on profiles. Close every process you start.
