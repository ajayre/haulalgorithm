# T01 — Baseline fingerprints and a roughness metric (reporting only)

Read `PROFILES_PLAN.md` first.

## Intent
Before changing any planning behaviour we need (1) an exact record of what today's Finish
algorithm produces, so any later change can be checked against it, and (2) a number for the
"noisy / textured" finished surface Andy saw on The Shop 2 with commit 78b9db1/69160a4, so we can
tell whether a change causes it. Nothing in this task may change any plan.

## What to build

1. **Plan fingerprint.** A stable hash of the published haul list: for each haul in order — stage,
   cut cells with volumes, fill cells with volumes, rounded to a fixed precision. Same input + same
   options + same build ⇒ same fingerprint. Print it in stats/trace.

2. **Trace header.** Build commit hash, input AGD path, input AGD SHA-256, and every option value.

3. **End-of-plan surface and roughness.** From the grid state after all published hauls, compute
   per cell `deviation = planned end elevation − design target`. Report:
   - RMS deviation and max |deviation|, over all valid cells;
   - **roughness** = RMS of the difference in deviation between each cell and its 4 neighbours
     (edge-connected, valid cells only). A smooth result (everything near target, or deviation that
     changes gradually) scores low; a checkerboard of cells stopped at different points scores high.
   - count of cells with |deviation| > `Tolerance`, and > 25 mm, and > 61 mm.
   Also write the end-of-plan surface as an AGD (one row per valid cell: lat, lon, predicted
   elevation in the "existing" column, design in "proposed", cutfill = proposed − existing, code
   3GRD; benchmark rows from the source AGD first). This is reporting only.

4. **Baseline runs at HEAD (`6a98d3a`, the ebc0aa0 algorithm), default options:** The Shop 2,
   Area B, cross-road field, Area C. Save fingerprints and metrics to
   `output/profiles/baseline/baseline.json` (one entry per field). This file is the reference for
   every later task.

5. **Texture check (the key question).** Check out commit `69160a4` (the version that produced the
   texture) in a separate worktree (there is already one at `C:\Users\andy\AppData\Local\Temp\haul-prefix`),
   add only the roughness/deviation reporting there (don't commit it to `profiles`), run The Shop 2
   with the options Andy used, and report the same metrics. We expect roughness and the >25 mm /
   >61 mm counts to be much higher than baseline. Also run it with the grade band effectively off
   (`GradeToleranceMm` equal to `Tolerance`) and, separately, with the minimum-load publish floor
   off, if those options exist there, and report each — this tells us which change causes the texture.

6. **Regression test.** Add a test (can be marked long-running) that runs The Shop 2 with default
   options and asserts the fingerprint equals `baseline.json`.

## Must not change
Any planning behaviour. Run The Shop 2 twice and confirm both runs give the same fingerprint
(this is also a determinism check — report it).

## Acceptance
- Build passes; existing tests pass (or list failures that already failed before this task).
- The Shop 2 run twice ⇒ identical fingerprint.
- `baseline.json` written for all four fields.
- Texture check table: baseline vs 69160a4 (as Andy ran it) vs 69160a4 with band off vs with floor off.

## Report
Use `tasks/RESULTS_TEMPLATE.md` → `tasks/T01-results.md`. Commit on branch `profiles`.
