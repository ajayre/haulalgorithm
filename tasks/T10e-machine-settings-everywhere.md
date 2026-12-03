# T10e — Every machine quantity comes from the user's settings (architect decisions)

T10d showed the published clock already follows the user's speeds, but several scrap-trip pricers and geometry sites still use built-in values. Rule: when a run has options, every machine quantity comes from them. Built-in values remain only as fallbacks when no options exist (SmallLoadRules with no scope, GuidanceTiming's parameterless constructor) — leave those.

## Decisions
1. `ResidualPairing` (load/haul/empty/spread speeds and `T_TURN_S`), `ClusterHauling.cs:348-351`, and `StripLanes` cut and fill speeds read the user's values from the `SmallLoadRules` scope the engine already pushes. `T_TURN_S` is computed per run from the user's turning diameter and turn speed with the same formula as today.
2. The `StripLanes` 35 s per extra band becomes a machine-derived time that equals 35 s at the default machine: 35 s × (user turning diameter / 45 ft) × (default turn speed 4 mph / user turn speed). No other change to that rule.
3. `FlowRibbonSearch.DefaultClock` builds its clock from the `SmallLoadRules` scope when one is active (all production runs), so `HaulResidualEdgeCompleter` and the cleanup `Optimize` can no longer price at built-in speeds. Built-in values only when no scope exists.
4. `CoveragePlanner`'s ribbon fillet and `TransitPlanner`'s manual-assist cap use the user's `MinimumTurningDiameterFt` instead of 45 ft.
5. `TripGuidance.AddStraight` times the blade-up grade gap at the user's `FillSpeedMph` (the grade-lane speed since T10c).
No other changes.

## Acceptance
- With default settings every result is identical to T10c in every number: Shop 2 Finish (182.010 h, $7824.31), Shop 2 entry 1 m / exit 0 (158.986 h, $6936.83), Area C Finish `31992f7c…`, Area C Intermediate `6ef939fe…`, Area B `5b499caa…`. If anything differs at defaults, stop and report with evidence — do not fix.
- Re-run the T10d 75%-speed probe (four travel speeds and turn speed at 75%) on Area C Finish and Intermediate and report beside the T10d 75% runs: hauls, hours, diesel, residue, fingerprint, and confirm with the debug trace that every site above now uses the user's value.
- Also one run on Area C Finish with turning diameter 60 ft, to show the fillet/assist/T_TURN_S/strip-loop sites follow it.
- Unit tests: each site uses the scope value when a scope is active and the fallback when not.
- Fast suite failures must not grow beyond the current 4.
