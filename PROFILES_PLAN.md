# Haul Builder: Planning Profiles — Master Plan

Architect: Claude. Implementer: you (Grok). Owner: Andy.
Read this whole file before every task. Each task brief lives in `tasks/Txx-*.md`;
write your results to `tasks/Txx-results.md` using `tasks/RESULTS_TEMPLATE.md`.

## Why this exists

One algorithm is being used for two different jobs:

| Job | Example | What matters |
|---|---|---|
| **Finish** — whole field to the final design | The Shop 2 (37 ac, ~46,000 BCY, final 0.1% plane) | Smooth final surface, every cell to the design tolerance, low total hours/diesel |
| **Intermediate** — a test or partial pass toward the design | Shop Test Area C (5 ac, ~1,000 BCY, surface 14.8% of the way to final) | Fit in 4–5 driving hours, full loads, no wasted moves, a predicted end surface to survey against |

Between commit `ebc0aa0` (2026-11-28) and `78b9db1` (2026-11-30) a set of changes was made as
**global defaults**, tuned on Area C. They made Area C good (79 loads, 4.25 h) but made The Shop 2
worse: a "noisy"/textured finished surface, and at one point +500 hauls and +40 h. The repo was
reverted to ebc0aa0's algorithm (HEAD `6a98d3a` keeps the debug trace). We now bring the useful
changes back **as options**, off by default, so each field gets the right treatment.

## The two rules that override everything

1. **Finish is the default and must not move.** With default options, The Shop 2 haul list must be
   identical to the recorded baseline (same hauls, same order, same cells, same volumes). Same for
   Area B and the cross-road field. If a task changes any of them under default options, the task
   has failed, no matter what else improved. Fix it before reporting success.
2. **Measure, don't assume.** Every task reports the standard results table for every reference
   field. If a number is missing, say so; never estimate it.

## Reference fields and how to run them

- The Shop 2 (`DotNET/TheShop2_2ft.agd`) — full Finish job.
- Shop Test Area B — small Finish-style job (drivable routes at ebc0aa0).
- Cross-road field — road tolerance (10 mm) must still pass its finish check.
- Shop Test Area C (`C:\Users\andy\OneDrive\Documents\AgGrade Designer\Test Data\Shop Test Area C.agd`)
  — Intermediate job. Intermediate surface (not a plane).

Use the same settings on every run unless the brief says otherwise; record the settings used.
Write each run's outputs (stats, debug trace, predicted surface if available) under
`output/profiles/<task>/<field>/`. Untracked fixtures and tools live in the main checkout at
`C:\Users\andy\OneDrive\Documents\Haul Algorithm` (e.g. `DotNET/Fixtures`, `DotNET/HaulRunProof`);
read them from there, don't copy large data into this branch.

## Lessons from the last attempt (do not repeat)

- **Never split a finished haul.** A blade-up/transit limit belongs where a bowl is being grown
  (don't add a far-away piece), not after the haul is built. Splitting full bowls into pairs added
  ~500 trips on Shop 2.
- **Lineups cost real time.** Equipment-length straights into and out of every cut, dump and grade
  segment cost ~32 h on Shop 2. Blade control is vertical; a lateral lineup is not needed beyond what
  drivability requires.
- **Sub-tolerance work is land-plane work.** RTK vertical accuracy is ~2–3 cm. Don't plan scraper
  hauls for millimetres. But on a Finish job, stopping cells at random points inside ±25 mm, plus
  scattered deeper leftover cells, is what we believe caused the texture — so a grade band is an
  Intermediate tool unless proven harmless on Finish.
- **Every haul is one physical cycle:** load (possibly several pieces), haul, dump, return. Cut
  volume must equal dumped volume ÷ shrink, on every haul including the last.
- **Same input, same plan.** Designer currently passes a re-exported temp AGD (different cell count
  and volumes) and 60.9999 mm instead of 61 mm max depth, so Designer and command-line runs differ.

## Feature options to (re)introduce — each off by default

Source for most of these is commit `78b9db1` (plus fixes described in each task). Reuse that code
where it helps, but the behaviour described in the task brief is what counts.

| Option | Meaning | Finish default | Intermediate |
|---|---|---|---|
| `PlanProfile` | Preset that sets the options below | `Finish` | `Intermediate` |
| `GradeToleranceMm` | Cells within ± this are done; scraper only takes cells beyond it; the rest is land plane. Road cells always use the road tolerance. | 0 (off — use `Tolerance`) | 25 |
| `MinTripLoadPct` (publish floor) | Hauls under this share of the bowl are not published; their cells stay on the grid | off (existing top-up behaviour only) | 25 |
| `ResidueSweep` | After the floor, pack leftover scraper-depth cells into real hauls that meet the floor | off | on |
| `MaxBladeUpTransitM` | While growing a bowl, only add a detached piece if total blade-up stays under this. Never split afterwards | off (unlimited, as ebc0aa0) | 30 |
| `LineupMode` | `Current` (ebc0aa0 behaviour) or `Join1m` (1 m join where room, no exit straights, connector tangent) | `Current` | `Join1m` |
| `AllowLeaveField` | existing | as configured | true |

Reporting-only additions (allowed in all profiles because they must not change plans): cycle check,
stage ledger, predicted-surface AGD, curvature stats, trace header (build commit, input path, input
file SHA-256, all options), roughness metric.

Not coming back: Strip loading.

## Task order

T01 Baseline fingerprints + roughness metric (reporting only)
T02 Same-input fixes: Designer passes source AGD / lossless export, single depth unit, determinism test
T03 Last-haul-without-dump and cycle check (bug fix, both profiles)
T04 `GradeToleranceMm` option (+ per-cell road tolerance) — measure roughness on Finish with it on
T05 `MinTripLoadPct` publish floor + `ResidueSweep`
T06 `MaxBladeUpTransitM` (growth-time only)
T07 `LineupMode = Join1m` — test on both profiles
T08 `PlanProfile` presets + predicted-surface export; Area C Intermediate acceptance run

## Roles (standing rule, from Andy)
The architect (Claude) decides every algorithm change and fix. The implementer (Grok) measures, implements exactly the decided changes, runs builds and tests, and reports. If the implementer's evidence points to a different fix, it reports it as a question for the architect and does not implement it.

