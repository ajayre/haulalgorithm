# T02 — Andy's settings, same input, and a trustworthy test baseline

Read `PROFILES_PLAN.md` first, then `tasks/T01-results.md` (good work — accepted).

## Why
T01 ran everything with the library defaults. Those are not the settings Andy uses in
AgGrade Designer, and it shows: Area B and Area C throw in guidance at baseline (ebc0aa0 was
committed as "produces drivable routes for Shop test area B"), and Shop 2 has 631 drivability
warnings that only pass because the runner clears ThrowOnViolation. A baseline that doesn't
match how Andy actually plans is not a useful reference. Separately, Designer and the command
line give different plans for the same field because they don't get the same input. And the test
suite took over an hour without finishing, with 12 failures we can't yet attribute.

## What to do

1. **Andy's settings as the reference.** Andy's real option sets are in the Designer haul-builder
   traces in `C:\Users\andy\AppData\Local\Temp\haulbuilder\` (each trace starts with the full
   option list; `haulbuilder-c8511d…` is The Shop 2, `haulbuilder-bee95695…` is Area C) and the
   Designer logs next to them. Area B's settings may be recoverable from
   `C:\Users\andy\OneDrive\Documents\Haul Algorithm\output\Shop Test Area B` or the logs; if not,
   use Area C's settings and say so. Turn them into one settings file per field under
   `settings/` that the runner loads. Options that don't exist at HEAD (grade tolerance, min trip
   load, blade-up cap, flow loading, etc.) can't be applied — list them as "ignored at HEAD".
   Keep the diesel inputs, so diesel $ is reported from now on.

2. **Rebaseline with Andy's settings.** Run Shop 2, Area B, cross-road, Area C at HEAD with those
   settings and the drivability check behaving the way Designer runs it (find out how Designer
   sets ThrowOnViolation and match it; say which). Write `baseline.json` (keep T01's file as
   `baseline-library-defaults.json`). Report for each field: does it return a plan, hours, diesel,
   roughness, drivability warnings. If Area B or C still throw, give the failing pass and the
   heading numbers, and whether the throw is in planning or guidance — don't fix it yet.

3. **Same input from Designer and the command line.** Find how Designer hands a field to the
   haul builder (in this repo or in the AgGrade Designer code if it's reachable). We know it writes
   a re-exported temp AGD with one more valid cell and different supply/demand than the source
   (Area C: 3122 vs 3121 cells, supply 1032.94 vs 1030.18 BCY), and passes 60.9999 mm instead of
   61 mm max depth. Explain exactly where each difference comes from. Fix what lives in this repo so
   the same field and settings give the same fingerprint either way (e.g. depth handled in one unit
   and rounded on entry). If the fix belongs in Designer and that code isn't in this repo, don't
   edit it — write the precise change needed under "Questions / concerns".

4. **Test suite you can rely on.**
   - Run the suite on an unmodified `6a98d3a` (a scratch worktree) to separate failures that were
     already there from anything T01 caused.
   - Find why the suite takes over an hour. Put long field runs behind a `Slow` category so the
     normal suite finishes in under ~10 minutes; the Shop 2 fingerprint test stays as the one slow
     gate we always run before a task is reported.
   - Don't fix the pre-existing failures in this task; list them with one line each on the cause.

## Must not change
How hauls are planned. With the same settings, the Shop 2 fingerprint must still match whatever
HEAD produces for those settings; T01's library-default fingerprint must still reproduce with
library defaults.

## Acceptance
- `settings/` files for each field, with the source of each value.
- `baseline.json` rebuilt with Andy's settings; table per the template, including diesel $.
- Clear answer: under Andy's settings, does each field return, and how many drivability warnings.
- Designer vs command line: the cause of each input difference, and the same fingerprint for Area C
  both ways (or the exact Designer-side change still needed).
- Normal suite under ~10 minutes; pre-existing vs new failures listed separately.

## Report
`tasks/T02-results.md` using the template. Commit on branch `profiles`.
