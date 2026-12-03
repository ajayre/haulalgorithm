# T06 — Blade-up cap while growing a bowl, and a short-lineup option

Read `PROFILES_PLAN.md`, then `tasks/T05-results.md` (accepted). This covers what the plan called
T06 and T07.

## 1. Blade-up cap (growth time only)
**Intent.** A bowl can be filled from several detached pieces of cut, with the blade raised while
driving between them. That's good — it fills bowls — but driving far between pieces wastes time.
The limit belongs at the moment a piece is being added to a growing bowl: don't add a piece if
reaching it would take the haul's total blade-up driving past the cap; leave it for another haul.

**Behaviour.** New option `MaxBladeUpTransitM`, default 0 = off (unlimited, today's behaviour).
When > 0, apply it only while growing a bowl. **Never split or re-cut a haul after it has been
built.** (Last time a post-build split turned ~500 full bowls into pairs of partial loads on Shop 2:
+500 trips, +~10 h. Don't bring `HaulSequenceSplitter`/the old `BladeUpHaulBudget` split back.)
Report driven blade-up per haul (max, total), and how many pieces were declined by the cap.

## 2. Short lineup option
**Intent.** Lineup and exit straights at each cut, dump and grade segment cost real time (about 32 h
on Shop 2 when they were equipment length). Blade control is vertical, so laterally the operator
doesn't need a long straight; the only requirement is drivability.

**Behaviour.** New option `LineupMode`: `Current` (default — today's behaviour exactly) or
`Join1m`: a 1 m straight where the gap has room, no exit straights after cut, fill or grade,
connectors stay tangent, and the drivability check (same limits as today) must still pass. The
T03 join repair still runs after the haul list is fixed.

## Runs
- All four fields, settings files, both options off → fingerprints equal `baseline.json`, hours
  unchanged from T05.
- Area C Intermediate-so-far (band 25, floor 25%, sweep on) + cap 30 m; + `Join1m`; + both. Show
  each step.
- Shop 2 with `Join1m` only (Finish otherwise): hours, diesel, drivability, roughness, fingerprint
  (should be unchanged — only paths change). This tells Andy whether the short lineup should also
  be used on Finish jobs.
- Shop 2 with cap 30 m only: does the haul list change? Hours?

## Acceptance
- Options off: four fingerprints unchanged; fast suite no worse than T05; Shop 2 gate passes.
- No haul is ever split after it is built (state how you checked).
- Area C step table (hauls, det. h, sched. h, diesel, mean load, hauls < 15%, residue, land plane,
  roughness, blade-up total/max, drivability, cycle violations).
- Shop 2 `Join1m` and cap-30 rows next to the Finish baseline.
- Target to aim at, not a gate: Area C ≤ 4.5 det. h with drivability 0 and cycle violations 0.

## Report
`tasks/T06-results.md` using the template. Commit on branch `profiles`.
