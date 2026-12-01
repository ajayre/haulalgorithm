# T08 architect decisions (these replace the "What to do" section of the brief)

The run was stopped part-way. Your measurement dump (output/profiles/T08/area-c-andy-before/measurement.txt) is good evidence and is kept. The fixes below are decided; implement these and nothing else. Your role is to measure, implement and report. If the evidence suggests a different fix, write it under "Questions / concerns for the architect" and do not implement it.

## Working tree
Your uncommitted edits from the stopped run are still in the tree. Keep only what implements decisions 1–3 below. Revert anything else, in particular any change to how GuidanceTiming counts tight curves. List what you kept and what you reverted in the results.

## Decision 1 — blade-up cap on driven distance, then a sweep
Evidence: every multi-piece gap drives 90–135 m even when the pieces are 5–40 m apart in a straight line (exit cut, turn round, line up).
- The cap limits the driven blade-up distance between consecutive cut pieces of one haul (exit cut + transit + lineup), checked while planning. A piece that would break it is declined, as now. Finished hauls are never split.
- The trace reports, with these labels: longest single driven gap, longest per-haul total, total driven blade-up, and pieces declined.
- Sweep the cap: off, 60, 100, 150, 200 m driven, on Area C Intermediate and on Andy's Designer settings (the trace header). For each: hauls, deterministic and scheduled hours, diesel, mean load, residue, longest single gap, total blade-up. Do not change the Intermediate preset value; I choose from the table.
- Finish default stays off: Finish fingerprints must not move.

## Decision 2 — drivability judged by curvature over a window
Evidence: route 43 has consecutive vertices 0.4 m apart each turning 9–12°, about (704037,4035968) to (704046,4035973): a continuous bend of ~2–2.5 m radius on a cut lane. The drivability check passes it because the 8° allowance is applied to each vertex separately.
- The 8° allowance applies only to an isolated join. Everywhere else, judge the path by total heading change over a sliding window of one tractor turning radius (22.5 ft, 6.86 m) against the 0.149/m limit with the 1.02 allowance.
- The curve report in the trace and the drivability check use this same rule and must give the same count.
- This decision is the measurement only. Do not change the path builder in T08. Report how many real tight bends exist on Area C (both settings) and Shop 2 Finish, per leg (lineup, cut, transit, fill, grade, exit), with the worst few locations. I will decide the path-builder fix from that.
- The Shop 2 haul list and hours must not change; only the warning count may change, and it must be explained.

## Decision 3 — leave field counts every driven connector
The leave-field measurement covers every connector the guidance drives, in any lineup mode. Andy's Area C run should show about 191 leaving connectors, ~5.3 km outside, up to ~15.6 m. Report per side.

## Unchanged from the brief
Test cases, the Shop 2 non-regression rules, housekeeping (close every process you start; 10 pre-existing failures must not grow), results file in the template format, commit on profiles.
