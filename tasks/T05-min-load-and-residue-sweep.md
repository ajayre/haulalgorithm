# T05 — Minimum load and residue sweep (Intermediate tools), and per-run options

Read `PROFILES_PLAN.md`, then `tasks/T04-results.md` (accepted).

## 0. Housekeeping that affects determinism
The grade band value is held in static state (`SmallLoadRules.GradeToleranceM`). Two runs in one
process (Designer planning two fields, parallel tests) can leak it from one run into the next. Make
the band — and every option this task adds — per-run state that travels with the run. Same plans
must result; prove it by running Area C band 25 and Area C band 0 back-to-back in one process and
checking both fingerprints equal their standalone runs.

## 1. Minimum load (publish floor)
**Intent.** A scraper trip costs a full cycle regardless of how much it carries. On an Intermediate
job, trips carrying a sliver of a bowl are not worth driving; that soil is better left for a later
pass or the land plane. (On Area C at baseline, 102 hauls under 5% of the bowl carried 24 BCY and
took ~2.4 h — see the earlier Area C stats.)

**Behaviour.** New option `MinTripLoadPct`, default 0 = off (exactly today's behaviour, including
the existing top-up/leftover packing). When > 0, a haul whose load is below that share of the bowl
is not published; its cells stay on the grid. Keep this separate from the existing top-up rule —
turning the floor on must not change how top-up works.

## 2. Residue sweep
**Intent.** The floor leaves scraper-depth soil behind (beyond the band if the band is on, beyond
`Tolerance` if not). Much of it can still be collected efficiently if loads are built across many
of those leftover cells instead of one small patch at a time.

**Behaviour.** New option `ResidueSweep`, default off. When on, after the floor has removed small
hauls, build additional hauls from the leftover scraper-depth cells: each load may gather several
nearby leftover pieces (one bowl, one dump), and is only published if it meets the floor. Report
what it collected and what remains.

Commit `78b9db1` has related code (`MinimumLoadGate.cs`, `ResidueSweep.cs`). Reuse what helps. Do
**not** bring back anything that splits a finished haul afterwards — blade-up/transit limits are a
separate task (T06) and apply only while a bowl is being grown.

## 3. Area C bookkeeping (investigate, fix if it's bookkeeping)
With the band off, Area B has 1 and Area C has 16 hauls whose cut ≠ dumped ÷ shrink (1–35%).
With band 25 Area C has 0. Find out why. If it is accounting (soil booked to the wrong haul, a dump
that is split across hauls, rounding), fix it so the cycle check reads true without changing any
Finish fingerprint. If fixing it would change the Finish plans, don't — explain it.

## 4. Investigate (report only): cross-road with band 25
T04 showed cross-road going from 191 h to 301 h when the band is on, with almost the same volume
and leaving connectors rising from 868 to 1429. Find the cause and report it; don't fix yet.

## Runs
- All four fields, settings files, all new options off → fingerprints equal `baseline.json`.
- Area C with band 25 + floor 25% + sweep on (call this Intermediate-so-far). Also band 25 + floor
  25% without sweep, and band 25 alone (T04 row), so the effect of each step is visible.
- Shop 2 with floor 15% (band off), to see what the floor alone does to a Finish job: hauls, hours,
  residue left, roughness. Report only.

## Acceptance
- Options default off; four fingerprints unchanged; fast suite no worse than T04; Shop 2 gate passes.
- Back-to-back determinism check for item 0 passes.
- Area C step table: band only → + floor → + sweep (hauls, det. h, diesel, mean load, hauls < 15%,
  residue BCY/cells, land plane, roughness, drivability, cycle violations).
- Item 3 answer, and cycle violations on Area B/C band-off after any fix.
- Item 4 cause.

## Report
`tasks/T05-results.md` using the template. Commit on branch `profiles`.
