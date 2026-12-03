# T07 — Planning profiles, Area C acceptance, and a clean short lineup

Read `PROFILES_PLAN.md`, then `tasks/T06-results.md` (accepted). This is the plan's T08.

## 1. `PlanProfile` presets
**Intent.** Andy should pick one setting in Designer — "Finish" or "Intermediate" — instead of six.

**Behaviour.** New option `PlanProfile`: `Finish` (default) or `Intermediate`. A profile is a
preset: it fills in the options below only where the caller has not set them explicitly; any
explicitly set option wins. Record in the trace header which values came from the profile and which
were explicit.

| Option | Finish | Intermediate |
|---|---|---|
| `GradeToleranceMm` | 0 | 25 |
| `MinTripLoadPct` | 0 | 25 |
| `ResidueSweep` | off | on |
| `MaxBladeUpTransitM` | 0 | 30 |
| `LineupMode` | `Current` | `Join1m` |
| `AllowLeaveField` | caller's value | true unless the caller set it |

Finish must produce exactly today's default plans (four fingerprints unchanged, hours unchanged).

## 2. Clean up `Join1m` so it can be offered on Finish jobs
With `Join1m`, Shop 2 saves 23.1 h and $891 with the same haul list, but gains one new drivability
warning (route 427, TurnToGrade meets LineupGrade), and the existing ManualAssist jumps move from the
exit straight onto the work face. Make `Join1m` produce no more warnings than `Current` on Shop 2
and cross-road, without changing haul lists and without loosening limits — e.g. keep a short exit
only where a ManualAssist or a grade turn would otherwise meet the work at an angle. Report Shop 2
and cross-road with `Join1m`: hours, diesel, warnings, fingerprint. Don't change the Finish default
to `Join1m` — that's Andy's decision once he sees the numbers.

## 3. Predicted end surface, by status
For every run, write `predicted.agd` (already done) with each grid row's status in the Comments
column: `scraper-done`, `land plane` (inside the band but off target), `residue not planned`
(beyond the band/tolerance and not hauled), and `road`. Benchmark rows from the source AGD first,
code `3GRD` on grid rows. This is the file Andy will survey against.

## 4. Area C acceptance run
Run Area C with `PlanProfile = Intermediate` and nothing else changed from `settings/area-c.json`.
Report the standard row plus: deterministic and scheduled hours, loads ≥ 90% full, loads < 15%,
residue left (BCY, cells, deepest mm), land plane (BCY, cells), drivability, cycle violations,
and blade-up total/max. Also run it twice in one process to confirm the same fingerprint.

## Acceptance
- `Finish` = today's plans: four fingerprints unchanged; fast suite no worse than T06; Shop 2 gate.
- `Intermediate` on Area C: ≤ 4.5 det. h, drivability 0, cycle violations 0, repeatable.
- `Join1m` on Shop 2 and cross-road: warnings ≤ `Current`'s (6 and 5), fingerprints unchanged.
- `predicted.agd` statuses present; counts per status reported for Area C and Shop 2.

## Report
`tasks/T07-results.md` using the template. Commit on branch `profiles`.
