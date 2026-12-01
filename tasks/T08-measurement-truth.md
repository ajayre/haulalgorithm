# T08 — Make the blade-up cap and the curve report tell the truth

Read PROFILES_PLAN.md first. The two rules still hold: Finish must not move, and measure, don't assume.

## Why
Andy ran Area C in Designer on build c6c5371 (trace: tasks/T08-designer-trace.txt). Settings: Plan profile Finish with explicit overrides — grade tolerance 25.4 mm, min load 25%, residue sweep on, Max blade-up transit 29.87 m, Lineup Current, Allow leave field yes. Three numbers in that trace contradict each other or the settings:

1. **Blade-up cap.** The cap is 30 m, yet the trace says "Driven blade-up between cut pieces 5835.7 m, longest haul 478.3 m". The tail hauls (47–77) are 25–55% loads gathered from scattered pieces with long haul distances. The intent of the cap: within one haul, the tractor never drives more than the cap with the blade up between one cut piece and the next, measured along the path it actually drives (turns and lineups included), not as a straight-line gap.
2. **Curves.** The trace says "Curves tighter than the tractor: 308", minimum curve radius 1.77 m (the tractor's minimum is 45 ft diameter, ~6.86 m radius), yet "Drivability warnings: 0". Both cannot be right.
3. **Leave field.** With Allow leave field yes, the trace reports 0 leaving connectors and "Warnings if leaving were forbidden: not measured", while the previous run with leave field off had 90 manual assists that are now gone. The measurement appears blind to the Current lineup path.

## What to do
Debug first, then fix. For each of the three, find out which number is the truth before changing anything, and say so in the results with evidence (route numbers, coordinates, a few examples).

- **Blade-up:** establish what "longest haul 478.3 m" actually measures (single gap, sum per haul, includes turns?). Then make the cap enforce the intended meaning: driven blade-up distance between consecutive cut pieces of one haul. Pieces that would break the cap are declined during planning, the same way the cap already declines pieces — never by splitting finished hauls (lesson: splitting cost 519 splits and ~500 trips). Report both the longest single gap and total blade-up, with honest labels.
- **Curves:** find where the 308 tight curves are (which leg: lineup, cut, transit, fill, grade, exit; which routes). Decide whether they are real undrivable path or a measurement artifact (e.g. polyline discretisation, cusps at straight joins, zero-length segments). If real, the drivability check must count them, and the path builder should produce drivable curves at those points. If artifacts, fix the curvature measurement. Either way the two reports must agree afterwards, using the existing curvature limit (0.149/m with the 1.02 allowance) and the 8° join allowance.
- **Leave field:** make the leave-field measurement cover every connector the guidance drives, whatever the lineup mode.

## Test cases
- Reproduce Andy's Designer run: Area C with exactly the settings in the trace header. The Designer input AGD is gone; use the Area C source and note the known re-export difference.
- Area C Intermediate profile (T07 acceptance run).
- Shop 2, Area B, Area C, cross-road under Finish defaults (the T07 baselines).

## Do not regress on Shop 2 (and the other Finish baselines)
- Finish defaults have the cap off, so the haul lists must stay identical: same plan fingerprints (Shop 2 44540fe7e104bb76…, Area B 5b499caa…, Area C 31992f7c…, cross-road 9684d1c2…), same end surface and roughness.
- If fixing the curvature measurement or the path builder changes Shop 2's hours, diesel or warning counts, that is allowed only as a direct consequence of the truth being measured or of a previously undrivable curve being made drivable. Report every such delta with the cause. No unexplained change.
- Area C Intermediate's fingerprint (ef0a798e…) may change only because of the driven blade-up cap. Report hauls, deterministic and scheduled hours, diesel, residue, warnings and manual assists before and after.

## Housekeeping
- Close every test or dotnet process you start before reporting (no stray testhost locking HaulBuilder.dll). Confirm in the results that none are left.
- Run the test suite; the 10 pre-existing failures must not grow.
- Write tasks/T08-results.md in the RESULTS_TEMPLATE.md format and commit on the profiles branch.
