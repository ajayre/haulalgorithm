# T03 — Finish profile: drivable routes on The Shop 2, and a per-haul cycle check

Read `PROFILES_PLAN.md`, then `tasks/T02-results.md` (accepted).

## Why
The Finish baseline (ebc0aa0 algorithm, Andy's settings) gives The Shop 2 631 drivability
warnings and the cross-road field 652. Designer doesn't throw on them, so they go unnoticed, but
they are places where guidance asks the tractor for something it can't do. Ten fast-suite tests
fail for the same reason (heading jumps where the transit meets the cut lineup), plus the lineup
and cache-release tests. The Finish profile isn't trustworthy for the field until these are gone.

## What to change (algorithm level)
1. **Understand the 631 first.** Group the warnings by kind (heading jump at a join, curvature
   in a lineup/connector/transit/turnaround, which phase, which stage), with counts and a couple of
   representative haul numbers each. Put that table in the results before fixing anything.
2. **Make guidance drivable without changing the haul list.** The fix belongs in how guidance
   joins segments (transit → lineup → cut → … → dump → grade → turnaround → next transit), not in
   which cells a haul cuts or fills. Same limits as today: 45 ft minimum turning diameter, the 8°
   join allowance, the 30° operator heading limit, 1.02 curvature allowance. Do not loosen any limit.
   Approaches that worked before on this code base (for reference, not prescription): when a
   connector can't make the turn inside the field, it arrives on the lineup heading instead of
   meeting it at an angle; a rejected polyline is re-opened onto a chord about one turning radius
   long; work ends stay where they are so the connector stays tangent. Keep lineup lengths as the
   Finish profile has them today — a shorter-lineup option comes later (T07).
3. **Cycle check, both profiles.** For every published haul: exactly one load → haul → dump →
   return cycle; cut volume equals dumped volume ÷ shrink within 0.5%; no haul with cut and no dump
   (including the last haul — Area C showed this at 69160a4). Report violations in stats; fail the
   run in tests.

## Must not change
The Shop 2 haul-list fingerprint with Andy's settings (`baseline.json`). The same for Area B,
Area C and cross-road. Hours and diesel may change because paths change — report them.
If a warning can't be removed without changing a haul's cells, stop on that one, leave it, and
list it with the reason.

## Acceptance
- Warning breakdown table (before), and the same table after.
- Shop 2 and cross-road: 0 drivability warnings, or every remaining one listed with its reason.
- All four fingerprints unchanged.
- Fast suite: the drivability-throw failures from T02 now pass; list anything still failing.
- Cycle check runs on all four fields: 0 violations, or each listed.
- Hours/diesel before vs after for all four fields.

## Report
`tasks/T03-results.md` using the template. Commit on branch `profiles`.
