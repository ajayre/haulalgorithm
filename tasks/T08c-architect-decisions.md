# T08c architect decisions

T08 results reviewed. Decisions 2 and 3 are accepted: the window rule is right, the 9–12° kinks on route 43 net out under the limit, and the old 308-curve count was a short-chord artifact. Leave-field is now measured. Two things are not resolved.

## 1. The blade-up cap still does not cap what is driven
With a 29.87 m cap, all 51 published gaps are over 30 m and the longest is 205 m (route 63, straight 112 m, transit 179 m). Capped runs have a longer longest gap than cap-off runs. A cap that does not bound the thing it names is not acceptable.

Step A — measure, no code change: for every published gap on Andy's 29.87 m run and Intermediate at 30 m, classify it:
- inter-piece: between two cut pieces the planner chose separately;
- intra-piece: between two cut runs that whole_plan made from one planner piece (the piece's cells could not be cut in one run).
Also give priced hop vs driven hop for every inter-piece gap, and which leg makes the difference (exit, transit, lineup; transit longer than the straight line, and why).

Step B — implement:
- Inter-piece gaps: the planner prices the hop with the same exit straight, connector and lineup the lifecycle will build, so priced = driven (within 5%). One source of truth; no second estimator.
- Intra-piece gaps: when the cap is on, whole_plan treats a cut run whose driven blade-up hop from the previous cut run is over the cap the same way it already treats cut cells it cannot sequence: the run is omitted from that haul (cut_omitted), its cells stay on the grid, and the existing omission/balance handling applies. Hauls are not split and nothing is re-planned beyond what that existing path already does.
- Cap off (0) must skip both, so Finish fingerprints cannot move.

Acceptance: on every capped run, every published blade-up gap is no longer than the cap plus 5%, or is listed with its reason. Re-run the cap sweep (off, 30, 60, 100, 150, 200) on Andy's settings and Intermediate with the same table columns plus "gaps over cap", and add cut BCY and BCY per deterministic hour.

## 2. Shop 2 Finish moved by 64 m loaded / 0.010 h
Haul list identical, cap off, timing reverted, yet loaded guidance grew 64.3 m. Find the cause (which routes, which legs, which change). Do not fix it; report it. My guess to check first: the drivability change alters which joins get repaired or treated as manual assists (T07 routes 1449 and 2680 no longer warn).

## Unchanged
Finish fingerprints (Shop 2, Area B, Area C, cross-road) must match. Close every process. Pre-existing test failures must not grow. Do not change the Intermediate preset value.
