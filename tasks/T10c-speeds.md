# T10c — Tie the two hidden speeds to the machine speeds (architect decision, Andy approved)

T10b made `ArcSpeedMph` and `GradeLaneSpeedMph` fixed 5 mph constants. Andy is concerned that hidden speeds ignore his machine settings. Decision:

1. The grade-lane speed is `FillSpeedMph` (the user's setting). Default 5 mph = today's constant, so no change is expected with defaults.
2. The arc speed is `TurnSpeedMph` (the user's setting). Every place that used the arc constant (including `TripGuidance` around the lane-speed min and the arc-piece seconds) reads `TurnSpeedMph`. Default 4 mph, so the arc default moves from 5 to 4 mph.
3. Delete the two constants. No other change. Update the catalogue descriptions of Fill speed and Turn speed to say what they now also control.

## Regression
Run Shop 2 Finish, Shop 2 entry 1 m / exit 0, Area C Finish, Area C Intermediate, Area B Finish. Report each beside T10b: fingerprint, hauls, det h, sched h, diesel, warnings, manual assists, residue, and the per-phase timing lines that moved.
- Expected: haul lists (fingerprints) unchanged, since this is timing only. If any fingerprint changes, stop and report why with evidence; do not fix it.
- Hours and diesel may change because arc speed goes 5 → 4 mph; report every delta and which phases it came from.
- Also prove decision 1 is neutral: with defaults, grade-lane timing is identical to T10b.
- Test: changing FillSpeedMph now changes grade-lane time, and changing TurnSpeedMph changes arc time (unit tests).
Fast suite failures must not grow beyond the current 4.
