# T09 — Lineup lengths replace the lineup mode

Read PROFILES_PLAN.md first, including the Roles section: the architect decides, you implement exactly this, and report anything else as a question.

## Why
`LineupMode` (Current / Join1m) is a switch standing in for two lengths. Andy wants to set them from what he sees in the field: how far the scraper travels before it is straight behind the tractor, and how far it needs to clear the run before turning.

## Decisions
1. Two new options on HaulBuilderOptions, in feet like the other machine settings:
   - `EntryLineupFt`: straight driven on the run's line before the blade drops (cut, fill and grade runs).
   - `ExitStraightFt`: straight driven after the blade lifts, before turning.
   - Unset (null) means `EquipmentLengthFt`. Entry has a minimum of 1 m (3.28 ft) so the turn arc still meets the run tangentially; exit has a minimum of 0. Values below the minimum are rejected by validation, like other bad options.
2. One lineup path. Current and Join1m become two settings of the same lengths:
   - Current ≡ entry = equipment length, exit = equipment length.
   - Join1m ≡ entry = 1 m, exit = 0.
   Everything that today reads the lineup length (lineup and exit straights in Swaths/guidance, the field-edge tip tolerance and corridor, the blade-up hop price in BladeUpCap/LeftoverPacker/GuidancePlanner, the T07 tangent join repair, the minimum-turnaround figure) uses the entry or exit length as appropriate.
   If the Join1m code path cannot be expressed as the shared path at (1 m, 0) with identical results, stop and report the difference with evidence. Do not keep two paths without telling me.
3. `LineupMode` stays accepted for compatibility and maps to the two lengths. Explicit lengths win over the mode. The Intermediate preset sets entry 1 m and exit 0 instead of the mode.
4. Equipment length keeps its other job: Minimum work length 0 still means half the equipment length. Do not tie it to the lineup lengths.
5. The trace header prints `Entry lineup: X ft (source)` and `Exit straight: Y ft (source)`, where source is explicit, profile, or equipment length, and the minimum turnaround is computed from these lengths.

## Do not regress Shop 2 (and the other Finish baselines)
With nothing set, the plans must be identical to T08f in every number, not just the fingerprint:
- Shop 2 Finish `44540fe7…`, 3036 hauls, 182.010 det h, 227.512 sched h, $7824.31, 8 drivability warnings.
- Area B `5b499caa…`, Area C Finish `31992f7c…`, cross-road `9684d1c2…`, with T08f hours and diesel.
- Area C Intermediate (preset) `332ddf19…`, 3.949 det h.
- Shop 2 Finish with LineupMode Join1m must equal Shop 2 Finish with entry 1 m / exit 0, and must match the T07 Join1m figures (158.99 h, $6,937, 0 drivability warnings, same fingerprint).
Any difference anywhere is a failure to report, not to explain away.

## Information runs (Area C Intermediate preset, overriding only the two lengths)
| Entry ft | Exit ft |
|---|---|
| 3.28 | 0 |
| 10 | 0 |
| 10 | 10 |
| 20 | 10 |
| 43 | 43 |
Columns: hauls, det h, sched h, diesel, guided cut BCY, residue BCY, drivability warnings, manual assists, minimum turnaround m.

## Housekeeping
Unit tests for the defaults, the minimums, the mode mapping and explicit-wins. Fast suite failures must not grow beyond the current 4. Close every process you start. Write tasks/T09-results.md in the template format and commit on profiles. Do not edit the AgGrade Designer code.
